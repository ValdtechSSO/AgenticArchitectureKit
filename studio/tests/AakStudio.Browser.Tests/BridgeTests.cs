using System.Diagnostics;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P2: validating the bound repository through `aak studio` gives the CLI's result, and a stopped bridge is visible.</summary>
[Collection(StudioCollection.Name)]
public sealed class BridgeTests(StudioFixture fixture, ITestOutputHelper output)
{
    public static TheoryData<string> Browsers => ReportPageTests.Browsers;

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Validate_shows_the_cli_result_and_a_stopped_bridge_keeps_the_report(string browserName)
    {
        const string root = "examples/dotnet-invalid";
        await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root);
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await browser.NewPageAsync();
        await page.GotoAsync(bridge.Url);
        await page.WaitForSelectorAsync("html[data-studio-ready='true']", new() { State = WaitForSelectorState.Attached, Timeout = 30_000 });

        await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "connected", new() { Timeout = 15_000 });
        await Assertions.Expect(page.Locator("#bridge-session")).ToContainTextAsync("dotnet-invalid-example");
        var head = Git("rev-parse", "HEAD");
        await Assertions.Expect(page.Locator("#bridge-session")).ToContainTextAsync(head[..12]);

        await page.ClickAsync("#bridge-validate");
        await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-run-state", "succeeded", new() { Timeout = 60_000 });
        var baseline = fixture.Baselines[root];
        foreach (var (status, count) in baseline.Summary)
        {
            var id = "#count-" + status.ToLowerInvariant().Replace('_', '-');
            await Assertions.Expect(page.Locator(id + " .studio-count-value")).ToHaveTextAsync(count!.ToString());
        }
        await Assertions.Expect(page.Locator("#report-file-name")).ToContainTextAsync($"exit {baseline.ExitCode}");
        await Assertions.Expect(page.Locator("#report-meta")).ToContainTextAsync(head[..12]);

        await bridge.StopAsync();
        await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "disconnected", new() { Timeout = 15_000 });
        await Assertions.Expect(page.Locator("#bridge-connection")).ToContainTextAsync("Disconnected");
        await Assertions.Expect(page.Locator("#report")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#count-fail .studio-count-value")).ToHaveTextAsync(baseline.Summary["FAIL"]!.ToString());
        await Assertions.Expect(page.Locator("#bridge-validate")).ToBeDisabledAsync();
        output.WriteLine($"{browserName}: validated {root} through aak studio, then saw the bridge disconnect.");
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task A_configuration_error_is_shown_separately(string browserName)
    {
        var root = Directory.CreateTempSubdirectory("aak-studio-unconfigured-").FullName;
        try
        {
            await using var bridge = await StudioBridgeProcess.StartAsync(root, fixture.Server.Root);
            await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
            var page = await browser.NewPageAsync();
            await page.GotoAsync(bridge.Url);
            await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-connection", "connected", new() { Timeout = 30_000 });

            await page.ClickAsync("#bridge-validate");
            await Assertions.Expect(page.Locator("#bridge")).ToHaveAttributeAsync("data-run-state", "configuration-error", new() { Timeout = 60_000 });
            await Assertions.Expect(page.Locator("#bridge-configuration-error")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#bridge-state")).ToContainTextAsync("exit 2");
            await Assertions.Expect(page.Locator("#report")).ToHaveCountAsync(0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Without_the_session_address_the_page_is_a_file_viewer(string browserName)
    {
        await using var bridge = await StudioBridgeProcess.StartAsync("examples/dotnet-invalid", fixture.Server.Root);
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await browser.NewPageAsync();
        await page.GotoAsync(bridge.Url[..bridge.Url.IndexOf('#')]);
        await page.WaitForSelectorAsync("html[data-studio-ready='true']", new() { State = WaitForSelectorState.Attached, Timeout = 30_000 });

        await Assertions.Expect(page.Locator("#bridge")).ToHaveCountAsync(0);
        var status = await page.EvaluateAsync<int>("fetch('api/v1/session', { headers: { Authorization: 'Bearer guess' } }).then(r => r.status)");
        Assert.Equal(401, status);
        await page.SetInputFilesAsync("#report-file", fixture.Baselines["examples/dotnet-invalid"].Path);
        await Assertions.Expect(page.Locator("#report")).ToBeVisibleAsync();
    }

    private static string Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = KitReports.RepositoryRoot, RedirectStandardOutput = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var text = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return text;
    }
}
