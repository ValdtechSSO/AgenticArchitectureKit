using System.Runtime.InteropServices.JavaScript;
using AakStudio.Browser.Ui;
using Dnet.NetWasm;
using NetWasm.UI;
using NetWasm.UI.Browser;

namespace AakStudio.Browser;

public static partial class Program
{
    public static void Main()
    {
    }

    /// <summary>Called by wwwroot/app.mjs once the module is loaded.</summary>
    [JSExport("start")]
    public static void Start()
    {
        var labels = new Labels(StudioBrowser.GetLanguage());
        var services = new Services().AddDnet(labels.Spanish ? "es-ES" : "en-US").Add(labels).Add(new StudioState());
        BrowserApp.Start(new StudioApp(), services, "#app");
    }
}
