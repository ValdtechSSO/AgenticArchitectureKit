using System.Runtime.InteropServices.JavaScript;

namespace AakStudio.Browser.Ui;

/// <summary>studio.mjs: reads the chosen file and gives the page a clock for its own measurements.</summary>
internal static partial class StudioBrowser
{
    private const string Module = "studio.browser";

    /// <summary>Reads the file chosen in the input; <paramref name="done"/> receives (name, text, error).</summary>
    [JSImport("readReport", Module)]
    internal static extern void ReadReport(string inputId, Action<string, string, string> done);

    [JSImport("now", Module)]
    internal static extern double Now();
}
