using System.Text.Json;

namespace AakStudio.Reports.Features.ReportBrowsing;

/// <summary>The outcome of reading a file: a report, or a message the user can act on.</summary>
public sealed record ReportReadResult(ValidationReport? Report, string? Error)
{
    public bool Succeeded => Report is not null;

    internal static ReportReadResult Fail(string error) => new(null, error);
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
            return ReportReadResult.Fail("The file is empty. Choose the JSON written by `aak validate --format json`.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Options);
        }
        catch (JsonException error)
        {
            return ReportReadResult.Fail($"The file is not valid JSON ({error.Message}). Choose the JSON written by `aak validate --format json`.");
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
            return ReportReadResult.Fail("This file is not an AAK validation report. Choose the JSON written by `aak validate --format json`.");
        }

        string[] required = ["toolVersion", "generatedAt", "repositoryRevision", "project", "adapter"];
        foreach (var name in required)
        {
            if (string.IsNullOrEmpty(Text(root, name)))
            {
                return ReportReadResult.Fail($"The report has no `{name}`. Generate it again with the installed `aak`.");
            }
        }

        if (!root.TryGetProperty("summary", out var summaryElement) || summaryElement.ValueKind != JsonValueKind.Object)
        {
            return ReportReadResult.Fail("The report has no `summary`. Generate it again with the installed `aak`.");
        }

        var summary = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var status in FindingStatus.All)
        {
            if (!summaryElement.TryGetProperty(status, out var count) || count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out var value) || value < 0)
            {
                return ReportReadResult.Fail($"The report summary has no valid `{status}` count. This version of AAK Studio cannot read it.");
            }
            summary[status] = value;
        }

        if (!root.TryGetProperty("results", out var resultsElement) || resultsElement.ValueKind != JsonValueKind.Array)
        {
            return ReportReadResult.Fail("The report has no `results`. Generate it again with the installed `aak`.");
        }

        var findings = new List<ReportFinding>(resultsElement.GetArrayLength());
        var counted = FindingStatus.All.ToDictionary(status => status, _ => 0, StringComparer.Ordinal);
        foreach (var item in resultsElement.EnumerateArray())
        {
            var position = findings.Count + 1;
            if (item.ValueKind != JsonValueKind.Object)
            {
                return ReportReadResult.Fail($"Result {position} is not an object. This version of AAK Studio cannot read the report.");
            }

            var status = Text(item, "status");
            if (status is null || !counted.ContainsKey(status))
            {
                return ReportReadResult.Fail($"Result {position} has an unknown status `{status}`. This version of AAK Studio cannot read the report.");
            }

            var rule = Text(item, "rule");
            var scope = Text(item, "scope");
            var message = Text(item, "message");
            if (string.IsNullOrEmpty(rule) || string.IsNullOrEmpty(scope) || message is null)
            {
                return ReportReadResult.Fail($"Result {position} has no rule, scope or message. Generate the report again with the installed `aak`.");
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
                Text(item, "review")));
        }

        foreach (var status in FindingStatus.All)
        {
            if (counted[status] != summary[status])
            {
                return ReportReadResult.Fail($"The report summary says {summary[status]} {status} but its results contain {counted[status]}. The file was modified or truncated.");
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
                findings),
            null);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
