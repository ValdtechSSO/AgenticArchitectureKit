using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace AakStudio.Browser.Tests;

/// <summary>P0: the published page opens a real report, filters and sorts it, and opens a finding, in three engines.</summary>
[Collection(StudioCollection.Name)]
public sealed class ReportPageTests(StudioFixture fixture, ITestOutputHelper output)
{
    /// <summary>All three engines, or the comma-separated subset in AAK_STUDIO_BROWSERS.</summary>
    public static TheoryData<string> Browsers => new(
        (Environment.GetEnvironmentVariable("AAK_STUDIO_BROWSERS") ?? "chromium,firefox,webkit")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Baseline_reports_show_the_cli_counts(string browserName)
    {
        await using var browser = await LaunchAsync(browserName);
        var page = await fixture.OpenAsync(browserName, browser);

        foreach (var (root, baseline) in fixture.Baselines)
        {
            await page.SetInputFilesAsync("#report-file", baseline.Path);
            await Assertions.Expect(page.Locator("#report-file-name")).ToHaveTextAsync(Path.GetFileName(baseline.Path));
            foreach (var (status, count) in baseline.Summary)
            {
                var id = "#count-" + status.ToLowerInvariant().Replace('_', '-');
                await Assertions.Expect(page.Locator(id + " .studio-count-value")).ToHaveTextAsync(count!.ToString(), new() { Timeout = 10_000 });
            }
            var unresolved = baseline.Summary["FAIL"]!.GetValue<int>() + baseline.Summary["REVIEW_REQUIRED"]!.GetValue<int>();
            await Assertions.Expect(page.Locator("#count-unresolved .studio-count-value")).ToHaveTextAsync(unresolved.ToString());
            Assert.Equal(unresolved > 0 ? 1 : 0, baseline.ExitCode);
            output.WriteLine($"{browserName} {root}: counts match the CLI (strict exit {baseline.ExitCode}).");
        }
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Unusable_files_are_rejected_and_imported_text_stays_text(string browserName)
    {
        await using var browser = await LaunchAsync(browserName);
        var page = await fixture.OpenAsync(browserName, browser);

        await page.SetInputFilesAsync("#report-file", fixture.NotAReport);
        await Assertions.Expect(page.Locator("#report-error")).ToContainTextAsync("not an AAK validation report");

        await page.SetInputFilesAsync("#report-file", fixture.TruncatedReport);
        await Assertions.Expect(page.Locator("#report-error")).ToContainTextAsync("modified or truncated");
        await Assertions.Expect(page.Locator("#report")).ToHaveCountAsync(0);

        await page.SetInputFilesAsync("#report-file", fixture.MarkupReport);
        await Assertions.Expect(page.Locator("#report-error")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#findings-grid")).ToContainTextAsync("<img id=\"injected\"");
        await Assertions.Expect(page.Locator("#injected")).ToHaveCountAsync(0);
        Assert.Null(await page.EvaluateAsync<string?>("document.body.dataset.injected ?? null"));
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Counts_filter_the_grid_and_columns_sort(string browserName)
    {
        await using var browser = await LaunchAsync(browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.SetInputFilesAsync("#report-file", fixture.Baselines["examples/dotnet-invalid"].Path);

        await page.ClickAsync("#count-fail");
        await Assertions.Expect(page.Locator("#findings-grid")).ToHaveAttributeAsync("data-row-count", "2");
        await Assertions.Expect(page.Locator("#count-fail")).ToHaveAttributeAsync("aria-pressed", "true");

        await page.ClickAsync("#count-unresolved");
        await Assertions.Expect(page.Locator("#findings-grid")).ToHaveAttributeAsync("data-row-count", "3");

        await page.ClickAsync("#count-all");
        await page.FillAsync("#finding-search", "dep00");
        var matching = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Baselines["examples/dotnet-invalid"].Path))!["results"]!.AsArray()
            .Count(r => new[] { "rule", "scope", "message" }.Any(f => r![f]!.GetValue<string>().Contains("dep00", StringComparison.OrdinalIgnoreCase)));
        Assert.True(matching > 0);
        await Assertions.Expect(page.Locator("#findings-grid")).ToHaveAttributeAsync("data-row-count", matching.ToString());

        await page.FillAsync("#finding-search", "");
        var sort = page.Locator("#findings-grid button[aria-label='Sort by Rule']");
        var header = page.Locator("#findings-grid [role=columnheader][title='Rule']");
        var before = await FirstRuleAsync(page);
        await sort.ClickAsync();
        await Assertions.Expect(header).ToHaveAttributeAsync("aria-sort", "ascending");
        var ascending = await FirstRuleAsync(page);
        await sort.ClickAsync();
        await Assertions.Expect(header).ToHaveAttributeAsync("aria-sort", "descending");
        var descending = await FirstRuleAsync(page);
        output.WriteLine($"{browserName}: first rule {before} → ascending {ascending} → descending {descending}");
        Assert.True(string.CompareOrdinal(ascending, descending) < 0, $"Sorting by Rule did not reverse the order ({ascending}, {descending}).");
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Keyboard_reaches_the_filters_and_the_dialog_closes_with_escape(string browserName)
    {
        await using var browser = await LaunchAsync(browserName);
        var page = await fixture.OpenAsync(browserName, browser);
        await page.SetInputFilesAsync("#report-file", fixture.Baselines["examples/dotnet-invalid"].Path);

        await page.FocusAsync("#report-file");
        var reached = false;
        for (var i = 0; i < 12 && !reached; i++)
        {
            // Safari and WebKit move between buttons with Option+Tab unless "Press Tab to highlight each item" is on.
            await page.Keyboard.PressAsync(browserName == "webkit" ? "Alt+Tab" : "Tab");
            reached = await page.EvaluateAsync<bool>("document.activeElement?.id === 'count-fail'");
        }
        Assert.True(reached, "Tab did not reach the FAIL count from the file input.");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#findings-grid")).ToHaveAttributeAsync("data-row-count", "2");

        // The grid keeps one cell in the tab order; Enter on it opens the finding.
        var inGrid = false;
        for (var i = 0; i < 20 && !inGrid; i++)
        {
            await page.Keyboard.PressAsync(browserName == "webkit" ? "Alt+Tab" : "Tab");
            inGrid = await page.EvaluateAsync<bool>("document.activeElement?.getAttribute('role') === 'gridcell'");
        }
        Assert.True(inGrid, "Tab did not reach a grid cell.");
        await page.Keyboard.PressAsync("Enter");
        var dialog = page.Locator("#finding-detail");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        var focusInside = await page.EvaluateAsync<bool>("!!document.activeElement?.closest('.dnet-dialog, [role=dialog]')");
        var role = await page.EvaluateAsync<string?>("document.querySelector('#finding-detail')?.closest('[role]')?.getAttribute('role') ?? null");
        output.WriteLine($"{browserName}: dialog role={role ?? "none"}, focus moved inside={focusInside}");

        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
    }

    [Theory]
    [MemberData(nameof(Browsers))]
    public async Task Measure_cold_load_and_a_large_report(string browserName)
    {
        await using var browser = await LaunchAsync(browserName);
        var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();

        await page.GotoAsync(fixture.Server.Url);
        await page.WaitForSelectorAsync("html[data-studio-ready='true']", new() { State = WaitForSelectorState.Attached, Timeout = 30_000 });
        var coldLoadMs = await page.EvaluateAsync<double>("performance.now()");
        var urls = await page.EvaluateAsync<string[]>("[location.href, ...performance.getEntriesByType('resource').map(e => e.name)]");
        var requested = fixture.Requested(urls);

        var clock = Stopwatch.StartNew();
        await page.SetInputFilesAsync("#report-file", fixture.LargeReport);
        await Assertions.Expect(page.Locator("#findings-grid")).ToHaveAttributeAsync("data-row-count", StudioFixture.LargeReportSize.ToString(), new() { Timeout = 60_000 });
        var openMs = clock.Elapsed.TotalMilliseconds;
        var parseMs = double.Parse(await page.Locator("#report").GetAttributeAsync("data-parse-ms") ?? "0", System.Globalization.CultureInfo.InvariantCulture);

        clock.Restart();
        await page.FillAsync("#finding-search", "DEP001");
        await Assertions.Expect(page.Locator("#findings-grid")).Not.ToHaveAttributeAsync("data-row-count", StudioFixture.LargeReportSize.ToString(), new() { Timeout = 30_000 });
        var filterRoundTripMs = clock.Elapsed.TotalMilliseconds;
        var filterMs = double.Parse(await page.Locator("#report").GetAttributeAsync("data-filter-ms") ?? "0", System.Globalization.CultureInfo.InvariantCulture);

        var measurement = new
        {
            browser = browserName,
            version = browser.Version,
            coldLoadMs = Math.Round(coldLoadMs, 1),
            requestedFiles = urls.Distinct().Count(),
            requestedBytes = requested.Raw,
            requestedBrotliBytes = requested.Brotli,
            publishedBytes = fixture.PublishedBytes,
            publishedBrotliBytes = fixture.BrotliBytes,
            largeReportResults = StudioFixture.LargeReportSize,
            largeReportBytes = new FileInfo(fixture.LargeReport).Length,
            openLargeReportMs = Math.Round(openMs, 1),
            parseMs,
            filterMs,
            filterRoundTripMs = Math.Round(filterRoundTripMs, 1),
        };
        var json = JsonSerializer.Serialize(measurement, new JsonSerializerOptions { WriteIndented = true });
        output.WriteLine(json);
        var directory = Path.Combine(KitReports.RepositoryRoot, "studio", "artifacts", "measurements");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, browserName + ".json"), json);

        // Accepted budget (docs/p0-baseline.md). Payload is deterministic; timings are recorded and compared by people,
        // because shared CI runners are too noisy for a hard limit.
        Assert.True(requested.Brotli <= 1_000_000, $"The page requests {requested.Brotli} bytes with Brotli; the budget is 1 MB.");
    }

    private static async Task<string> FirstRuleAsync(IPage page) =>
        (await page.Locator("#findings-grid [role=gridcell][aria-rowindex='1'][aria-colindex='2']").TextContentAsync() ?? "").Trim();

    private Task<IBrowser> LaunchAsync(string browserName) => LaunchAsync(fixture, browserName);

    internal static async Task<IBrowser> LaunchAsync(StudioFixture fixture, string browserName) => browserName switch
    {
        "chromium" => await fixture.Playwright.Chromium.LaunchAsync(),
        "firefox" => await fixture.Playwright.Firefox.LaunchAsync(),
        "webkit" => await fixture.Playwright.Webkit.LaunchAsync(),
        _ => throw new ArgumentOutOfRangeException(nameof(browserName)),
    };
}
