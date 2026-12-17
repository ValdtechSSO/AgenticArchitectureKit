using System.Runtime.InteropServices.JavaScript;

namespace AakStudio.Browser.Ui;

/// <summary>studio.mjs: reads chosen files, remembers the language, and gives the page a clock for its own measurements.</summary>
internal static partial class StudioBrowser
{
    private const string Module = "studio.browser";

    /// <summary>Reads the file chosen in the input; <paramref name="done"/> receives (name, text, error).</summary>
    [JSImport("readReport", Module)]
    internal static extern void ReadReport(string inputId, Action<string, string, string> done);

    /// <summary>"es" or "en": the language chosen before, else the browser's.</summary>
    [JSImport("getLanguage", Module)]
    internal static extern string GetLanguage();

    [JSImport("setLanguage", Module)]
    internal static extern void SetLanguage(string language);

    /// <summary>Whether the page was opened from the address `aak studio` printed.</summary>
    [JSImport("hasBridge", Module)]
    internal static extern bool HasBridge();

    /// <summary>Calls the bridge; <paramref name="done"/> receives (HTTP status, body, failure), failure "" when it answered.</summary>
    [JSImport("api", Module)]
    internal static extern void Api(string method, string path, string body, Action<int, string, string> done);

    [JSImport("after", Module)]
    internal static extern void After(int milliseconds, Action callback);

    [JSImport("copyText", Module)]
    internal static extern void CopyText(string text);

    [JSImport("now", Module)]
    internal static extern double Now();
}
