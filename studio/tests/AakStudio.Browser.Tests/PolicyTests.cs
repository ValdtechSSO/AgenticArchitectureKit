using System.Diagnostics;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P6: editing a module's feature areas through the opt-in write protocol of `aak studio --allow-edits`.</summary>
[Collection(StudioCollection.Name)]
public sealed class PolicyTests(StudioFixture fixture, ITestOutputHelper output)
{
    private const string PolicyPath = ".agentic/policies/architecture/project-policy.json";

    public static TheoryData<string> Browsers => ReportPageTests.Browsers;

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task A_previewed_change_is_written_after_confirmation_and_never_committed(string browserName)
    {
        var root = CreateRepository();
        try
        {
            var head = Git(root, "rev-parse", "HEAD");
            var original = await File.ReadAllTextAsync(Path.Combine(root, PolicyPath));
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root, "--allow-edits");
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await OpenPolicyAsync(browser, bridge.Url);

            await page.Locator("#policy-modules [data-module='orders']").ClickAsync();
            await page.FillAsync("#policy-new-area", "Ghost");
            await page.ClickAsync("#policy-add");
            await page.ClickAsync("#policy-preview");
            await Assertions.Expect(page.Locator("#policy-candidate")).ToHaveAttributeAsync("data-valid", "false", new() { Timeout = 60_000 });
            await Assertions.Expect(page.Locator("#policy-candidate")).ToContainTextAsync("FEAT001");
            await Assertions.Expect(page.Locator("#policy-apply")).ToHaveCountAsync(0);

            await page.Locator("#policy-areas [data-area='Ghost'] button").ClickAsync();
            await page.FillAsync("#policy-new-area", "Billing");
            await page.ClickAsync("#policy-add");
            await page.ClickAsync("#policy-preview");
            await Assertions.Expect(page.Locator("#policy-candidate")).ToHaveAttributeAsync("data-valid", "true", new() { Timeout = 60_000 });
            await Assertions.Expect(page.Locator("#policy-diff")).ToContainTextAsync("\"featureAreas\": [\"OrderLifecycle\", \"Billing\"]");
            await Assertions.Expect(page.Locator("#policy-decisions")).ToContainTextAsync("CHG001");
            Assert.Equal(original, await File.ReadAllTextAsync(Path.Combine(root, PolicyPath)));

            await Assertions.Expect(page.Locator("#policy-apply")).ToBeDisabledAsync();
            await page.CheckAsync("#policy-confirm");
            await page.ClickAsync("#policy-apply");
            await Assertions.Expect(page.Locator("#policy-result")).ToHaveAttributeAsync("data-outcome", "written", new() { Timeout = 60_000 });
            Assert.Equal(original.Replace("\"featureAreas\": [\"OrderLifecycle\"]", "\"featureAreas\": [\"OrderLifecycle\", \"Billing\"]"),
                await File.ReadAllTextAsync(Path.Combine(root, PolicyPath)));
            Assert.Equal(head, Git(root, "rev-parse", "HEAD"));
            output.WriteLine($"{browserName}: invalid change rejected, valid change written without a commit.");
        }
        finally
        {
            Delete(root);
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task A_concurrent_edit_is_refused(string browserName)
    {
        var root = CreateRepository();
        try
        {
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root, "--allow-edits");
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await OpenPolicyAsync(browser, bridge.Url);
            await page.Locator("#policy-modules [data-module='orders']").ClickAsync();
            await page.FillAsync("#policy-new-area", "Billing");
            await page.ClickAsync("#policy-add");
            await page.ClickAsync("#policy-preview");
            await Assertions.Expect(page.Locator("#policy-candidate")).ToHaveAttributeAsync("data-valid", "true", new() { Timeout = 60_000 });

            var path = Path.Combine(root, PolicyPath);
            var concurrent = (await File.ReadAllTextAsync(path)).Replace("\"version\": 1", "\"version\": 1 ");
            await File.WriteAllTextAsync(path, concurrent);
            await page.CheckAsync("#policy-confirm");
            await page.ClickAsync("#policy-apply");
            await Assertions.Expect(page.Locator("#policy-result")).ToHaveAttributeAsync("data-outcome", "conflict", new() { Timeout = 30_000 });
            Assert.Equal(concurrent, await File.ReadAllTextAsync(path));
        }
        finally
        {
            Delete(root);
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_flag_policy_is_read_only(string browserName)
    {
        await using var bridge = await StudioBridgeProcess.StartAsync("examples/dotnet-valid", fixture.Server.Root);
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await OpenPolicyAsync(browser, bridge.Url);
        await Assertions.Expect(page.Locator("#policy-disabled")).ToContainTextAsync("--allow-edits");
        await page.Locator("#policy-modules [data-module='orders']").ClickAsync();
        await Assertions.Expect(page.Locator("#policy-areas [data-area='OrderLifecycle']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#policy-new-area")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#policy-preview")).ToHaveCountAsync(0);
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_bridge_policy_is_explained_as_unavailable(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Policy", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#policy-unavailable")).ToContainTextAsync("--allow-edits");
    }

    private static async Task<IPage> OpenPolicyAsync(IBrowser browser, string url)
    {
        var page = await browser.NewPageAsync();
        await page.GotoAsync(url);
        await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "connected", new() { Timeout = 30_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Policy", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#policy-modules [data-module='orders']")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        return page;
    }

    private static string CreateRepository()
    {
        var root = Directory.CreateTempSubdirectory("aak-studio-policy-").FullName;
        var source = Path.Combine(KitReports.RepositoryRoot, "examples", "dotnet-valid");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        Git(root, "init", "-q");
        Git(root, "add", "-A");
        Git(root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "base");
        var billing = Path.Combine(root, "src/Modules/Orders/Features/Billing");
        Directory.CreateDirectory(billing);
        File.WriteAllText(Path.Combine(billing, "Invoice.cs"), "namespace Example.Orders.Features.Billing;\npublic class Invoice {}\n");
        return root;
    }

    private static void Delete(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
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
