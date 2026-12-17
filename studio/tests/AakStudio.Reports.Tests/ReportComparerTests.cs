using AakStudio.Reports.Features.ReportBrowsing;
using AakStudio.Reports.Features.ReportComparison;

namespace AakStudio.Reports.Tests;

public sealed class ReportComparerTests
{
    [Fact]
    public void Exact_fingerprints_pair_even_among_several_candidates()
    {
        var before = Report(F("FEAT001", "REVIEW_REQUIRED", "s", "m1", fingerprint: "a"), F("FEAT001", "REVIEW_REQUIRED", "s", "m2", fingerprint: "b"));
        var after = Report(F("FEAT001", "REVIEWED", "s", "m1", fingerprint: "a"), F("FEAT001", "REVIEW_REQUIRED", "s", "m2", fingerprint: "b"));

        var comparison = ReportComparer.Compare(before, after);

        Assert.All(comparison.Entries, entry => Assert.Equal(MatchKind.ExactFingerprint, entry.Match));
        Assert.Equal(1, comparison.Count(FindingChange.StatusChanged));
        Assert.Equal(1, comparison.Count(FindingChange.Unchanged));
    }

    [Fact]
    public void A_single_finding_per_rule_and_scope_pairs_and_reports_status_and_evidence_changes()
    {
        var comparison = ReportComparer.Compare(
            Report(F("DEP001", "FAIL", "src/A", "m", evidence: """{"edge":1}""")),
            Report(F("DEP001", "PASS", "src/A", "m2", evidence: """{"edge":2}""")));

        var entry = Assert.Single(comparison.Entries);
        Assert.Equal(FindingChange.StatusChanged, entry.Change);
        Assert.Equal(MatchKind.RuleAndScope, entry.Match);
        Assert.True(entry.EvidenceChanged);
        Assert.Equal(("FAIL", "PASS"), (entry.BeforeStatus, entry.AfterStatus));
    }

    [Fact]
    public void Findings_on_one_side_appear_or_disappear()
    {
        var comparison = ReportComparer.Compare(
            Report(F("DEP001", "FAIL", "src/A", "m")),
            Report(F("DEP003", "FAIL", "src/B", "m")));

        Assert.Equal(1, comparison.Count(FindingChange.Disappeared));
        Assert.Equal(1, comparison.Count(FindingChange.Appeared));
        Assert.All(comparison.Entries, entry => Assert.Equal(MatchKind.None, entry.Match));
    }

    [Fact]
    public void Indistinguishable_candidates_stay_uncertain()
    {
        var comparison = ReportComparer.Compare(
            Report(F("DEP003", "FAIL", "src/A", "one"), F("DEP003", "FAIL", "src/A", "two")),
            Report(F("DEP003", "FAIL", "src/A", "three"), F("DEP003", "PASS", "src/A", "four")));

        var entry = Assert.Single(comparison.Entries);
        Assert.Equal(FindingChange.Uncertain, entry.Change);
        Assert.Equal(MatchKind.Uncertain, entry.Match);
        Assert.Equal(2, entry.Before.Count);
        Assert.Equal(2, entry.After.Count);
    }

    [Fact]
    public void A_repeated_fingerprint_proves_nothing()
    {
        var comparison = ReportComparer.Compare(
            Report(F("FEAT001", "REVIEW_REQUIRED", "s", "x", fingerprint: "same"), F("FEAT001", "REVIEW_REQUIRED", "s", "y", fingerprint: "same")),
            Report(F("FEAT001", "REVIEW_REQUIRED", "s", "z", fingerprint: "same")));

        Assert.Equal(FindingChange.Uncertain, Assert.Single(comparison.Entries).Change);
    }

    [Fact]
    public void Identical_content_pairs_among_candidates_and_leaves_the_rest_uncertain()
    {
        var comparison = ReportComparer.Compare(
            Report(F("DEP003", "FAIL", "src/A", "kept"), F("DEP003", "FAIL", "src/A", "old")),
            Report(F("DEP003", "FAIL", "src/A", "kept"), F("DEP003", "FAIL", "src/A", "new")));

        Assert.Contains(comparison.Entries, e => e.Change == FindingChange.Unchanged && e.Before[0].Message == "kept");
        var rest = Assert.Single(comparison.Entries, e => e.Before[0].Message == "old");
        Assert.Equal(("new", MatchKind.RuleAndScope, FindingChange.Unchanged), (rest.After[0].Message, rest.Match, rest.Change));
    }

    [Fact]
    public void Comparing_a_report_with_itself_changes_nothing()
    {
        var (json, _) = KitReports.Validate("examples/dotnet-invalid");
        var report = ReportReader.Read(json).Report!;

        var comparison = ReportComparer.Compare(report, report);

        Assert.Equal(report.Findings.Count, comparison.Count(FindingChange.Unchanged));
        Assert.True(comparison.SameProject);
    }

    [Fact]
    public void Real_reports_of_different_projects_compare_with_a_warning()
    {
        var valid = ReportReader.Read(KitReports.Validate("examples/dotnet-valid").Json).Report!;
        var invalid = ReportReader.Read(KitReports.Validate("examples/dotnet-invalid").Json).Report!;

        var comparison = ReportComparer.Compare(valid, invalid);

        Assert.False(comparison.SameProject);
        Assert.Equal(valid.Findings.Count, comparison.Entries.Sum(entry => entry.Before.Count));
        Assert.Equal(invalid.Findings.Count, comparison.Entries.Sum(entry => entry.After.Count));
        Assert.Contains(comparison.Entries, entry => entry.Rule == "DEP001" && entry.AfterStatus == "FAIL");
    }

    private static ReportFinding F(string rule, string status, string scope, string message, string evidence = "{}", string? fingerprint = null) =>
        new(0, rule, status, scope, message, "", evidence, null, null, fingerprint);

    private static ValidationReport Report(params ReportFinding[] findings) =>
        new("p", "rev", "2026-12-16T00:00:00Z", "0.5.0", "dotnet", "unavailable",
            FindingStatus.All.ToDictionary(status => status, status => findings.Count(f => f.Status == status)), findings);
}
