using System.Diagnostics;
using System.Text.Json.Nodes;
using AakStudio.Reports.Features.TaskEvidence;

namespace AakStudio.Reports.Tests;

public sealed class TaskEvidenceTests
{
    [Fact]
    public void A_real_chain_reads_as_a_timeline_with_failed_tests_and_open_risks_explicit()
    {
        using var chain = new CheckpointChain();
        var timeline = TaskEvidenceReader.ReadTimeline(chain.BridgeAnswer())!;

        Assert.Equal([1, 2], timeline.Checkpoints.Select(c => c.Sequence));
        Assert.Equal("docs/plan.md", timeline.PlanPath);
        var latest = timeline.Latest!;
        Assert.Equal("failed", latest.TestStatus);
        Assert.Equal(("failed", 3), (latest.Tests[0].Outcome, latest.Tests[0].ExitCode));
        Assert.Equal("RESUME_REQUIRED", timeline.Status);
        Assert.Equal([TaskAttention.ResumeRequired, TaskAttention.TestsNotPassing, TaskAttention.OpenRisks], timeline.Attention);
        Assert.Single(timeline.Receipts);
    }

    [Fact]
    public void Drift_and_a_changed_plan_are_named()
    {
        using var chain = new CheckpointChain();
        File.WriteAllText(Path.Combine(chain.Root, "work.txt"), "unplanned\n");
        Assert.Contains(TaskAttention.WorkspaceDriftWithoutResume, TaskEvidenceReader.ReadTimeline(chain.BridgeAnswer())!.Attention);

        File.AppendAllText(Path.Combine(chain.Root, "docs/plan.md"), "Changed.\n");
        Assert.Contains(TaskAttention.PlanChanged, TaskEvidenceReader.ReadTimeline(chain.BridgeAnswer())!.Attention);
    }

    [Fact]
    public void A_missing_plan_keeps_the_history_and_says_so()
    {
        const string json = """
            {"taskId":"t","verification":null,"planError":"Original plan does not exist or is not a file: docs/plan.md",
             "history":{"taskId":"t","globalObjective":"g","plan":{"path":"docs/plan.md"},"receipts":[],
               "checkpoints":[{"sequence":1,"createdAt":"2026-12-17T00:00:00Z","repositoryRevision":"abc","workspaceDirty":false,
                 "testAssessment":{"status":"not-run","reason":"Planning only."},"tests":[],"nextObjective":"n",
                 "invariants":[{"id":"INV-001","status":"at-risk","statement":"s"}],"decisions":[],"planDeviations":[],"openRisks":[],"resolvedRisks":[]}]}}
            """;

        var timeline = TaskEvidenceReader.ReadTimeline(json)!;

        Assert.Null(timeline.Status);
        Assert.Single(timeline.Checkpoints);
        Assert.Equal([TaskAttention.PlanMissing, TaskAttention.TestsNotPassing, TaskAttention.InvariantsAtRisk], timeline.Attention);
    }

    [Fact]
    public void An_invalid_chain_is_listed_with_its_error()
    {
        var tasks = TaskEvidenceReader.ReadList("""
            {"tasks":[{"taskId":"ok","valid":true,"checkpointCount":2,"plan":{"path":"docs/plan.md"},"latestCreatedAt":"t","globalObjective":"g"},
                      {"taskId":"broken","valid":false,"error":"Checkpoint digest does not match its content"}]}
            """)!;

        Assert.Equal(("ok", true, 2, "docs/plan.md"), (tasks[0].TaskId, tasks[0].Valid, tasks[0].CheckpointCount, tasks[0].PlanPath));
        Assert.Equal(("broken", false), (tasks[1].TaskId, tasks[1].Valid));
        Assert.Contains("digest", tasks[1].Error);
        Assert.Null(TaskEvidenceReader.ReadList("not json"));
    }

    /// <summary>A two-checkpoint chain made with the kit's own CLI in a temporary repository.</summary>
    private sealed class CheckpointChain : IDisposable
    {
        private const string Task = "long-task";
        private const string State = $".agentic/runtime/checkpoints/{Task}/draft-state.json";

        public CheckpointChain()
        {
            Root = Directory.CreateTempSubdirectory("aak-studio-task-").FullName;
            Directory.CreateDirectory(Path.Combine(Root, "docs"));
            File.WriteAllText(Path.Combine(Root, "docs/plan.md"), "# Plan\n");
            File.WriteAllText(Path.Combine(Root, "work.txt"), "baseline\n");
            Run("git", "init", "-q");
            Run("git", "add", ".");
            Run("git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-qm", "baseline");
            WriteState("First.", risk: false);
            Aak("checkpoint", "create", "--root", Root, "--task-id", Task, "--plan", "docs/plan.md", "--state", State, "--no-tests-reason", "Planning only.");
            Aak("checkpoint", "resume", "--root", Root, "--task-id", Task, "--plan", "docs/plan.md");
            File.WriteAllText(Path.Combine(Root, "work.txt"), "segment two\n");
            Aak(3, "checkpoint", "run-test", "--root", Root, "--task-id", Task, "--", "python3", "-c", "raise SystemExit(3)");
            WriteState("Fix the test.", risk: true);
            Aak("checkpoint", "create", "--root", Root, "--task-id", Task, "--plan", "docs/plan.md", "--state", State);
        }

        public string Root { get; }

        /// <summary>What `aak studio` returns for GET /tasks/{id}: the history and verification of the task.</summary>
        public string BridgeAnswer()
        {
            var history = JsonNode.Parse(Aak("checkpoint", "history", "--root", Root, "--task-id", Task))!;
            var (verification, error) = TryAak("checkpoint", "verify", "--root", Root, "--task-id", Task, "--plan", "docs/plan.md", "--format", "json");
            return new JsonObject
            {
                ["taskId"] = Task,
                ["history"] = history,
                ["verification"] = verification is null ? null : JsonNode.Parse(verification),
                ["planError"] = error,
            }.ToJsonString();
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }

        private void WriteState(string objective, bool risk)
        {
            var path = Path.Combine(Root, State);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var risks = risk ? """[{"id":"RISK-001","description":"The test fails.","severity":"high","mitigation":"Fix it.","owner":"@team","trigger":"Next run"}]""" : "[]";
            File.WriteAllText(path, $$"""
                {"version":1,"globalObjective":"Deliver the outcome.",
                 "activeInvariants":[{"id":"INV-001","statement":"Behavior stays compatible.","status":"holds","evidence":["docs/plan.md"]}],
                 "decisions":[],"planDeviations":[],"openRisks":{{risks}},"resolvedRisks":[],"nextObjective":"{{objective}}"}
                """);
        }

        private string Aak(params string[] arguments) => Aak(0, arguments);

        private string Aak(int expected, params string[] arguments)
        {
            var (code, output, error) = Process("python3", KitReports.RepositoryRoot, ["tools/aak.py", .. arguments]);
            if (code != expected) throw new InvalidOperationException($"aak {string.Join(' ', arguments)} exited {code}: {error}");
            return output;
        }

        private (string? Output, string? Error) TryAak(params string[] arguments)
        {
            var (code, output, error) = Process("python3", KitReports.RepositoryRoot, ["tools/aak.py", .. arguments]);
            return code == 2 ? (null, error.Trim()) : (output, null);
        }

        private void Run(string program, params string[] arguments)
        {
            var (code, _, error) = Process(program, Root, arguments);
            if (code != 0) throw new InvalidOperationException($"{program} failed: {error}");
        }

        private static (int Code, string Output, string Error) Process(string program, string directory, string[] arguments)
        {
            var start = new ProcessStartInfo(program) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return (process.ExitCode, output.Result, error.Result);
        }
    }
}
