using AakStudio.Reports.Features.ReportBrowsing;
using NetWasm.UI.Reactive;

namespace AakStudio.Browser.Ui;

/// <summary>What the views share: the report on screen, and the bridge's latest view of the repository's inputs.</summary>
internal sealed class StudioState
{
    public Signal<ValidationReport?> CurrentReport { get; } = new(null);

    /// <summary>Revision (with "+dirty") and policy digest from the last session heartbeat; empty when not connected.</summary>
    public Signal<(string Revision, string PolicyDigest)> SessionInputs { get; } = new(("", ""));
}
