using System.Diagnostics;
using System.Text.Json.Nodes;
using AakStudio.Reports.Features.GovernanceRecords;
using AakStudio.Reports.Features.ReportBrowsing;

namespace AakStudio.Reports.Tests;

public sealed class GovernanceRecordsTests
{
    private const string Decision = "architecture/decisions/ADR-001-compact-boundary.md";

    [Fact]
    public void Pending_reviews_and_waivable_failures_come_from_the_engine()
    {
        using var repository = new Repository();
        var snapshot = GovernanceReader.Read(repository.Governance())!;

        var pending = Assert.Single(snapshot.PendingReviews);
        Assert.Equal("FEAT001", pending.Rule);
        Assert.Equal(64, pending.Fingerprint!.Length);
        Assert.Equal(["DEP001", "DEP003"], snapshot.Waivable.Select(f => f.Rule).Order());
        Assert.Equal("example-maintainers", Assert.Single(snapshot.Authorities).Id);
        Assert.Empty(snapshot.ReviewStatuses);
    }

    [Fact]
    public void A_stale_review_is_stale_and_its_subject_stays_pending()
    {
        using var repository = new Repository();
        var pending = GovernanceReader.Read(repository.Governance())!.PendingReviews[0];
        repository.Write("reviews.json", "reviews", new JsonObject
        {
            ["id"] = "STALE-REVIEW", ["rule"] = pending.Rule, ["ruleDigest"] = repository.RuleDigest(pending.Rule), ["scope"] = pending.Scope,
            ["subjectFingerprint"] = new string('f', 64), ["decision"] = "Older subject.", ["authorityId"] = "example-maintainers",
            ["reviewedBy"] = new JsonArray("@example-maintainer"), ["approvalEvidence"] = "github-pr-review:1",
            ["authorizedBy"] = new JsonArray(Decision), ["reviewedAtRevision"] = repository.Head, ["reviewWhen"] = new JsonArray("The subject changes"),
        });

        var snapshot = GovernanceReader.Read(repository.Governance())!;

        var status = Assert.Single(snapshot.ReviewStatuses);
        Assert.Equal(RecordState.Stale, status.State);
        Assert.Contains(snapshot.PendingReviews, f => f.Rule == pending.Rule && f.Scope == pending.Scope);
    }

    [Fact]
    public void An_authorized_waiver_keeps_its_finding_waived_and_a_placeholder_is_invalid()
    {
        using var repository = new Repository();
        var failing = GovernanceReader.Read(repository.Governance())!.Waivable.First(f => f.Rule == "DEP001");
        JsonObject Waiver(string decision) => new()
        {
            ["id"] = "WAIVER-DEP001-001", ["rule"] = "DEP001", ["ruleDigest"] = repository.RuleDigest("DEP001"), ["scope"] = failing.Scope,
            ["decision"] = "Temporary import.", ["reason"] = "Migration.", ["risk"] = "Coupling.",
            ["authorizedBy"] = new JsonArray(decision), ["reviewWhen"] = new JsonArray("The import is removed."),
        };

        repository.Write("waivers.json", "waivers", Waiver("architecture/decisions/REPLACE-WITH-ACCEPTED-DECISION.md"));
        var placeholder = GovernanceReader.Read(repository.Governance())!;
        Assert.Equal(RecordState.Invalid, Assert.Single(placeholder.WaiverStatuses).State);
        Assert.Contains(placeholder.Report.Findings, f => f.Rule == "DEP001" && f.Scope == failing.Scope && f.Status == FindingStatus.Fail);

        repository.Write("waivers.json", "waivers", Waiver(Decision));
        var authorized = GovernanceReader.Read(repository.Governance())!;
        var status = Assert.Single(authorized.WaiverStatuses);
        Assert.Equal(RecordState.Applied, status.State);
        Assert.Equal(FindingStatus.Waived, Assert.Single(status.Covers).Status);
    }

    /// <summary>The invalid .NET example in a temporary Git repository, read the way `aak studio` serves it.</summary>
    private sealed class Repository : IDisposable
    {
        private const string Policies = ".agentic/policies/architecture";

        public Repository()
        {
            Root = Directory.CreateTempSubdirectory("aak-studio-governance-").FullName;
            var source = Path.Combine(KitReports.RepositoryRoot, "examples", "dotnet-invalid");
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(Root, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            Run("git", Root, "init", "-q");
            Run("git", Root, "add", "-A");
            Run("git", Root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-qm", "base");
            Head = Run("git", Root, "rev-parse", "HEAD").Trim();
        }

        public string Root { get; }

        public string Head { get; }

        public void Write(string file, string key, JsonObject record) =>
            File.WriteAllText(Path.Combine(Root, Policies, file), new JsonObject { ["version"] = 1, [key] = new JsonArray(record) }.ToJsonString());

        public string RuleDigest(string rule) =>
            JsonNode.Parse(Validate())!["results"]!.AsArray().First(r => r!["rule"]!.GetValue<string>() == rule)!["ruleDigest"]!.GetValue<string>();

        public string Governance() => new JsonObject
        {
            ["report"] = JsonNode.Parse(Validate()),
            ["reviews"] = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, Policies, "reviews.json")))!["reviews"]!.DeepClone(),
            ["waivers"] = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, Policies, "waivers.json")))!["waivers"]!.DeepClone(),
            ["authorities"] = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, Policies, "authorities.json"))),
        }.ToJsonString();

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }

        private string Validate() => Run("python3", KitReports.RepositoryRoot, "tools/aak.py", "validate", "--root", Root, "--format", "json");

        private static string Run(string program, string directory, params string[] arguments)
        {
            var start = new ProcessStartInfo(program) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            if (process.ExitCode is not (0 or 1)) throw new InvalidOperationException($"{program} {string.Join(' ', arguments)}: {error.Result}");
            return output.Result;
        }
    }
}
