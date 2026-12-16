using System.Net;
using System.Net.Sockets;

namespace AakStudio.Browser.Tests;

/// <summary>Serves the published assets on loopback with the MIME types a browser needs for WebAssembly modules.</summary>
public sealed class StudioServer : IDisposable
{
    private static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".mjs"] = "text/javascript",
        [".js"] = "text/javascript",
        [".css"] = "text/css",
        [".wasm"] = "application/wasm",
        [".json"] = "application/json",
        [".svg"] = "image/svg+xml",
    };

    private readonly HttpListener listener = new();
    private readonly string root;

    public StudioServer()
    {
        root = Path.GetFullPath(Environment.GetEnvironmentVariable("AAK_STUDIO_PUBLISH_DIR")
            ?? Path.Combine(KitReports.RepositoryRoot, "studio", "artifacts", "browser"));
        if (!File.Exists(Path.Combine(root, "index.html")))
        {
            throw new InvalidOperationException($"No published AAK Studio in {root}. Run `dotnet publish src/Hosts/Browser -c Release -o artifacts/browser` in studio/ first.");
        }

        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        Url = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(Url);
        listener.Start();
        _ = Task.Run(ServeAsync);
    }

    public string Url { get; }

    public string Root => root;

    private async Task ServeAsync()
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception) { return; }

            var relative = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath.TrimStart('/'));
            if (relative.Length == 0) relative = "index.html";
            var path = Path.GetFullPath(Path.Combine(root, relative));
            using var response = context.Response;
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(path))
            {
                response.StatusCode = 404;
                continue;
            }

            response.ContentType = MimeTypes.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");
            var bytes = await File.ReadAllBytesAsync(path);
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes);
        }
    }

    public void Dispose() => listener.Close();
}
