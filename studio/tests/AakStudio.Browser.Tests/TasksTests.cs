using System.Diagnostics;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P5: a task's checkpoints on a timeline, with failures, drift and a missing plan explicit and no receipt written.</summary>
[Collection(StudioCollection.Name)]
public sealed class TasksTests(StudioFixture fixture, ITestOutputHelper output)
{
    private const string Task = "long-task";

    public static TheoryData<string> Browsers => ReportPageTests.Browsers;

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task The_timeline_shows_recorded_evidence_and_problems_stay_explicit(string browserName)
    {
        var root = CreateChain();
        try
        {
            var receipts = Receipts(root);
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root);
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await browser.NewPageAsync();
            await page.GotoAsync(bridge.Url);
            await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "connected", new() { Timeout = 30_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Tasks", Exact = true }).ClickAsync();

            await page.Locator($"#tasks-list [data-task='{Task}']").ClickAsync();
            var task = page.Locator("#task");
            await Assertions.Expect(task).ToHaveAttributeAsync("data-status", "RESUME_REQUIRED", new() { Timeout = 30_000 });
            await Assertions.Expect(task).ToHaveAttributeAsync("data-attention", "ResumeRequired,TestsNotPassing,OpenRisks");
            await Assertions.Expect(page.Locator("#task-timeline [data-sequence]")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator("#task-timeline [data-sequence='2']")).ToHaveAttributeAsync("data-tests", "failed");
            await Assertions.Expect(page.Locator("#task-timeline [data-outcome='failed']")).ToContainTextAsync("exit 3");
            await Assertions.Expect(page.Locator("#task-timeline [data-sequence='2']")).ToContainTextAsync("Fix the test.");
            await Assertions.Expect(page.Locator("#task-timeline [data-sequence='1']")).ToContainTextAsync("Resumed from this checkpoint");
            await Assertions.Expect(page.Locator("#task-evidence-note")).ToContainTextAsync("does not know whether an agent is working now");

            await File.WriteAllTextAsync(Path.Combine(root, "work.txt"), "unplanned\n");
            await page.ClickAsync("#tasks-refresh");
            await Assertions.Expect(task).ToHaveAttributeAsync("data-status", "UNRESUMED_WORKSPACE_DRIFT", new() { Timeout = 30_000 });
            await Assertions.Expect(page.Locator("#task-findings")).ToContainTextAsync("CPK004 FAIL");

            File.Delete(Path.Combine(root, "docs/plan.md"));
            await page.ClickAsync("#tasks-refresh");
            await Assertions.Expect(page.Locator("#task-plan-error")).ToBeVisibleAsync(new() { Timeout = 30_000 });
            await Assertions.Expect(page.Locator("#task [data-attention='PlanMissing']")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#task-timeline [data-sequence]")).ToHaveCountAsync(2);

            Assert.Equal(receipts, Receipts(root));
            output.WriteLine($"{browserName}: timeline, drift and missing plan shown; {receipts.Count} receipt(s) unchanged.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_bridge_tasks_are_explained_as_unavailable(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Tasks", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#tasks-unavailable")).ToContainTextAsync("aak studio");
    }

    private static List<string> Receipts(string root) =>
        Directory.EnumerateFiles(Path.Combine(root, ".agentic/runtime/checkpoints", Task, "receipts")).Select(Path.GetFileName).Order().ToList()!;

    /// <summary>Two checkpoints made with the kit's CLI: a planning segment, then a segment whose recorded test failed.</summary>
    private static string CreateChain()
    {
        const string state = $".agentic/runtime/checkpoints/{Task}/draft-state.json";
        var root = Directory.CreateTempSubdirectory("aak-studio-tasks-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        File.WriteAllText(Path.Combine(root, "docs/plan.md"), "# Plan\n");
        File.WriteAllText(Path.Combine(root, "work.txt"), "baseline\n");
        Run(root, "git", "init", "-q");
        Run(root, "git", "add", ".");
        Run(root, "git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-qm", "baseline");
        WriteState(root, state, "First.", risk: false);
        Aak(0, "checkpoint", "create", "--root", root, "--task-id", Task, "--plan", "docs/plan.md", "--state", state, "--no-tests-reason", "Planning only.");
        Aak(0, "checkpoint", "resume", "--root", root, "--task-id", Task, "--plan", "docs/plan.md");
        File.WriteAllText(Path.Combine(root, "work.txt"), "segment two\n");
        Aak(3, "checkpoint", "run-test", "--root", root, "--task-id", Task, "--", "python3", "-c", "raise SystemExit(3)");
        WriteState(root, state, "Fix the test.", risk: true);
        Aak(0, "checkpoint", "create", "--root", root, "--task-id", Task, "--plan", "docs/plan.md", "--state", state);
        return root;
    }

    private static void WriteState(string root, string relative, string objective, bool risk)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var risks = risk ? """[{"id":"RISK-001","description":"The test fails.","severity":"high","mitigation":"Fix it.","owner":"@team","trigger":"Next run"}]""" : "[]";
        File.WriteAllText(path, $$"""
            {"version":1,"globalObjective":"Deliver the outcome.",
             "activeInvariants":[{"id":"INV-001","statement":"Behavior stays compatible.","status":"holds","evidence":["docs/plan.md"]}],
             "decisions":[],"planDeviations":[],"openRisks":{{risks}},"resolvedRisks":[],"nextObjective":"{{objective}}"}
            """);
    }

    private static void Aak(int expected, params string[] arguments)
    {
        var code = Run(KitReports.RepositoryRoot, "python3", ["tools/aak.py", .. arguments], check: false);
        if (code != expected) throw new InvalidOperationException($"aak {string.Join(' ', arguments)} exited {code}");
    }

    private static int Run(string directory, string program, params string[] arguments) => Run(directory, program, arguments, check: true);

    private static int Run(string directory, string program, string[] arguments, bool check)
    {
        var start = new ProcessStartInfo(program) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (check && process.ExitCode != 0) throw new InvalidOperationException($"{program} failed: {error}");
        return process.ExitCode;
    }
}
