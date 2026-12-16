using AakStudio.Reports.Features.ReportBrowsing;

namespace AakStudio.Reports.Tests;

public sealed class ReportReaderTests
{
    [Theory]
    [InlineData(".", 0, 0, 0)]
    [InlineData("examples/dotnet-valid", 0, 1, 1)]
    [InlineData("examples/dotnet-invalid", 2, 1, 1)]
    public void Baseline_reports_match_the_cli(string root, int fail, int reviewRequired, int strictExit)
    {
        var (json, exitCode) = KitReports.Validate(root);

        var result = ReportReader.Read(json);

        Assert.True(result.Succeeded, result.Error?.ToString());
        Assert.Equal(strictExit, exitCode);
        Assert.Equal(fail, result.Report!.Summary[FindingStatus.Fail]);
        Assert.Equal(reviewRequired, result.Report.Summary[FindingStatus.ReviewRequired]);
        Assert.Equal(fail + reviewRequired, result.Report.UnresolvedCount);
        Assert.Equal(result.Report.Summary.Values.Sum(), result.Report.Findings.Count);
    }

    [Fact]
    public void Rule_identifiers_and_evidence_are_kept_verbatim()
    {
        var result = ReportReader.Read(Report("""{"rule":"DEP001","status":"FAIL","scope":"src/A","message":"<b>x</b>","reference":"r","evidence":{"edge":"A -> B"}}""", fail: 1));

        var finding = Assert.Single(result.Report!.Findings);
        Assert.Equal("DEP001", finding.Rule);
        Assert.Equal("<b>x</b>", finding.Message);
        Assert.Equal("""{"edge":"A -> B"}""", finding.Evidence);
    }

    [Theory]
    [InlineData("", ReportProblem.Empty)]
    [InlineData("not json", ReportProblem.InvalidJson)]
    [InlineData("[]", ReportProblem.NotAReport)]
    [InlineData("""{"tool":"something-else"}""", ReportProblem.NotAReport)]
    [InlineData("""{"tool":"agentic-architecture-validator"}""", ReportProblem.MissingField)]
    public void Files_that_are_not_reports_are_rejected_with_a_reason(string json, ReportProblem problem)
    {
        var result = ReportReader.Read(json);

        Assert.False(result.Succeeded);
        Assert.Equal(problem, result.Error!.Problem);
    }

    [Fact]
    public void A_summary_that_disagrees_with_the_results_is_rejected()
    {
        var result = ReportReader.Read(Report("""{"rule":"DEP001","status":"FAIL","scope":"s","message":"m"}""", fail: 2));

        Assert.False(result.Succeeded);
        Assert.Equal(new ReportReadError(ReportProblem.SummaryMismatch, "FAIL", Declared: 2, Found: 1), result.Error);
    }

    [Fact]
    public void An_unknown_status_is_rejected_as_incompatible()
    {
        var result = ReportReader.Read(Report("""{"rule":"DEP001","status":"MAYBE","scope":"s","message":"m"}"""));

        Assert.False(result.Succeeded);
        Assert.Equal(new ReportReadError(ReportProblem.UnknownStatus, "MAYBE", Position: 1), result.Error);
    }

    [Fact]
    public void Filters_select_unresolved_status_and_text()
    {
        var findings = new[]
        {
            new ReportFinding(1, "DEP001", FindingStatus.Fail, "src/A", "edge", "", "{}", null, null),
            new ReportFinding(2, "FEAT001", FindingStatus.ReviewRequired, "src/B", "cohesion", "", "{}", null, null),
            new ReportFinding(3, "POL001", FindingStatus.Pass, "policy", "valid", "", "{}", null, null),
        };

        Assert.Equal([1, 2], new FindingFilter(UnresolvedOnly: true).Apply(findings).Select(f => f.Position));
        Assert.Equal([3], new FindingFilter(Status: FindingStatus.Pass).Apply(findings).Select(f => f.Position));
        Assert.Equal([2], new FindingFilter(Text: "feat").Apply(findings).Select(f => f.Position));
        Assert.Equal(3, FindingFilter.Everything.Apply(findings).Count);
    }

    [Fact]
    public void Review_fingerprints_are_kept()
    {
        var result = ReportReader.Read(Report("""{"rule":"FEAT001","status":"REVIEW_REQUIRED","scope":"s","message":"m","reviewFingerprint":"abc"}""", reviewRequired: 1));

        Assert.Equal("abc", Assert.Single(result.Report!.Findings).Fingerprint);
    }

    internal static string Report(string results, int fail = 0, int pass = 0, int reviewRequired = 0, string project = "p") => $$"""
        {"tool":"agentic-architecture-validator","toolVersion":"0.5.0","generatedAt":"2026-12-16T00:00:00Z",
         "repositoryRevision":"abc","project":"{{project}}","adapter":"dotnet","observation":{"coverage":"unavailable"},
         "summary":{"PASS":{{pass}},"FAIL":{{fail}},"WAIVED":0,"REVIEWED":0,"NOT_APPLICABLE":0,"REVIEW_REQUIRED":{{reviewRequired}}},
         "results":[{{results}}]}
        """;
}
