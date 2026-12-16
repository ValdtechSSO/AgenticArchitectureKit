using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P1: Spanish and English labels, comparing two reports, and reports never leaving the page.</summary>
[Collection(StudioCollection.Name)]
public sealed class CompareAndLanguageTests(StudioFixture fixture, ITestOutputHelper output)
{
    public static TheoryData<string> Browsers => ReportPageTests.Browsers;

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Spanish_labels_keep_rule_ids_and_evidence_and_survive_a_reload(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.SetInputFilesAsync("#report-file", fixture.Baselines["examples/dotnet-invalid"].Path);

        await page.ClickAsync("#language-es");
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "es");
        await Assertions.Expect(page.Locator("#count-all .studio-count-label")).ToHaveTextAsync("Todos");
        await Assertions.Expect(page.Locator("#count-fail .studio-count-label")).ToHaveTextAsync("FAIL");
        await Assertions.Expect(page.Locator("#findings-grid [role=columnheader][title='Regla']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#findings-grid")).ToContainTextAsync("DEP001");

        await page.ClickAsync("#count-fail");
        await page.Locator("#findings-grid").GetByText("DEP001").First.ClickAsync();
        await Assertions.Expect(page.Locator("#finding-detail")).ToContainTextAsync("Evidencia");
        await Assertions.Expect(page.Locator("#finding-detail")).ToContainTextAsync("\"targetNamespace\": \"Example.Cli\"");
        await page.Keyboard.PressAsync("Escape");

        await page.SetInputFilesAsync("#report-file", fixture.TruncatedReport);
        await Assertions.Expect(page.Locator("#report-error")).ToContainTextAsync("se modificó o está truncado");

        await page.ReloadAsync();
        await page.WaitForSelectorAsync("html[data-studio-ready='true']", new() { State = WaitForSelectorState.Attached });
        await Assertions.Expect(page.Locator("#language-es")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator("#report")).ToHaveCountAsync(0);
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Comparing_a_later_report_shows_what_changed(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Compare", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#comparison-empty")).ToBeVisibleAsync();

        await page.SetInputFilesAsync("#compare-before", fixture.Baselines["examples/dotnet-invalid"].Path);
        await page.SetInputFilesAsync("#compare-after", fixture.LaterReport);

        var total = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Baselines["examples/dotnet-invalid"].Path))!["results"]!.AsArray().Count;
        await Assertions.Expect(page.Locator("#change-disappeared .studio-count-value")).ToHaveTextAsync("1");
        await Assertions.Expect(page.Locator("#change-status-changed .studio-count-value")).ToHaveTextAsync("1");
        await Assertions.Expect(page.Locator("#change-appeared .studio-count-value")).ToHaveTextAsync("0");
        await Assertions.Expect(page.Locator("#change-uncertain .studio-count-value")).ToHaveTextAsync("0");
        await Assertions.Expect(page.Locator("#change-unchanged .studio-count-value")).ToHaveTextAsync((total - 2).ToString());
        await Assertions.Expect(page.Locator("#comparison-different-projects")).ToHaveCountAsync(0);

        await page.ClickAsync("#change-status-changed");
        await Assertions.Expect(page.Locator("#comparison-grid")).ToHaveAttributeAsync("data-row-count", "1");
        await Assertions.Expect(page.Locator("#comparison-grid")).ToContainTextAsync("Exact fingerprint");
        await page.Locator("#comparison-grid [role=gridcell][aria-rowindex='1']").First.ClickAsync();
        await Assertions.Expect(page.Locator("#comparison-detail")).ToContainTextAsync("REVIEW_REQUIRED");
        await Assertions.Expect(page.Locator("#comparison-detail")).ToContainTextAsync("REVIEWED");
        await Assertions.Expect(page.Locator("#comparison-detail")).ToContainTextAsync("FIXTURE-REVIEW");
        await page.Keyboard.PressAsync("Escape");

        await page.ClickAsync("#change-disappeared");
        await Assertions.Expect(page.Locator("#comparison-grid")).ToContainTextAsync(fixture.LaterFixedRule);

        await page.GetByRole(AriaRole.Button, new() { Name = "Report", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#view-compare")).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Compare", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#comparison-grid")).ToBeVisibleAsync();
        output.WriteLine($"{browserName}: {total} findings compared; the view kept its state across tabs.");
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Different_projects_are_compared_with_a_warning(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Compare", Exact = true }).ClickAsync();

        await page.SetInputFilesAsync("#compare-before", fixture.Baselines["examples/dotnet-valid"].Path);
        await page.SetInputFilesAsync("#compare-after", fixture.NotAReport);
        await Assertions.Expect(page.Locator("#compare-error")).ToContainTextAsync("Later report");

        await page.SetInputFilesAsync("#compare-after", fixture.Baselines["examples/dotnet-invalid"].Path);
        await Assertions.Expect(page.Locator("#compare-error")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#comparison-different-projects")).ToContainTextAsync("dotnet-valid-example");
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Reports_never_leave_the_page(string browserName)
    {
        await using var browser = await ReportPageTests.LaunchAsync(fixture, browserName);
        var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        var requests = new List<IRequest>();
        page.Request += (_, request) => requests.Add(request);
        await page.GotoAsync(fixture.Server.Url);
        await page.WaitForSelectorAsync("html[data-studio-ready='true']", new() { State = WaitForSelectorState.Attached });

        await page.SetInputFilesAsync("#report-file", fixture.Baselines["examples/dotnet-invalid"].Path);
        await page.ClickAsync("#count-fail");
        await page.GetByRole(AriaRole.Button, new() { Name = "Compare", Exact = true }).ClickAsync();
        await page.SetInputFilesAsync("#compare-before", fixture.Baselines["examples/dotnet-invalid"].Path);
        await page.SetInputFilesAsync("#compare-after", fixture.LaterReport);
        await Assertions.Expect(page.Locator("#comparison-grid")).ToBeVisibleAsync();

        // data: and same-origin blob: URLs are objects the page holds in memory; nothing else may be requested.
        var origin = fixture.Server.Url.TrimEnd('/');
        var outside = requests.Where(r => !r.Url.StartsWith(fixture.Server.Url, StringComparison.Ordinal)
            && !r.Url.StartsWith("data:", StringComparison.Ordinal)
            && !r.Url.StartsWith("blob:" + origin + "/", StringComparison.Ordinal)).ToList();
        var notGet = requests.Where(r => r.Method != "GET").ToList();
        var withBody = requests.Where(r => r.PostDataBuffer is { Length: > 0 }).ToList();
        output.WriteLine($"{browserName}: {requests.Count} requests");
        Assert.Empty(outside.Select(r => r.Url));
        Assert.Empty(notGet.Select(r => r.Method + " " + r.Url));
        Assert.Empty(withBody.Select(r => r.Url));
        Assert.DoesNotContain(requests, r => r.Url.Contains(".json", StringComparison.OrdinalIgnoreCase) && !r.Url.EndsWith("deployment.json", StringComparison.Ordinal) && !r.Url.EndsWith("interop.json", StringComparison.Ordinal) && !r.Url.EndsWith("runtime-layout.json", StringComparison.Ordinal));
    }
}
