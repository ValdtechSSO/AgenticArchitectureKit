using AakStudio.Reports.Features.ReportBrowsing;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>How one finding is shown in a dialog: every field as AAK wrote it, with only the field names translated.</summary>
internal static class FindingView
{
    public static Node Details(Labels labels, ReportFinding finding, string? id = null) => Div(Class("studio-detail"), id is null ? Spread() : Id(id),
        El("dl",
            Meta(labels.T("Regla", "Rule"), finding.Rule),
            Meta(labels.T("Estado", "Status"), finding.Status),
            Meta(labels.T("Ámbito", "Scope"), finding.Scope),
            Meta(labels.T("Mensaje", "Message"), finding.Message),
            Meta(labels.T("Referencia", "Reference"), finding.Reference),
            finding.Waiver is null ? Spread() : Meta(labels.T("Excepción", "Waiver"), finding.Waiver),
            finding.Review is null ? Spread() : Meta(labels.T("Revisión", "Review"), finding.Review),
            finding.Fingerprint is null ? Spread() : Meta(labels.T("Huella de revisión", "Review fingerprint"), finding.Fingerprint)),
        H3(labels.T("Evidencia", "Evidence")),
        Pre(Class("studio-evidence"), Text(finding.Evidence)));

    public static Node Meta(string term, string value) => Div(El("dt", term), El("dd", Text(value)));
}
