using System.Text.Json;

namespace AakStudio.Reports.Features.ReportBrowsing;

/// <summary>Why a file could not be opened. The host words it in the user's language.</summary>
public enum ReportProblem
{
    Empty,
    InvalidJson,
    NotAReport,
    MissingField,
    InvalidSummaryCount,
    MissingResults,
    InvalidResult,
    UnknownStatus,
    IncompleteResult,
    SummaryMismatch,
}

/// <summary>
/// A rejected file: what is wrong, and the detail needed to say so (a field, a status, a result position, or the two
/// counts that disagree).
/// </summary>
public sealed record ReportReadError(
    ReportProblem Problem,
    string Subject = "",
    int Position = 0,
    int Declared = 0,
    int Found = 0);

/// <summary>The outcome of reading a file: a report, or an error the user can act on.</summary>
public sealed record ReportReadResult(ValidationReport? Report, ReportReadError? Error)
{
    public bool Succeeded => Report is not null;

    internal static ReportReadResult Fail(ReportProblem problem, string subject = "", int position = 0, int declared = 0, int found = 0) =>
        new(null, new ReportReadError(problem, subject, position, declared, found));
}

/// <summary>
/// Reads an AAK validation report. It accepts only the structure AAK emits and rejects a report whose summary does not
/// agree with its results, so the counts shown are always the CLI's counts.
/// </summary>
public static class ReportReader
{
    public const string ToolName = "agentic-architecture-validator";

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 256 };

    public static ReportReadResult Read(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return ReportReadResult.Fail(ReportProblem.Empty);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Options);
        }
        catch (JsonException error)
        {
            return ReportReadResult.Fail(ReportProblem.InvalidJson, error.Message);
        }

        using (document)
        {
            return Read(document.RootElement);
        }
    }

    private static ReportReadResult Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || Text(root, "tool") != ToolName)
        {
            return ReportReadResult.Fail(ReportProblem.NotAReport);
        }

        string[] required = ["toolVersion", "generatedAt", "repositoryRevision", "project", "adapter"];
        foreach (var name in required)
        {
            if (string.IsNullOrEmpty(Text(root, name)))
            {
                return ReportReadResult.Fail(ReportProblem.MissingField, name);
            }
        }

        if (!root.TryGetProperty("summary", out var summaryElement) || summaryElement.ValueKind != JsonValueKind.Object)
        {
            return ReportReadResult.Fail(ReportProblem.MissingField, "summary");
        }

        var summary = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var status in FindingStatus.All)
        {
            if (!summaryElement.TryGetProperty(status, out var count) || count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out var value) || value < 0)
            {
                return ReportReadResult.Fail(ReportProblem.InvalidSummaryCount, status);
            }
            summary[status] = value;
        }

        if (!root.TryGetProperty("results", out var resultsElement) || resultsElement.ValueKind != JsonValueKind.Array)
        {
            return ReportReadResult.Fail(ReportProblem.MissingResults);
        }

        var findings = new List<ReportFinding>(resultsElement.GetArrayLength());
        var counted = FindingStatus.All.ToDictionary(status => status, _ => 0, StringComparer.Ordinal);
        foreach (var item in resultsElement.EnumerateArray())
        {
            var position = findings.Count + 1;
            if (item.ValueKind != JsonValueKind.Object)
            {
                return ReportReadResult.Fail(ReportProblem.InvalidResult, position: position);
            }

            var status = Text(item, "status");
            if (status is null || !counted.ContainsKey(status))
            {
                return ReportReadResult.Fail(ReportProblem.UnknownStatus, status ?? "", position);
            }

            var rule = Text(item, "rule");
            var scope = Text(item, "scope");
            var message = Text(item, "message");
            if (string.IsNullOrEmpty(rule) || string.IsNullOrEmpty(scope) || message is null)
            {
                return ReportReadResult.Fail(ReportProblem.IncompleteResult, position: position);
            }

            counted[status]++;
            findings.Add(new ReportFinding(
                position,
                rule,
                status,
                scope,
                message,
                Text(item, "reference") ?? "",
                item.TryGetProperty("evidence", out var evidence) ? evidence.GetRawText() : "{}",
                Text(item, "waiver"),
                Text(item, "review"),
                Text(item, "reviewFingerprint")));
        }

        foreach (var status in FindingStatus.All)
        {
            if (counted[status] != summary[status])
            {
                return ReportReadResult.Fail(ReportProblem.SummaryMismatch, status, declared: summary[status], found: counted[status]);
            }
        }

        var coverage = root.TryGetProperty("observation", out var observation) && observation.ValueKind == JsonValueKind.Object
            ? Text(observation, "coverage") ?? "unknown"
            : "unknown";

        return new ReportReadResult(
            new ValidationReport(
                Text(root, "project")!,
                Text(root, "repositoryRevision")!,
                Text(root, "generatedAt")!,
                Text(root, "toolVersion")!,
                Text(root, "adapter")!,
                coverage,
                summary,
                findings,
                Text(root, "policyDigest"),
                Text(root, "observedDigest")),
            null);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
