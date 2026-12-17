using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P7: reviews and waivers as the engine applies them; drafts to copy, never approvals or writes.</summary>
[Collection(StudioCollection.Name)]
public sealed class GovernanceTests(StudioFixture fixture, ITestOutputHelper output)
{
    private const string Policies = ".agentic/policies/architecture";
    private const string Decision = "architecture/decisions/ADR-001-compact-boundary.md";

    public static TheoryData<string> Browsers => ReportPageTests.Browsers;

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Records_show_the_engine_state_and_drafts_approve_nothing(string browserName)
    {
        var root = CreateRepository();
        try
        {
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root);
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await browser.NewPageAsync();
            await page.GotoAsync(bridge.Url);
            await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "connected", new() { Timeout = 30_000 });
            await page.GetByRole(AriaRole.Button, new() { Name = "Governance", Exact = true }).ClickAsync();

            await Assertions.Expect(page.Locator("#governance-reviews [data-review='STALE-REVIEW']")).ToHaveAttributeAsync("data-state", "Stale", new() { Timeout = 60_000 });
            await Assertions.Expect(page.Locator("#governance-waivers [data-waiver='WAIVER-DEP001-001']")).ToHaveAttributeAsync("data-state", "Applied");
            await Assertions.Expect(page.Locator("#governance-waivers [data-waiver='WAIVER-DEP001-001']")).ToContainTextAsync("DEP001 WAIVED");
            await Assertions.Expect(page.Locator("#governance-pending")).ToHaveAttributeAsync("data-count", "1");
            await Assertions.Expect(page.Locator("#governance-authorities")).ToContainTextAsync("@example-maintainer");

            var fingerprint = await page.Locator("#governance-pending [data-fingerprint]").First.GetAttributeAsync("data-fingerprint");
            await Assertions.Expect(page.Locator("#governance-review-template")).ToBeDisabledAsync();
            await page.Locator($"#governance-pending [data-select='{fingerprint}']").CheckAsync();
            await page.ClickAsync("#governance-review-template");
            await Assertions.Expect(page.Locator("#governance-draft")).ToHaveAttributeAsync("data-kind", "review");
            await Assertions.Expect(page.Locator("#governance-draft-text")).ToContainTextAsync(fingerprint!);
            await Assertions.Expect(page.Locator("#governance-draft")).ToContainTextAsync("This is not an approval");

            await page.Locator("#governance-waivable [data-rule='DEP003'] [data-draft]").ClickAsync();
            await Assertions.Expect(page.Locator("#governance-draft")).ToHaveAttributeAsync("data-kind", "waiver");
            await Assertions.Expect(page.Locator("#governance-draft-text")).ToContainTextAsync("REPLACE-WITH-ACCEPTED-DECISION");

            Assert.Equal("", Git(root, "status", "--porcelain"));
            output.WriteLine($"{browserName}: stale review pending, waiver kept WAIVED, drafts prepared without writing.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_bridge_governance_is_explained_as_unavailable(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Governance", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#governance-unavailable")).ToContainTextAsync("aak studio");
    }

    /// <summary>The invalid example with a stale review and an authorized waiver, committed so drafts can be shown to write nothing.</summary>
    private static string CreateRepository()
    {
        var root = Directory.CreateTempSubdirectory("aak-studio-governance-").FullName;
        var source = Path.Combine(KitReports.RepositoryRoot, "examples", "dotnet-invalid");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        Git(root, "init", "-q");
        Git(root, "add", "-A");
        Git(root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "base");

        var report = JsonNode.Parse(Kit("validate", "--root", root, "--format", "json"))!["results"]!.AsArray();
        JsonNode Find(string rule, string status) => report.First(r => r!["rule"]!.GetValue<string>() == rule && r["status"]!.GetValue<string>() == status)!;
        var feature = Find("FEAT001", "REVIEW_REQUIRED");
        var dependency = Find("DEP001", "FAIL");
        Write(root, "reviews.json", "reviews", new JsonObject
        {
            ["id"] = "STALE-REVIEW", ["rule"] = "FEAT001", ["ruleDigest"] = feature["ruleDigest"]!.GetValue<string>(), ["scope"] = feature["scope"]!.GetValue<string>(),
            ["subjectFingerprint"] = new string('f', 64), ["decision"] = "Older subject.", ["authorityId"] = "example-maintainers",
            ["reviewedBy"] = new JsonArray("@example-maintainer"), ["approvalEvidence"] = "github-pr-review:1",
            ["authorizedBy"] = new JsonArray(Decision), ["reviewedAtRevision"] = Git(root, "rev-parse", "HEAD"), ["reviewWhen"] = new JsonArray("The subject changes"),
        });
        Write(root, "waivers.json", "waivers", new JsonObject
        {
            ["id"] = "WAIVER-DEP001-001", ["rule"] = "DEP001", ["ruleDigest"] = dependency["ruleDigest"]!.GetValue<string>(), ["scope"] = dependency["scope"]!.GetValue<string>(),
            ["decision"] = "Temporary import.", ["reason"] = "Migration.", ["risk"] = "Coupling.",
            ["authorizedBy"] = new JsonArray(Decision), ["reviewWhen"] = new JsonArray("The import is removed."),
        });
        Git(root, "add", "-A");
        Git(root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "records");
        return root;
    }

    private static void Write(string root, string file, string key, JsonObject record) =>
        File.WriteAllText(Path.Combine(root, Policies, file), new JsonObject { ["version"] = 1, [key] = new JsonArray(record) }.ToJsonString());

    private static string Kit(params string[] arguments)
    {
        var start = new ProcessStartInfo("python3") { WorkingDirectory = KitReports.RepositoryRoot, RedirectStandardOutput = true };
        start.ArgumentList.Add("tools/aak.py");
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text;
    }

    private static string Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var text = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException("git " + string.Join(' ', arguments) + ": " + process.StandardError.ReadToEnd());
        return text;
    }
}
