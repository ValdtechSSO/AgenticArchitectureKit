using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P3: the architecture map matches the engine's snapshot, links findings only from the same inputs, and goes stale.</summary>
[Collection(StudioCollection.Name)]
public sealed class ArchitectureTests(StudioFixture fixture, ITestOutputHelper output)
{
    public static TheoryData<string> Browsers => ReportPageTests.Browsers;

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task The_invalid_dependency_is_linked_to_its_findings_and_impact_is_shown(string browserName)
    {
        await using var bridge = await StudioBridgeProcess.StartAsync("examples/dotnet-invalid", fixture.Server.Root);
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await OpenAsync(browser, bridge.Url);
        await ValidateAsync(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "Architecture", Exact = true }).ClickAsync();
        var architecture = page.Locator("#architecture");
        await Assertions.Expect(architecture).ToHaveAttributeAsync("data-stale", "false", new() { Timeout = 30_000 });
        await Assertions.Expect(architecture).ToHaveAttributeAsync("data-linked", "1");

        var expected = JsonNode.Parse(Kit("context", "--root", "examples/dotnet-invalid", "architecture"))!;
        var edges = expected["observed"]!["edges"]!.AsArray();
        await Assertions.Expect(page.Locator("#architecture-meta")).ToContainTextAsync(edges.Count.ToString());
        var row = page.Locator("#architecture-links tr[data-from='module:orders'][data-to='host:cli']");
        await Assertions.Expect(row).ToContainTextAsync("DEP001 FAIL");
        await Assertions.Expect(row).ToContainTextAsync("DEP003 FAIL");
        await Assertions.Expect(row).ToContainTextAsync("syntactic");
        await Assertions.Expect(page.Locator("#architecture-map [data-owner]")).ToHaveCountAsync(expected["declared"]!["modules"]!.AsArray().Count + expected["declared"]!["hosts"]!.AsArray().Count);

        var owner = page.Locator("#architecture-map [data-owner='module:orders']");
        await owner.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#architecture-expanded")).ToHaveAttributeAsync("data-owner", "module:orders");
        await page.Locator("#architecture-projects [data-impact-path='src/Example.csproj']").ClickAsync();
        var impact = JsonNode.Parse(Kit("context", "--root", "examples/dotnet-invalid", "impact", "--", "src/Example.csproj"))!;
        await Assertions.Expect(page.Locator("#architecture-impact")).ToHaveAttributeAsync("data-consumers", impact["directConsumers"]!.AsArray().Count.ToString());
        await Assertions.Expect(page.Locator("#architecture-impact")).ToContainTextAsync("src/Example.csproj");
        output.WriteLine($"{browserName}: {edges.Count} observed edges, impact consumers {impact["directConsumers"]!.AsArray().Count}.");
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task A_changed_policy_makes_the_view_stale_until_it_is_refreshed(string browserName)
    {
        var root = CopyRepository("dotnet-invalid");
        try
        {
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root);
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await OpenAsync(browser, bridge.Url);
            await page.GetByRole(AriaRole.Button, new() { Name = "Architecture", Exact = true }).ClickAsync();
            var architecture = page.Locator("#architecture");
            await Assertions.Expect(architecture).ToHaveAttributeAsync("data-stale", "false", new() { Timeout = 30_000 });

            var policyPath = Path.Combine(root, ".agentic/policies/architecture/project-policy.json");
            var policy = JsonNode.Parse(await File.ReadAllTextAsync(policyPath))!;
            policy["forbiddenDirectoryNames"]!.AsArray().Add("Scratch");
            await File.WriteAllTextAsync(policyPath, policy.ToJsonString());

            await Assertions.Expect(architecture).ToHaveAttributeAsync("data-stale", "true", new() { Timeout = 15_000 });
            await Assertions.Expect(page.Locator("#architecture-correlation")).ToContainTextAsync("stale");
            await page.Locator("#architecture-map [data-owner='module:orders']").ClickAsync();
            await Assertions.Expect(page.Locator("#architecture-expanded [data-impact-path]").First).ToBeDisabledAsync();

            await page.ClickAsync("#architecture-refresh");
            await Assertions.Expect(architecture).ToHaveAttributeAsync("data-stale", "false", new() { Timeout = 30_000 });
        }
        finally
        {
            DeleteRepository(root);
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task A_report_from_other_inputs_is_not_linked_and_unattributed_edges_stay_visible(string browserName)
    {
        var root = CopyRepository("dotnet-valid");
        try
        {
            var stray = Path.Combine(root, "tools", "Stray.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
            await File.WriteAllTextAsync(stray, "namespace Somewhere.Else;\nusing Example.Orders;\nusing Vendor.Library;\npublic class Stray {}\n");
            var policyPath = Path.Combine(root, ".agentic/policies/architecture/project-policy.json");
            var policy = JsonNode.Parse(await File.ReadAllTextAsync(policyPath))!;
            policy["projectSearchRoots"]!.AsArray().Add("tools");
            await File.WriteAllTextAsync(policyPath, policy.ToJsonString());
            Git(root, "add", "-A");
            Git(root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "stray");

            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root);
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await OpenAsync(browser, bridge.Url);
            await page.SetInputFilesAsync("#report-file", fixture.Baselines["examples/dotnet-invalid"].Path);

            await page.GetByRole(AriaRole.Button, new() { Name = "Architecture", Exact = true }).ClickAsync();
            var architecture = page.Locator("#architecture");
            await Assertions.Expect(architecture).ToHaveAttributeAsync("data-linked", "none", new() { Timeout = 30_000 });
            await Assertions.Expect(page.Locator("#architecture-correlation")).ToContainTextAsync("other inputs");
            await Assertions.Expect(page.Locator("#architecture-unattributed")).Not.ToHaveAttributeAsync("data-count", "0");
            await Assertions.Expect(page.Locator("#architecture-unattributed")).ToContainTextAsync("tools/Stray.cs");
            await Assertions.Expect(page.Locator("#architecture-unattributed")).ToContainTextAsync("Vendor.Library");

            const string orders = "src/Modules/Orders/Orders.csproj";
            await page.Locator("#architecture-map [data-owner='module:orders']").ClickAsync();
            await page.Locator($"#architecture-projects [data-impact-path='{orders}']").ClickAsync();
            var impact = JsonNode.Parse(Kit("context", "--root", root, "impact", "--", orders))!;
            var consumers = impact["directConsumers"]!.AsArray();
            Assert.NotEmpty(consumers);
            await Assertions.Expect(page.Locator("#architecture-impact")).ToHaveAttributeAsync("data-consumers", consumers.Count.ToString());
            await Assertions.Expect(page.Locator("#architecture-impact")).ToContainTextAsync(consumers[0]!["from"]!.GetValue<string>());
        }
        finally
        {
            DeleteRepository(root);
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_bridge_the_architecture_is_explained_as_unavailable(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Architecture", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#architecture-unavailable")).ToContainTextAsync("aak studio");
    }

    private static async Task<IPage> OpenAsync(IBrowser browser, string url)
    {
        var page = await browser.NewPageAsync();
        await page.GotoAsync(url);
        await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "connected", new() { Timeout = 30_000 });
        return page;
    }

    private static async Task ValidateAsync(IPage page)
    {
        await page.ClickAsync("#bridge-validate");
        await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-run-state", "succeeded", new() { Timeout = 60_000 });
    }

    private static string CopyRepository(string example)
    {
        var root = Directory.CreateTempSubdirectory("aak-studio-repo-").FullName;
        var source = Path.Combine(KitReports.RepositoryRoot, "examples", example);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        Git(root, "init", "-q");
        Git(root, "add", "-A");
        Git(root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "base");
        return root;
    }

    private static void DeleteRepository(string root)
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
    }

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

    private static void Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException("git " + string.Join(' ', arguments) + ": " + process.StandardError.ReadToEnd());
    }
}
