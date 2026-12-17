using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AakStudio.Browser.Tests;

/// <summary>`aak studio --temporary` from the checked-out kit, serving the published assets for one repository.</summary>
internal sealed partial class StudioBridgeProcess : IAsyncDisposable
{
    private readonly Process process;

    private StudioBridgeProcess(Process process, string url)
    {
        this.process = process;
        Url = url;
    }

    /// <summary>The address `aak studio` printed, with the session secret in its fragment.</summary>
    public string Url { get; }

    public static async Task<StudioBridgeProcess> StartAsync(string root, string assets, params string[] options)
    {
        var start = new ProcessStartInfo("python3")
        {
            WorkingDirectory = KitReports.RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-u", "tools/aak.py", "studio", "--root", root, "--assets", assets, "--temporary" }.Concat(options))
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("aak studio did not start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
        {
            if (OpenLine().Match(line) is { Success: true } match)
            {
                return new StudioBridgeProcess(process, match.Groups["url"].Value);
            }
        }
        var error = await process.StandardError.ReadToEndAsync();
        throw new InvalidOperationException("aak studio printed no address: " + error);
    }

    public async Task StopAsync()
    {
        if (process.HasExited) return;
        process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        process.Dispose();
    }

    [GeneratedRegex(@"^Open (?<url>http://127\.0\.0\.1:\d+/#session=[A-Za-z0-9_-]+)$")]
    private static partial Regex OpenLine();
}
