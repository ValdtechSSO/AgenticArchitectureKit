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
    public static void Start() => BrowserApp.Start(new ReportPage(), new Services().AddDnet("en-US"), "#app");
}
