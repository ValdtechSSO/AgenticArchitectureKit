using System.Diagnostics;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P8: the setup stepper previews `aak adopt` in staging and adds new files only, keeping existing work.</summary>
[Collection(StudioCollection.Name)]
public sealed class SetupTests(StudioFixture fixture, ITestOutputHelper output)
{
    public static TheoryData<string> Browsers => ReportPageTests.Browsers;

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Adoption_is_previewed_then_applied_without_touching_existing_files(string browserName)
    {
        var root = CreateRepository();
        try
        {
            var head = Git(root, "rev-parse", "HEAD");
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root, "--allow-edits");
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await OpenSetupAsync(browser, bridge.Url);

            await Assertions.Expect(page.Locator("#setup-mode-adopt")).ToBeCheckedAsync();
            await page.ClickAsync("#setup-next-1");
            await Assertions.Expect(page.Locator("#setup-preview")).ToBeDisabledAsync();
            await page.FillAsync("#setup-codeowner", "@example/architecture");
            await page.ClickAsync("#setup-preview");

            var result = page.Locator("#setup-preview-result");
            await Assertions.Expect(result).ToHaveAttributeAsync("data-valid", "true", new() { Timeout = 60_000 });
            await Assertions.Expect(page.Locator("#setup-files [data-path='.agentic/policies/architecture/project-policy.json']")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#setup-preserved")).ToContainTextAsync(".github/CODEOWNERS");
            await Assertions.Expect(page.Locator("#setup-validation")).ToContainTextAsync("exit");
            Assert.False(Directory.Exists(Path.Combine(root, ".agentic")));

            await Assertions.Expect(page.Locator("#setup-apply")).ToBeDisabledAsync();
            await page.CheckAsync("#setup-confirm");
            await page.ClickAsync("#setup-apply");
            await Assertions.Expect(page.Locator("#setup-result")).ToHaveAttributeAsync("data-outcome", "applied", new() { Timeout = 60_000 });
            Assert.True(File.Exists(Path.Combine(root, ".agentic/policies/architecture/project-policy.json")));
            Assert.Equal("* @our/team\n", await File.ReadAllTextAsync(Path.Combine(root, ".github/CODEOWNERS")));
            Assert.Equal(head, Git(root, "rev-parse", "HEAD"));
            output.WriteLine($"{browserName}: adoption previewed in staging, applied as new files, CODEOWNERS kept.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_flag_setup_is_preview_only(string browserName)
    {
        var root = CreateRepository();
        try
        {
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root);
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await OpenSetupAsync(browser, bridge.Url);
            await page.ClickAsync("#setup-next-1");
            await page.FillAsync("#setup-codeowner", "@example/architecture");
            await page.ClickAsync("#setup-preview");
            await Assertions.Expect(page.Locator("#setup-preview-result")).ToHaveAttributeAsync("data-valid", "true", new() { Timeout = 60_000 });
            await Assertions.Expect(page.Locator("#setup-read-only")).ToContainTextAsync("--allow-edits");
            await Assertions.Expect(page.Locator("#setup-apply")).ToHaveCountAsync(0);
            Assert.False(Directory.Exists(Path.Combine(root, ".agentic")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_bridge_setup_is_explained_as_unavailable(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Setup", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#setup-unavailable")).ToContainTextAsync("aak studio");
    }

    private static async Task<IPage> OpenSetupAsync(IBrowser browser, string url)
    {
        var page = await browser.NewPageAsync();
        await page.GotoAsync(url);
        await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "connected", new() { Timeout = 30_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Setup", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#setup-target")).ToBeVisibleAsync();
        return page;
    }

    /// <summary>An existing .NET repository without AAK, with its own CODEOWNERS that setup must keep.</summary>
    private static string CreateRepository()
    {
        var root = Directory.CreateTempSubdirectory("aak-studio-setup-").FullName;
        var source = Path.Combine(KitReports.RepositoryRoot, "examples", "dotnet-valid", "src");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, "src", Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        Directory.CreateDirectory(Path.Combine(root, ".github"));
        File.WriteAllText(Path.Combine(root, ".github/CODEOWNERS"), "* @our/team\n");
        Git(root, "init", "-q");
        Git(root, "add", "-A");
        Git(root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "existing work");
        return root;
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
