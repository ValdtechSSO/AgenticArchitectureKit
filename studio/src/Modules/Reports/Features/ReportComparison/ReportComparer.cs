using AakStudio.Reports.Features.ReportBrowsing;

namespace AakStudio.Reports.Features.ReportComparison;

/// <summary>What happened to a finding between the earlier and the later report.</summary>
public enum FindingChange
{
    /// <summary>The findings could not be paired with certainty; both sides are shown and nothing is claimed.</summary>
    Uncertain,
    StatusChanged,
    Appeared,
    Disappeared,
    Unchanged,
}

/// <summary>How the two sides were paired.</summary>
public enum MatchKind
{
    /// <summary>Both findings carry the same AAK review fingerprint.</summary>
    ExactFingerprint,

    /// <summary>The only finding with this rule and scope on each side, or the only one with identical content.</summary>
    RuleAndScope,

    /// <summary>Several findings share the rule and scope and nothing tells them apart.</summary>
    Uncertain,

    /// <summary>The finding exists on one side only.</summary>
    None,
}

/// <summary>
/// One row of a comparison. A paired row has one finding per side; an uncertain row keeps every candidate of its rule and
/// scope on both sides.
/// </summary>
public sealed record ComparisonEntry(
    string Rule,
    string Scope,
    FindingChange Change,
    MatchKind Match,
    IReadOnlyList<ReportFinding> Before,
    IReadOnlyList<ReportFinding> After)
{
    /// <summary>The paired findings differ in evidence or review fingerprint, whatever their status.</summary>
    public bool EvidenceChanged =>
        Before.Count == 1 && After.Count == 1
        && (Before[0].Evidence != After[0].Evidence || Before[0].Fingerprint != After[0].Fingerprint);

    public string? BeforeStatus => Before.Count == 1 ? Before[0].Status : null;

    public string? AfterStatus => After.Count == 1 ? After[0].Status : null;
}

/// <summary>Two reports side by side and every change between their findings.</summary>
public sealed record ReportComparison(ValidationReport Before, ValidationReport After, IReadOnlyList<ComparisonEntry> Entries)
{
    public bool SameProject => Before.Project == After.Project;

    public bool SameToolVersion => Before.ToolVersion == After.ToolVersion;

    public int Count(FindingChange change) => Entries.Count(entry => entry.Change == change);
}

/// <summary>
/// Pairs the findings of two reports by rule and scope. An exact review fingerprint pairs first; otherwise a finding pairs
/// only when it is the single one of its rule and scope on both sides, or the single one with identical content. Anything
/// else stays uncertain: the comparison never invents a match.
/// </summary>
public static class ReportComparer
{
    public static ReportComparison Compare(ValidationReport before, ValidationReport after)
    {
        var earlier = Group(before.Findings);
        var later = Group(after.Findings);
        var entries = new List<ComparisonEntry>();

        foreach (var key in earlier.Keys.Union(later.Keys).OrderBy(key => key.Rule, StringComparer.Ordinal).ThenBy(key => key.Scope, StringComparer.Ordinal))
        {
            var left = earlier.TryGetValue(key, out var l) ? new List<ReportFinding>(l) : [];
            var right = later.TryGetValue(key, out var r) ? new List<ReportFinding>(r) : [];

            PairByFingerprint(key, left, right, entries);
            PairByContent(key, left, right, entries);

            if (left.Count == 1 && right.Count == 1)
            {
                entries.Add(Paired(key, left[0], right[0], MatchKind.RuleAndScope));
            }
            else if (left.Count > 0 && right.Count > 0)
            {
                entries.Add(new ComparisonEntry(key.Rule, key.Scope, FindingChange.Uncertain, MatchKind.Uncertain, left, right));
            }
            else
            {
                entries.AddRange(left.Select(finding => new ComparisonEntry(key.Rule, key.Scope, FindingChange.Disappeared, MatchKind.None, [finding], [])));
                entries.AddRange(right.Select(finding => new ComparisonEntry(key.Rule, key.Scope, FindingChange.Appeared, MatchKind.None, [], [finding])));
            }
        }

        entries.Sort((a, b) => a.Change.CompareTo(b.Change));
        return new ReportComparison(before, after, entries);
    }

    private static Dictionary<(string Rule, string Scope), List<ReportFinding>> Group(IReadOnlyList<ReportFinding> findings)
    {
        var groups = new Dictionary<(string Rule, string Scope), List<ReportFinding>>();
        foreach (var finding in findings)
        {
            var key = (finding.Rule, finding.Scope);
            if (!groups.TryGetValue(key, out var group)) groups[key] = group = [];
            group.Add(finding);
        }
        return groups;
    }

    // A fingerprint pairs only when it is unique on both sides; a repeated fingerprint proves nothing about which is which.
    private static void PairByFingerprint((string Rule, string Scope) key, List<ReportFinding> left, List<ReportFinding> right, List<ComparisonEntry> entries)
    {
        foreach (var fingerprint in left.Select(f => f.Fingerprint).Where(f => f is not null).Distinct().ToList())
        {
            var leftMatches = left.Where(f => f.Fingerprint == fingerprint).ToList();
            var rightMatches = right.Where(f => f.Fingerprint == fingerprint).ToList();
            if (leftMatches.Count != 1 || rightMatches.Count != 1) continue;
            entries.Add(Paired(key, leftMatches[0], rightMatches[0], MatchKind.ExactFingerprint));
            left.Remove(leftMatches[0]);
            right.Remove(rightMatches[0]);
        }
    }

    // Among several candidates, a finding whose message and evidence are identical and unique on both sides is the same one.
    private static void PairByContent((string Rule, string Scope) key, List<ReportFinding> left, List<ReportFinding> right, List<ComparisonEntry> entries)
    {
        if (left.Count <= 1 && right.Count <= 1) return;
        foreach (var candidate in left.ToList())
        {
            var leftMatches = left.Where(f => SameContent(f, candidate)).ToList();
            var rightMatches = right.Where(f => SameContent(f, candidate)).ToList();
            if (leftMatches.Count != 1 || rightMatches.Count != 1) continue;
            entries.Add(Paired(key, leftMatches[0], rightMatches[0], MatchKind.RuleAndScope));
            left.Remove(leftMatches[0]);
            right.Remove(rightMatches[0]);
        }
    }

    private static bool SameContent(ReportFinding a, ReportFinding b) => a.Message == b.Message && a.Evidence == b.Evidence;

    private static ComparisonEntry Paired((string Rule, string Scope) key, ReportFinding before, ReportFinding after, MatchKind match) =>
        new(key.Rule, key.Scope, before.Status == after.Status ? FindingChange.Unchanged : FindingChange.StatusChanged, match, [before], [after]);
}
