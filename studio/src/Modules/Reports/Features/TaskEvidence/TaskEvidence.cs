using System.Text.Json;

namespace AakStudio.Reports.Features.TaskEvidence;

/// <summary>A task listed from `aak checkpoint list`. An invalid chain keeps its error instead of disappearing.</summary>
public sealed record TaskSummary(string TaskId, bool Valid, string? Error, int CheckpointCount, string? PlanPath, string? LatestCreatedAt, string? GlobalObjective);

/// <summary>One recorded test run, exactly as AAK retained it.</summary>
public sealed record TestRun(string Command, string Outcome, int ExitCode, string StartedAt, string CompletedAt);

public sealed record TaskRisk(string Id, string Severity, string Description);

public sealed record InvariantState(string Id, string Status, string Statement);

/// <summary>One checkpoint of the chain: when it was recorded, what its tests showed, and what came next.</summary>
public sealed record TimelineEntry(
    int Sequence,
    string CreatedAt,
    string Revision,
    bool WorkspaceDirty,
    string TestStatus,
    string TestReason,
    IReadOnlyList<TestRun> Tests,
    string NextObjective,
    IReadOnlyList<InvariantState> Invariants,
    IReadOnlyList<TaskRisk> OpenRisks,
    IReadOnlyList<string> ResolvedRisks,
    int Decisions,
    int PlanDeviations);

public sealed record ResumeReceipt(int CheckpointSequence, string ResumedAt);

public sealed record VerificationFinding(string Rule, string Status, string Message);

/// <summary>Something the user must see about a task. None of these is softened or hidden.</summary>
public enum TaskAttention
{
    InvalidChain,
    PlanMissing,
    PlanChanged,
    WorkspaceDriftWithoutResume,
    ResumeRequired,
    TestsNotPassing,
    InvariantsAtRisk,
    OpenRisks,
}

/// <summary>A task's whole recorded history and how it stands now. It describes evidence; it never claims live activity.</summary>
public sealed record TaskTimeline(
    string TaskId,
    string GlobalObjective,
    string PlanPath,
    IReadOnlyList<TimelineEntry> Checkpoints,
    IReadOnlyList<ResumeReceipt> Receipts,
    string? Status,
    IReadOnlyList<VerificationFinding> Findings,
    string? PlanError)
{
    public TimelineEntry? Latest => Checkpoints.Count == 0 ? null : Checkpoints[^1];

    public IReadOnlyList<TaskAttention> Attention
    {
        get
        {
            var items = new List<TaskAttention>();
            if (PlanError is not null) items.Add(TaskAttention.PlanMissing);
            if (Status == "PLAN_MISMATCH" || Findings.Any(f => f.Rule == "CPK003" && f.Status == "FAIL")) items.Add(TaskAttention.PlanChanged);
            if (Status == "UNRESUMED_WORKSPACE_DRIFT") items.Add(TaskAttention.WorkspaceDriftWithoutResume);
            if (Status == "RESUME_REQUIRED") items.Add(TaskAttention.ResumeRequired);
            if (Latest is { } latest)
            {
                if (latest.TestStatus != "passed") items.Add(TaskAttention.TestsNotPassing);
                if (latest.Invariants.Any(i => i.Status != "holds")) items.Add(TaskAttention.InvariantsAtRisk);
                if (latest.OpenRisks.Count > 0) items.Add(TaskAttention.OpenRisks);
            }
            return items;
        }
    }
}

/// <summary>Reads the bridge's task list and task timeline without changing any recorded fact.</summary>
public static class TaskEvidenceReader
{
    public static IReadOnlyList<TaskSummary>? ReadList(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return Items(document.RootElement, "tasks").Select(item => new TaskSummary(
                Text(item, "taskId") ?? "",
                item.TryGetProperty("valid", out var valid) && valid.ValueKind == JsonValueKind.True,
                Text(item, "error"),
                Int(item, "checkpointCount"),
                item.TryGetProperty("plan", out var plan) && plan.ValueKind == JsonValueKind.Object ? Text(plan, "path") : null,
                Text(item, "latestCreatedAt"),
                Text(item, "globalObjective"))).ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static TaskTimeline? ReadTimeline(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("history", out var history) || history.ValueKind != JsonValueKind.Object) return null;

            var entries = Items(history, "checkpoints").Select(item => new TimelineEntry(
                Int(item, "sequence"),
                Text(item, "createdAt") ?? "",
                Text(item, "repositoryRevision") ?? "",
                item.TryGetProperty("workspaceDirty", out var dirty) && dirty.ValueKind == JsonValueKind.True,
                item.TryGetProperty("testAssessment", out var assessment) ? Text(assessment, "status") ?? "unknown" : "unknown",
                item.TryGetProperty("testAssessment", out var reason) ? Text(reason, "reason") ?? "" : "",
                Items(item, "tests").Select(test => new TestRun(
                    string.Join(' ', Items(test, "command").Select(part => part.GetString() ?? "")),
                    Text(test, "outcome") ?? "unknown",
                    Int(test, "exitCode"),
                    Text(test, "startedAt") ?? "",
                    Text(test, "completedAt") ?? "")).ToList(),
                Text(item, "nextObjective") ?? "",
                Items(item, "invariants").Select(i => new InvariantState(Text(i, "id") ?? "", Text(i, "status") ?? "unknown", Text(i, "statement") ?? "")).ToList(),
                Items(item, "openRisks").Select(r => new TaskRisk(Text(r, "id") ?? "", Text(r, "severity") ?? "", Text(r, "description") ?? "")).ToList(),
                Items(item, "resolvedRisks").Select(r => Text(r, "riskId") ?? "").ToList(),
                Items(item, "decisions").Count(),
                Items(item, "planDeviations").Count())).ToList();

            var receipts = Items(history, "receipts").Select(r => new ResumeReceipt(Int(r, "checkpointSequence"), Text(r, "resumedAt") ?? "")).ToList();

            string? status = null;
            var findings = new List<VerificationFinding>();
            if (root.TryGetProperty("verification", out var verification) && verification.ValueKind == JsonValueKind.Object)
            {
                if (verification.TryGetProperty("checkpoint", out var checkpoint) && checkpoint.ValueKind == JsonValueKind.Object) status = Text(checkpoint, "status");
                findings.AddRange(Items(verification, "findings").Select(f => new VerificationFinding(Text(f, "rule") ?? "", Text(f, "status") ?? "", Text(f, "message") ?? "")));
            }

            var plan = history.TryGetProperty("plan", out var p) && p.ValueKind == JsonValueKind.Object ? Text(p, "path") ?? "" : "";
            return new TaskTimeline(Text(root, "taskId") ?? "", Text(history, "globalObjective") ?? "", plan, entries, receipts, status, findings, Text(root, "planError"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int Int(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;
}
