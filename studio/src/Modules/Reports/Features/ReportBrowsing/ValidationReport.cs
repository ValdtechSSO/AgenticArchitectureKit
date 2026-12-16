namespace AakStudio.Reports.Features.ReportBrowsing;

/// <summary>The finding states AAK reports, in the order the CLI prints its summary.</summary>
public static class FindingStatus
{
    public const string Pass = "PASS";
    public const string Fail = "FAIL";
    public const string Waived = "WAIVED";
    public const string Reviewed = "REVIEWED";
    public const string NotApplicable = "NOT_APPLICABLE";
    public const string ReviewRequired = "REVIEW_REQUIRED";

    public static IReadOnlyList<string> All { get; } = [Pass, Fail, Waived, Reviewed, NotApplicable, ReviewRequired];

    /// <summary>Findings that still need action: a failure or a pending review.</summary>
    public static bool IsUnresolved(string status) => status is Fail or ReviewRequired;

    /// <summary>Sort key that puts the states needing attention first.</summary>
    public static int Rank(string status) => status switch
    {
        Fail => 0,
        ReviewRequired => 1,
        Waived => 2,
        Reviewed => 3,
        Pass => 4,
        NotApplicable => 5,
        _ => 6,
    };
}

/// <summary>One validation report produced by <c>aak validate --format json</c>, read without modification.</summary>
public sealed record ValidationReport(
    string Project,
    string RepositoryRevision,
    string GeneratedAt,
    string ToolVersion,
    string Adapter,
    string ObservationCoverage,
    IReadOnlyDictionary<string, int> Summary,
    IReadOnlyList<ReportFinding> Findings,
    string? PolicyDigest = null,
    string? ObservedDigest = null)
{
    public int UnresolvedCount => Summary[FindingStatus.Fail] + Summary[FindingStatus.ReviewRequired];
}

/// <summary>
/// One result of the report. Rule identifiers, messages and evidence stay exactly as AAK wrote them. <see cref="Fingerprint"/>
/// is AAK's <c>reviewFingerprint</c>, present for findings that a review can acknowledge.
/// </summary>
public sealed record ReportFinding(
    int Position,
    string Rule,
    string Status,
    string Scope,
    string Message,
    string Reference,
    string Evidence,
    string? Waiver,
    string? Review,
    string? Fingerprint = null);
