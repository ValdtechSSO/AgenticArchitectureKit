using System.Text.Json;
using AakStudio.Reports.Features.ReportBrowsing;

namespace AakStudio.Reports.Features.GovernanceRecords;

public sealed record ReviewRecord(string Id, string Rule, string Scope, string Fingerprint, string Decision, string AuthorityId,
    IReadOnlyList<string> ReviewedBy, string? ExpiresOn, IReadOnlyList<string> ReviewWhen);

public sealed record WaiverRecord(string Id, string Rule, string Scope, string Decision, string Reason, string Risk,
    IReadOnlyList<string> AuthorizedBy, string? ExpiresOn, IReadOnlyList<string> ReviewWhen);

public sealed record Authority(string Id, string DisplayName, IReadOnlyList<string> Principals, IReadOnlyList<string> ProtectedScopes);

/// <summary>How the engine applied a record in the loaded validation. Nothing here is decided by AAK Studio.</summary>
public enum RecordState
{
    Applied,
    Stale,
    NeedsJustification,
    Invalid,
    NotApplied,
}

/// <summary>A record with the state the engine gave it, the findings it covers, and the engine's messages about it.</summary>
public sealed record RecordStatus<T>(T Record, RecordState State, IReadOnlyList<ReportFinding> Covers, IReadOnlyList<string> Messages);

/// <summary>Reviews, waivers and authorities as declared, next to the validation that states how they apply.</summary>
public sealed record GovernanceSnapshot(
    ValidationReport Report,
    IReadOnlyList<ReviewRecord> Reviews,
    IReadOnlyList<WaiverRecord> Waivers,
    IReadOnlyList<Authority> Authorities,
    string AuthorityMode,
    string ReviewsFile,
    string WaiversFile)
{
    private static readonly HashSet<string> GovernanceRules = ["REV001", "WVR001"];

    /// <summary>Findings that need a semantic review, each with the exact fingerprint a review must name.</summary>
    public IReadOnlyList<ReportFinding> PendingReviews =>
        Report.Findings.Where(f => f.Status == FindingStatus.ReviewRequired && f.Fingerprint is not null && !GovernanceRules.Contains(f.Rule)).ToList();

    /// <summary>Failing findings a waiver could cover, if the authority accepts the deviation.</summary>
    public IReadOnlyList<ReportFinding> Waivable =>
        Report.Findings.Where(f => f.Status == FindingStatus.Fail && !GovernanceRules.Contains(f.Rule)).ToList();

    public IReadOnlyList<RecordStatus<ReviewRecord>> ReviewStatuses => Reviews.Select(review =>
    {
        var covers = Report.Findings.Where(f => f.Review == review.Id && f.Status == FindingStatus.Reviewed).ToList();
        var notes = About("REV001", "review", review.Id);
        var state = covers.Count > 0 ? RecordState.Applied
            : notes.Any(n => n.Status == FindingStatus.Fail) ? RecordState.Invalid
            : notes.Any(n => n.Status == FindingStatus.ReviewRequired) ? RecordState.Stale
            : RecordState.NotApplied;
        return new RecordStatus<ReviewRecord>(review, state, covers, notes.Select(n => n.Message).ToList());
    }).ToList();

    public IReadOnlyList<RecordStatus<WaiverRecord>> WaiverStatuses => Waivers.Select(waiver =>
    {
        var covers = Report.Findings.Where(f => f.Waiver == waiver.Id && f.Status == FindingStatus.Waived).ToList();
        var notes = About("WVR001", "waiver", waiver.Id);
        var state = notes.Any(n => n.Status == FindingStatus.Fail) ? RecordState.Invalid
            : covers.Count > 0 && notes.Any(n => n.Status == FindingStatus.ReviewRequired) ? RecordState.NeedsJustification
            : covers.Count > 0 ? RecordState.Applied
            : RecordState.NotApplied;
        return new RecordStatus<WaiverRecord>(waiver, state, covers, notes.Select(n => n.Message).ToList());
    }).ToList();

    private List<ReportFinding> About(string rule, string field, string id) =>
        Report.Findings.Where(f => f.Rule == rule && EvidenceNames(f, field, id)).ToList();

    private static bool EvidenceNames(ReportFinding finding, string field, string id)
    {
        try
        {
            using var document = JsonDocument.Parse(finding.Evidence);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == id;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>Reads the bridge's governance view. The validation inside it is read by the report reader, unchanged.</summary>
public static class GovernanceReader
{
    public static GovernanceSnapshot? Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("report", out var report) || report.ValueKind != JsonValueKind.Object) return null;
            var read = ReportReader.Read(report.GetRawText());
            if (!read.Succeeded) return null;

            var reviews = Items(root, "reviews").Select(item => new ReviewRecord(
                Text(item, "id") ?? "", Text(item, "rule") ?? "", Text(item, "scope") ?? "", Text(item, "subjectFingerprint") ?? "",
                Text(item, "decision") ?? "", Text(item, "authorityId") ?? "", Strings(item, "reviewedBy"), Text(item, "expiresOn"),
                Strings(item, "reviewWhen"))).ToList();
            var waivers = Items(root, "waivers").Select(item => new WaiverRecord(
                Text(item, "id") ?? "", Text(item, "rule") ?? "", Text(item, "scope") ?? "", Text(item, "decision") ?? "",
                Text(item, "reason") ?? "", Text(item, "risk") ?? "", Strings(item, "authorizedBy"), Text(item, "expiresOn"),
                Strings(item, "reviewWhen"))).ToList();

            var authorities = new List<Authority>();
            var mode = "team";
            if (root.TryGetProperty("authorities", out var declared) && declared.ValueKind == JsonValueKind.Object)
            {
                if (declared.TryGetProperty("enforcement", out var enforcement)) mode = Text(enforcement, "mode") ?? "team";
                authorities.AddRange(Items(declared, "authorities").Select(item => new Authority(
                    Text(item, "id") ?? "", Text(item, "displayName") ?? "", Strings(item, "principals"), Strings(item, "protectedScopes"))));
            }

            var files = root.TryGetProperty("files", out var f) ? f : default;
            return new GovernanceSnapshot(read.Report!, reviews, waivers, authorities, mode,
                Text(files, "reviews") ?? ".agentic/policies/architecture/reviews.json",
                Text(files, "waivers") ?? ".agentic/policies/architecture/waivers.json");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static IReadOnlyList<string> Strings(JsonElement element, string name) =>
        Items(element, name).Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!).ToList();

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
