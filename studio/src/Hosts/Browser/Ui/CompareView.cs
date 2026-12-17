using AakStudio.Reports.Features.ReportBrowsing;
using AakStudio.Reports.Features.ReportComparison;
using Dnet.NetWasm.Components.Button;
using Dnet.NetWasm.Components.Dialog.Infrastructure.Interfaces;
using Dnet.NetWasm.Components.Dialog.Infrastructure.Models;
using Dnet.NetWasm.Components.Grid;
using Dnet.NetWasm.Components.Grid.Infrastructure.Entities;
using Dnet.NetWasm.Components.Grid.Infrastructure.Enums;
using Dnet.NetWasm.Components.Overlay.Infrastructure.Enums;
using Dnet.NetWasm.Infrastructure.Models.SearchModels;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// Two reports of the same project, earlier and later: what appeared, disappeared or changed status, and which pairings are
/// uncertain. The reports module pairs the findings; this view only shows its answer.
/// </summary>
internal sealed class CompareView : Component
{
    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var dialogs = Inject<IDialogService>();
        var before = new Signal<(string Name, ValidationReport Report)?>(null);
        var after = new Signal<(string Name, ValidationReport Report)?>(null);
        var error = new Signal<(string Side, ReportReadError? Problem, string? Failure)?>(null);
        var change = new Signal<FindingChange?>(null);
        var renders = 0;

        Action<string, string, string> LoadInto(Signal<(string Name, ValidationReport Report)?> side, string sideName) => (name, text, readError) =>
        {
            if (readError.Length > 0)
            {
                error.Value = (sideName, null, readError);
                return;
            }
            var result = ReportReader.Read(text);
            if (!result.Succeeded)
            {
                error.Value = (sideName, result.Error, null);
                return;
            }
            error.Value = null;
            change.Value = null;
            side.Value = (name, result.Report!);
        };

        ReportComparison? Current() =>
            before.Value is { } b && after.Value is { } a ? ReportComparer.Compare(b.Report, a.Report) : null;

        var comparison = new Computed<ReportComparison?>(Current);

        void ShowEntry(ComparisonEntry entry) =>
            dialogs.Open(reference => Div(Class("studio-compare-detail"), Id("comparison-detail"),
                    P(Class("studio-compare-verdict"),
                        Strong(labels.Change(entry.Change)), " · ", labels.Match(entry.Match),
                        entry.EvidenceChanged ? Span(" · " + labels.T("la evidencia cambió", "evidence changed")) : Spread()),
                    Div(Class("studio-compare-sides"),
                        Side(labels.T("Antes", "Before"), entry.Before),
                        Side(labels.T("Después", "After"), entry.After)),
                    new DnetButton
                    {
                        Attributes = [Id("comparison-detail-close")],
                        OnClick = () => reference.Detach(CloseReason.Cancel),
                        ChildContent = new Slot(() => Text(labels.T("Cerrar", "Close"))),
                    }),
                new DialogConfig { Title = $"{entry.Rule} · {entry.Scope}", Width = "920px", Height = "auto" });

        Node Side(string title, IReadOnlyList<ReportFinding> findings) => Div(Class("studio-compare-side"),
            H3(title),
            findings.Count == 0
                ? P(Class("studio-muted"), labels.T("No aparece en este informe.", "Not in this report."))
                : Div(findings.Select(finding => (Content)FindingView.Details(labels, finding)).ToArray()));

        Node Picker(string id, Func<string> label, Signal<(string Name, ValidationReport Report)?> side, string sideName) =>
            Div(Class("studio-compare-pick"),
                Label(Class("studio-file"), Attr("for", id), Span(Text(label)),
                    Input(Type("file"), Id(id), Attr("accept", ".json,application/json"),
                        On("change", _ => StudioBrowser.ReadReport(id, LoadInto(side, sideName))))),
                When(() => side.Value is not null,
                    () => El("dl", Class("studio-meta studio-meta-compact"), Id(id + "-meta"),
                        Meta(() => labels.T("Archivo", "File"), () => side.Value?.Name ?? ""),
                        Meta(() => labels.T("Proyecto", "Project"), () => side.Value?.Report.Project ?? ""),
                        Meta(() => labels.T("Revisión", "Revision"), () => ReportView.Short(side.Value?.Report.RepositoryRevision ?? "")),
                        Meta(() => labels.T("Generado", "Generated"), () => side.Value?.Report.GeneratedAt ?? ""),
                        Meta(() => labels.T("Versión de AAK", "AAK version"), () => side.Value?.Report.ToolVersion ?? "")),
                    () => Text("")));

        Node ChangeButton(FindingChange? target, string id, int count, Func<string> label) =>
            Button(Type("button"), Id(id), Class("studio-count"),
                Attr("aria-pressed", () => change.Value == target ? "true" : "false"),
                OnClick(() => change.Value = target),
                Span(Class("studio-count-value"), count.ToString()),
                Span(Class("studio-count-label"), Text(label)));

        Node Counts(ReportComparison current) => Div(
            current.SameProject ? Spread() : P(Class("studio-warning"), Id("comparison-different-projects"), Attr("role", "status"),
                Text(() => labels.T(
                    $"Los informes son de proyectos distintos ({current.Before.Project} y {current.After.Project}). La comparación solo empareja reglas y ámbitos.",
                    $"The reports belong to different projects ({current.Before.Project} and {current.After.Project}). The comparison only pairs rules and scopes."))),
            current.SameToolVersion ? Spread() : P(Class("studio-warning"), Id("comparison-different-versions"), Attr("role", "status"),
                Text(() => labels.T(
                    $"Los informes vienen de versiones distintas de AAK ({current.Before.ToolVersion} y {current.After.ToolVersion}); una regla puede haber cambiado.",
                    $"The reports come from different AAK versions ({current.Before.ToolVersion} and {current.After.ToolVersion}); a rule may have changed."))),
            Div(Class("studio-counts"), Attr("role", "group"), Attr("aria-label", () => labels.T("Filtrar por cambio", "Filter by change")),
                ChangeButton(null, "change-all", current.Entries.Count, () => labels.T("Todos", "All")),
                Spread(Enum.GetValues<FindingChange>().Select(kind => (Content)ChangeButton(
                    kind, "change-" + Kebab(kind.ToString()), current.Count(kind), () => labels.Change(kind))).ToArray())));

        IReadOnlyList<ReportComparison> CurrentComparison() => comparison.Value is { } current ? [current] : [];

        IReadOnlyList<(int Key, IReadOnlyList<ComparisonEntry> Rows)> CurrentRows()
        {
            var current = comparison.Value;
            var selected = change.Value;
            _ = labels.Language.Value;
            if (current is null) return [];
            var rows = selected is null ? current.Entries : current.Entries.Where(entry => entry.Change == selected).ToList();
            return [(++renders, rows)];
        }

        return Div(Class("studio-view"),
            Div(Class("studio-compare-picks"),
                Picker("compare-before", () => labels.T("Informe anterior", "Earlier report"), before, "before"),
                Picker("compare-after", () => labels.T("Informe posterior", "Later report"), after, "after")),
            When(() => error.Value is not null,
                () => Div(Class("studio-error"), Id("compare-error"), Attr("role", "alert"), Text(() =>
                {
                    if (error.Value is not { } current) return "";
                    var side = current.Side == "before" ? labels.T("Informe anterior", "Earlier report") : labels.T("Informe posterior", "Later report");
                    var detail = current.Problem is { } problem ? labels.Describe(problem)
                        : labels.T($"No se pudo leer el archivo: {current.Failure}", $"The file could not be read: {current.Failure}");
                    return $"{side}: {detail}";
                })),
                () => Text("")),
            When(() => comparison.Value is not null,
                () => Div(Class("studio-main"), Id("comparison"),
                    Each(CurrentComparison, current => current, Counts),
                    Each(CurrentRows, item => item.Key, item => new ComparisonGrid(labels, item.Rows, ShowEntry).Render())),
                () => P(Class("studio-muted"), Id("comparison-empty"),
                    Text(() => labels.T("Elige dos informes para compararlos.", "Choose two reports to compare them.")))));
    }

    private static string Kebab(string name) =>
        string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "-" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    private static Node Meta(Func<string> term, Func<string> value) => Div(El("dt", Text(term)), El("dd", Text(value)));
}

/// <summary>The comparison rows in a sortable Dnet grid. Clicking a row, or Enter on a cell, opens both sides.</summary>
internal sealed class ComparisonGrid(Labels labels, IReadOnlyList<ComparisonEntry> entries, Action<ComparisonEntry> open) : Component
{
    protected override Node Build()
    {
        var columns = new List<GridColumn<ComparisonEntry>>
        {
            new() { ColumnId = 1, ColumnOrder = 1, HeaderName = labels.T("Cambio", "Change"), DataField = "Change", Width = 160, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => labels.Change(p.RowData!.Change) },
            new() { ColumnId = 2, ColumnOrder = 2, HeaderName = labels.T("Regla", "Rule"), DataField = "Rule", Width = 110, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Rule },
            new() { ColumnId = 3, ColumnOrder = 3, HeaderName = labels.T("Ámbito", "Scope"), DataField = "Scope", Width = 280, CanGrow = 2, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Scope },
            new() { ColumnId = 4, ColumnOrder = 4, HeaderName = labels.T("Antes", "Before"), DataField = "Before", Width = 160, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => Statuses(p.RowData!.Before) },
            new() { ColumnId = 5, ColumnOrder = 5, HeaderName = labels.T("Después", "After"), DataField = "After", Width = 160, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => Statuses(p.RowData!.After) },
            new() { ColumnId = 6, ColumnOrder = 6, HeaderName = labels.T("Emparejamiento", "Pairing"), DataField = "Match", Width = 170, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => labels.Match(p.RowData!.Match) },
        };

        var options = new GridOptions<ComparisonEntry>
        {
            HeaderHeight = 44,
            RowHeight = 44,
            EnableSorting = true,
            Pagination = true,
            PaginationPageSize = 25,
            RowSelectionType = RowSelectionType.Single,
            RowClassFn = p => ["studio-change-" + p.RowData!.Change.ToString().ToLowerInvariant()],
        };

        return Div(Class("studio-grid"), Id("comparison-grid"), Attr("data-row-count", entries.Count.ToString()),
            new BlgGrid<ComparisonEntry>
            {
                GridData = entries.ToList(),
                GridColumns = columns,
                GridOptions = options,
                OnRowClicked = row => { if (row.RowData is not null) open(row.RowData); },
            });
    }

    private static string Statuses(IReadOnlyList<ReportFinding> findings) =>
        findings.Count == 0 ? "—" : string.Join(", ", findings.Select(finding => finding.Status));
}
