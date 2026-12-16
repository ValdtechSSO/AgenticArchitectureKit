using AakStudio.Reports.Features.ReportBrowsing;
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
/// One report: its context above the six status counts, findings filtered by status or text, and one finding in a dialog.
/// Reading and filtering belong to the reports module; this view adapts them to the page.
/// </summary>
internal sealed class ReportView : Component
{
    private const string FileInputId = "report-file";

    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var dialogs = Inject<IDialogService>();
        var state = Inject<StudioState>();
        var report = state.CurrentReport;
        var fileName = new Signal<string>("");
        var error = new Signal<ReportReadError?>(null);
        var readFailure = new Signal<string?>(null);
        var filter = new Signal<FindingFilter>(FindingFilter.Everything);
        var parseMs = new Signal<double>(0);
        var filterMs = new Signal<double>(0);
        var renders = 0;

        void Load(string name, string text, string readError)
        {
            if (readError.Length > 0)
            {
                readFailure.Value = readError;
                return;
            }

            var started = StudioBrowser.Now();
            var result = ReportReader.Read(text);
            parseMs.Value = StudioBrowser.Now() - started;
            readFailure.Value = null;
            if (!result.Succeeded)
            {
                error.Value = result.Error;
                return;
            }

            error.Value = null;
            fileName.Value = name;
            filter.Value = FindingFilter.Everything;
            report.Value = result.Report;
        }

        void ShowValidated(ValidationReport validated, string source)
        {
            error.Value = null;
            readFailure.Value = null;
            fileName.Value = source;
            filter.Value = FindingFilter.Everything;
            report.Value = validated;
        }

        void ShowFinding(ReportFinding finding) =>
            dialogs.Open(reference => Div(
                    FindingView.Details(labels, finding, "finding-detail"),
                    new DnetButton
                    {
                        Attributes = [Id("finding-detail-close")],
                        OnClick = () => reference.Detach(CloseReason.Cancel),
                        ChildContent = new Slot(() => Text(labels.T("Cerrar", "Close"))),
                    }),
                new DialogConfig { Title = $"{finding.Rule} · {finding.Status}", Width = "640px", Height = "auto" });

        Node CountButton(Func<string> label, string id, FindingFilter target, int count) =>
            Button(Type("button"), Id(id), Class("studio-count"),
                Attr("aria-pressed", () => filter.Value == target ? "true" : "false"),
                OnClick(() => filter.Value = target),
                Span(Class("studio-count-value"), count.ToString()),
                Span(Class("studio-count-label"), Text(label)));

        Node Summary(ValidationReport current) => Div(
            El("dl", Class("studio-meta"), Id("report-meta"),
                Meta(() => labels.T("Proyecto", "Project"), current.Project),
                Meta(() => labels.T("Revisión", "Revision"), Short(current.RepositoryRevision)),
                Meta(() => labels.T("Generado", "Generated"), current.GeneratedAt),
                Meta(() => labels.T("Versión de AAK", "AAK version"), current.ToolVersion),
                Meta(() => labels.T("Adaptador", "Adapter"), current.Adapter),
                Meta(() => labels.T("Cobertura de observación", "Observation coverage"), current.ObservationCoverage)),
            Div(Class("studio-counts"), Attr("role", "group"), Attr("aria-label", () => labels.T("Filtrar hallazgos por estado", "Filter findings by status")),
                CountButton(() => labels.T("Todos", "All"), "count-all", FindingFilter.Everything, current.Findings.Count),
                CountButton(() => labels.T("Sin resolver", "Unresolved"), "count-unresolved", new FindingFilter(UnresolvedOnly: true), current.UnresolvedCount),
                Spread(FindingStatus.All.Select(status => (Content)CountButton(
                    () => status, "count-" + status.ToLowerInvariant().Replace('_', '-'), new FindingFilter(Status: status), current.Summary[status])).ToArray())));

        IReadOnlyList<ValidationReport> CurrentReport() => report.Value is { } current ? [current] : [];

        IReadOnlyList<(int Key, IReadOnlyList<ReportFinding> Rows)> CurrentRows()
        {
            var current = report.Value;
            var selected = filter.Value;
            _ = labels.Language.Value; // column headers follow the language
            if (current is null) return [];
            var started = StudioBrowser.Now();
            var rows = selected.Apply(current.Findings);
            filterMs.Value = StudioBrowser.Now() - started;
            return [(++renders, rows)];
        }

        return Div(Class("studio-view"),
            StudioBrowser.HasBridge() ? new BridgePanel(ShowValidated).Render() : Spread(),
            Label(Class("studio-file"), Attr("for", FileInputId), Span(Text(() => labels.T("Abrir informe de validación", "Open validation report"))),
                Input(Type("file"), Id(FileInputId), Attr("accept", ".json,application/json"),
                    On("change", _ => StudioBrowser.ReadReport(FileInputId, Load)))),
            When(() => error.Value is not null || readFailure.Value is not null,
                () => Div(Class("studio-error"), Id("report-error"), Attr("role", "alert"), Text(() =>
                    readFailure.Value is { } failure ? labels.T($"No se pudo leer el archivo: {failure}", $"The file could not be read: {failure}")
                    : error.Value is { } problem ? labels.Describe(problem) : "")),
                () => Text("")),
            When(() => report.Value is not null,
                () => Div(Class("studio-main"), Id("report"),
                    Attr("data-parse-ms", () => parseMs.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)),
                    Attr("data-filter-ms", () => filterMs.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)),
                    P(Class("studio-file-name"), Id("report-file-name"), Text(() => fileName.Value)),
                    Each(CurrentReport, current => current, Summary),
                    Label(Class("studio-search"), Attr("for", "finding-search"), Span(Text(() => labels.T("Buscar", "Find"))),
                        Input(Type("search"), Id("finding-search"), Attr("autocomplete", "off"), Attr("spellcheck", "false"),
                            Attr("placeholder", () => labels.T("Regla, ámbito o mensaje", "Rule, scope or message")),
                            Value(() => filter.Value.Text),
                            OnInput(e => filter.Value = filter.Value with { Text = e.Value ?? "" }))),
                    Each(CurrentRows, item => item.Key, item => new FindingsGrid(labels, item.Rows, ShowFinding).Render())),
                () => Text("")));
    }

    internal static string Short(string revision) => revision.Length > 12 ? revision[..12] : revision;

    private static Node Meta(Func<string> term, string value) => Div(El("dt", Text(term)), El("dd", Text(value)));
}

/// <summary>The findings in a sortable Dnet grid. Clicking a row, or Enter on a cell, opens its details.</summary>
internal sealed class FindingsGrid(Labels labels, IReadOnlyList<ReportFinding> findings, Action<ReportFinding> open) : Component
{
    protected override Node Build()
    {
        // The grid sorts only text columns that declare their type (preview defect, studio/docs/p0-baseline.md).
        var columns = new List<GridColumn<ReportFinding>>
        {
            new() { ColumnId = 1, ColumnOrder = 1, HeaderName = labels.T("Estado", "Status"), DataField = "Status", Width = 170, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Status },
            new() { ColumnId = 2, ColumnOrder = 2, HeaderName = labels.T("Regla", "Rule"), DataField = "Rule", Width = 110, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Rule },
            new() { ColumnId = 3, ColumnOrder = 3, HeaderName = labels.T("Ámbito", "Scope"), DataField = "Scope", Width = 260, CanGrow = 1, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Scope },
            new() { ColumnId = 4, ColumnOrder = 4, HeaderName = labels.T("Mensaje", "Message"), DataField = "Message", Width = 420, CanGrow = 2, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Message },
        };

        var options = new GridOptions<ReportFinding>
        {
            HeaderHeight = 44,
            RowHeight = 44,
            EnableSorting = true,
            Pagination = true,
            PaginationPageSize = 25,
            RowSelectionType = RowSelectionType.Single,
            RowClassFn = p => ["studio-row-" + p.RowData!.Status.ToLowerInvariant().Replace('_', '-')],
        };

        return Div(Class("studio-grid"), Id("findings-grid"), Attr("data-row-count", findings.Count.ToString()),
            new BlgGrid<ReportFinding>
            {
                GridData = findings.ToList(),
                GridColumns = columns,
                GridOptions = options,
                OnRowClicked = row => { if (row.RowData is not null) open(row.RowData); },
            });
    }
}
