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

        Assert.True(result.Succeeded, result.Error);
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
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"tool":"something-else"}""")]
    public void Files_that_are_not_reports_are_rejected_with_a_message(string json)
    {
        var result = ReportReader.Read(json);

        Assert.False(result.Succeeded);
        Assert.Contains("aak validate --format json", result.Error);
    }

    [Fact]
    public void A_summary_that_disagrees_with_the_results_is_rejected()
    {
        var result = ReportReader.Read(Report("""{"rule":"DEP001","status":"FAIL","scope":"s","message":"m"}""", fail: 2));

        Assert.False(result.Succeeded);
        Assert.Contains("modified or truncated", result.Error);
    }

    [Fact]
    public void An_unknown_status_is_rejected_as_incompatible()
    {
        var result = ReportReader.Read(Report("""{"rule":"DEP001","status":"MAYBE","scope":"s","message":"m"}"""));

        Assert.False(result.Succeeded);
        Assert.Contains("cannot read", result.Error);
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

    private static string Report(string result, int fail = 0) => $$"""
        {"tool":"agentic-architecture-validator","toolVersion":"0.5.0","generatedAt":"2026-12-16T00:00:00Z",
         "repositoryRevision":"abc","project":"p","adapter":"dotnet","observation":{"coverage":"unavailable"},
         "summary":{"PASS":0,"FAIL":{{fail}},"WAIVED":0,"REVIEWED":0,"NOT_APPLICABLE":0,"REVIEW_REQUIRED":0},
         "results":[{{result}}]}
        """;
}
