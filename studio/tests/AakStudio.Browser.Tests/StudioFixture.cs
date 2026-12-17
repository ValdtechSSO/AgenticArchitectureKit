using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace AakStudio.Browser.Tests;

/// <summary>One server, one Playwright and the report files every browser test opens.</summary>
public sealed class StudioFixture : IAsyncLifetime
{
    public const int LargeReportSize = 10_000;

    private readonly string reports = Directory.CreateTempSubdirectory("aak-studio-reports-").FullName;

    public StudioServer Server { get; } = new();

    public IPlaywright Playwright { get; private set; } = null!;

    public Dictionary<string, (string Path, int ExitCode, JsonObject Summary)> Baselines { get; } = new();

    public string LargeReport { get; private set; } = "";

    public string MarkupReport { get; private set; } = "";

    public string TruncatedReport { get; private set; } = "";

    public string NotAReport { get; private set; } = "";

    /// <summary>The dotnet-invalid report one step later: its first FAIL fixed and its review accepted.</summary>
    public string LaterReport { get; private set; } = "";

    public string LaterFixedRule { get; private set; } = "";

    public long PublishedBytes { get; private set; }

    public long BrotliBytes { get; private set; }

    public async Task InitializeAsync()
    {
        foreach (var root in new[] { ".", "examples/dotnet-valid", "examples/dotnet-invalid" })
        {
            var (json, exitCode) = KitReports.Validate(root);
            var path = Path.Combine(reports, (root == "." ? "kit" : Path.GetFileName(root)) + ".json");
            await File.WriteAllTextAsync(path, json);
            Baselines[root] = (path, exitCode, JsonNode.Parse(json)!["summary"]!.AsObject());
        }

        var invalid = JsonNode.Parse(await File.ReadAllTextAsync(Baselines["examples/dotnet-invalid"].Path))!.AsObject();
        LargeReport = await WriteAsync("large.json", Enlarge(invalid, LargeReportSize));

        var markup = invalid.DeepClone().AsObject();
        markup["results"]![0]!["message"] = "<img id=\"injected\" src=\"x\" onerror=\"document.body.dataset.injected='yes'\"> rendered as text";
        MarkupReport = await WriteAsync("markup.json", markup.ToJsonString());

        var truncated = invalid.DeepClone().AsObject();
        truncated["results"]!.AsArray().RemoveAt(0);
        TruncatedReport = await WriteAsync("truncated.json", truncated.ToJsonString());

        NotAReport = await WriteAsync("package.json", """{"name":"not-a-report"}""");

        var later = invalid.DeepClone().AsObject();
        var laterResults = later["results"]!.AsArray();
        var fixedFinding = laterResults.First(r => r!["status"]!.GetValue<string>() == "FAIL")!;
        LaterFixedRule = fixedFinding["rule"]!.GetValue<string>();
        laterResults.Remove(fixedFinding);
        var reviewed = laterResults.First(r => r!["status"]!.GetValue<string>() == "REVIEW_REQUIRED")!;
        reviewed["status"] = "REVIEWED";
        reviewed["review"] = "FIXTURE-REVIEW";
        later["summary"]!["FAIL"] = later["summary"]!["FAIL"]!.GetValue<int>() - 1;
        later["summary"]!["REVIEW_REQUIRED"] = later["summary"]!["REVIEW_REQUIRED"]!.GetValue<int>() - 1;
        later["summary"]!["REVIEWED"] = later["summary"]!["REVIEWED"]!.GetValue<int>() + 1;
        later["generatedAt"] = "2099-01-01T00:00:00Z";
        LaterReport = await WriteAsync("later.json", later.ToJsonString());

        foreach (var file in Directory.EnumerateFiles(Server.Root, "*", SearchOption.AllDirectories))
        {
            var bytes = await File.ReadAllBytesAsync(file);
            PublishedBytes += bytes.Length;
            BrotliBytes += BrotliSize(bytes);
        }

        Playwright = await Microsoft.Playwright.Playwright.CreateAsync();
    }

    /// <summary>Raw and Brotli sizes of the published files a page actually requested.</summary>
    public (long Raw, long Brotli) Requested(IEnumerable<string> urls)
    {
        long raw = 0, brotli = 0;
        foreach (var url in urls.Distinct())
        {
            var relative = Uri.UnescapeDataString(new Uri(url).AbsolutePath.TrimStart('/'));
            var path = Path.Combine(Server.Root, relative.Length == 0 ? "index.html" : relative);
            if (!File.Exists(path)) continue;
            var bytes = File.ReadAllBytes(path);
            raw += bytes.Length;
            brotli += BrotliSize(bytes);
        }
        return (raw, brotli);
    }

    private static long BrotliSize(byte[] bytes)
    {
        using var compressed = new MemoryStream();
        using (var stream = new BrotliStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            stream.Write(bytes);
        }
        return compressed.Length;
    }

    public async Task<IPage> OpenAsync(string browserName, IBrowser browser)
    {
        var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url);
        await page.WaitForSelectorAsync("html[data-studio-ready='true']", new() { State = WaitForSelectorState.Attached, Timeout = 30_000 });
        return page;
    }

    public async Task DisposeAsync()
    {
        Playwright?.Dispose();
        Server.Dispose();
        Directory.Delete(reports, recursive: true);
        await Task.CompletedTask;
    }

    private async Task<string> WriteAsync(string name, string json)
    {
        var path = Path.Combine(reports, name);
        await File.WriteAllTextAsync(path, json);
        return path;
    }

    /// <summary>Repeats the real results until there are <paramref name="size"/>, and keeps the summary consistent.</summary>
    private static string Enlarge(JsonObject report, int size)
    {
        var source = report["results"]!.AsArray();
        var results = new JsonArray();
        var summary = new Dictionary<string, int>();
        for (var i = 0; i < size; i++)
        {
            var item = source[i % source.Count]!.DeepClone().AsObject();
            item["scope"] = $"{item["scope"]!.GetValue<string>()}#{i}";
            var status = item["status"]!.GetValue<string>();
            summary[status] = summary.GetValueOrDefault(status) + 1;
            results.Add(item);
        }

        var large = report.DeepClone().AsObject();
        foreach (var status in new[] { "PASS", "FAIL", "WAIVED", "REVIEWED", "NOT_APPLICABLE", "REVIEW_REQUIRED" })
        {
            large["summary"]![status] = summary.GetValueOrDefault(status);
        }
        large["results"] = results;
        return large.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }
}

[CollectionDefinition(Name)]
public sealed class StudioCollection : ICollectionFixture<StudioFixture>
{
    public const string Name = "AAK Studio";
}
