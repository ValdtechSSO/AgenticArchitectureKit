using AakStudio.Reports.Features.ArchitectureMap;
using AakStudio.Reports.Features.ReportBrowsing;

namespace AakStudio.Reports.Tests;

public sealed class ArchitectureMapTests
{
    [Fact]
    public void The_invalid_dependency_links_two_declared_owners_and_its_findings()
    {
        var snapshot = ArchitectureReader.Read(KitReports.Architecture("examples/dotnet-invalid"))!;
        var report = ReportReader.Read(KitReports.Validate("examples/dotnet-invalid").Json).Report!;

        var projection = ArchitectureMapper.Project(snapshot);
        var link = Assert.Single(projection.Links);
        Assert.Equal(("module:orders", "host:cli", 1), (link.From, link.To, link.Count));
        Assert.Equal("exact", link.Confidence);

        var violations = ViolationLinker.Link(snapshot, report);
        Assert.True(violations.SameInputs);
        var edge = Assert.Single(violations.ByEdge.Keys);
        Assert.Equal("Example.Cli", edge.To);
        Assert.Equal(["DEP001", "DEP003"], violations.ByEdge[edge].Select(f => f.Rule).Order());
    }

    [Fact]
    public void A_report_from_other_inputs_links_nothing()
    {
        var snapshot = ArchitectureReader.Read(KitReports.Architecture("examples/dotnet-invalid"))!;
        var report = ReportReader.Read(KitReports.Validate("examples/dotnet-invalid").Json).Report!;

        var stale = ViolationLinker.Link(snapshot, report with { ObservedDigest = "sha256:" + new string('0', 64) });
        var otherProject = ViolationLinker.Link(snapshot, ReportReader.Read(KitReports.Validate("examples/dotnet-valid").Json).Report!);

        Assert.False(stale.SameInputs);
        Assert.Empty(stale.ByEdge);
        Assert.False(otherProject.SameInputs);
        Assert.False(ViolationLinker.Link(snapshot, null).SameInputs);
    }

    [Fact]
    public void The_valid_example_has_a_host_to_module_link_without_violations()
    {
        var snapshot = ArchitectureReader.Read(KitReports.Architecture("examples/dotnet-valid"))!;
        var report = ReportReader.Read(KitReports.Validate("examples/dotnet-valid").Json).Report!;

        var projection = ArchitectureMapper.Project(snapshot, "host:cli");

        Assert.Contains(projection.Links, link => link.From == "host:cli" && link.To == "module:orders");
        Assert.Equal("host:cli", projection.Expanded);
        Assert.NotEmpty(projection.ExpandedProjects);
        Assert.All(projection.ExpandedEdges, edge => Assert.True(edge.FromOwner == "host:cli" || edge.ToOwner == "host:cli"));
        var violations = ViolationLinker.Link(snapshot, report);
        Assert.True(violations.SameInputs);
        Assert.Empty(violations.ByEdge);
        Assert.Contains(snapshot.DeclaredPermissions, permission => permission.From.Contains("Cli") && permission.To.Contains("Orders"));
    }

    [Fact]
    public void Edges_without_a_single_owner_stay_visible_apart()
    {
        const string json = """
            {"project":"p","adapter":"dotnet",
             "inputs":{"repositoryRevision":"abc","policyDigest":"sha256:p","observedDigest":"sha256:o"},
             "declared":{"modules":[{"id":"orders","root":"src/Orders"}],"hosts":[{"id":"cli","root":"src/Cli"}],"projects":[],
                         "allowedProjectDependencies":[],"dependencyRules":[]},
             "observed":{"projects":[],"semantic":{"coverage":"unavailable"},"edges":[
               {"level":"source","from":"Orders","to":"Vendor.Lib","fromOwner":"module:orders","toOwner":null,"resolved":false,
                "sourcePath":"src/Orders/A.cs","kind":"using-directive","provider":"dotnet-adapter","resolution":"syntactic","confidence":"exact","toOwnerCandidates":[]},
               {"level":"source","from":"Stray","to":"Orders","fromOwner":null,"toOwner":"module:orders","resolved":true,
                "sourcePath":"tools/S.cs","kind":"using-directive","provider":"dotnet-adapter","resolution":"syntactic","confidence":"exact","toOwnerCandidates":["module:orders"]},
               {"level":"source","from":"Cli","to":"Orders","fromOwner":"host:cli","toOwner":"module:orders","resolved":true,
                "sourcePath":"src/Cli/P.cs","kind":"using-directive","provider":"dotnet-adapter","resolution":"syntactic","confidence":"inferred","toOwnerCandidates":["module:orders"]}]}}
            """;

        var snapshot = ArchitectureReader.Read(json)!;
        var projection = ArchitectureMapper.Project(snapshot);

        Assert.Equal(2, projection.Unattributed.Count);
        Assert.Equal("inferred", Assert.Single(projection.Links).Confidence);
        Assert.Equal("unavailable", snapshot.SemanticCoverage);
        Assert.Null(ArchitectureReader.Read("""{"declared":{},"observed":{}}"""));
    }
}
