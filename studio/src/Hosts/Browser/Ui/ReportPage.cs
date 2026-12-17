using AakStudio.Reports.Features.ReportBrowsing;
using Dnet.NetWasm.Components.Button;
using Dnet.NetWasm.Components.Dialog.Infrastructure.Interfaces;
using Dnet.NetWasm.Components.Dialog.Infrastructure.Models;
using Dnet.NetWasm.Components.Grid;
using Dnet.NetWasm.Components.Grid.Infrastructure.Entities;
using Dnet.NetWasm.Components.Grid.Infrastructure.Enums;
using Dnet.NetWasm.Components.Overlay;
using Dnet.NetWasm.Components.Overlay.Infrastructure.Enums;
using Dnet.NetWasm.Infrastructure.Models.SearchModels;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// The P0 page: open a validation report from disk, see its counts, filter and sort its findings, and open one finding.
/// Reading and filtering belong to the reports module; this page only adapts them to the browser.
/// </summary>
internal sealed class ReportPage : Component
{
    private const string FileInputId = "report-file";

    protected override Node Build()
    {
        var dialogs = Inject<IDialogService>();
        var report = new Signal<ValidationReport?>(null);
        var fileName = new Signal<string>("");
        var error = new Signal<string?>(null);
        var filter = new Signal<FindingFilter>(FindingFilter.Everything);
        var parseMs = new Signal<double>(0);
        var filterMs = new Signal<double>(0);
        var renders = 0;

        void Load(string name, string text, string readError)
        {
            if (readError.Length > 0)
            {
                error.Value = $"The file could not be read: {readError}";
                return;
            }

            var started = StudioBrowser.Now();
            var result = ReportReader.Read(text);
            parseMs.Value = StudioBrowser.Now() - started;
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

        void ShowFinding(ReportFinding finding) =>
            dialogs.Open(reference => FindingDetails(finding, () => reference.Detach(CloseReason.Cancel)),
                new DialogConfig { Title = $"{finding.Rule} · {finding.Status}", Width = "640px", Height = "auto" });

        Node CountButton(string label, string id, FindingFilter target, int count) =>
            Button(Type("button"), Id(id), Class("studio-count"),
                Attr("aria-pressed", () => filter.Value == target ? "true" : "false"),
                OnClick(() => filter.Value = target),
                Span(Class("studio-count-value"), count.ToString()),
                Span(Class("studio-count-label"), label));

        Node Summary(ValidationReport current) => Div(
            El("dl", Class("studio-meta"), Id("report-meta"),
                Meta("Project", current.Project),
                Meta("Revision", current.RepositoryRevision.Length > 12 ? current.RepositoryRevision[..12] : current.RepositoryRevision),
                Meta("Generated", current.GeneratedAt),
                Meta("AAK version", current.ToolVersion),
                Meta("Adapter", current.Adapter),
                Meta("Observation coverage", current.ObservationCoverage)),
            Div(Class("studio-counts"), Attr("role", "group"), Attr("aria-label", "Filter findings by status"),
                CountButton("All", "count-all", FindingFilter.Everything, current.Findings.Count),
                CountButton("Unresolved", "count-unresolved", new FindingFilter(UnresolvedOnly: true), current.UnresolvedCount),
                Spread(FindingStatus.All.Select(status => (Content)CountButton(
                    status, "count-" + status.ToLowerInvariant().Replace('_', '-'), new FindingFilter(Status: status), current.Summary[status])).ToArray())));

        // Each rebuilds its single item when the key changes: a new report rebuilds the summary, and a new report or filter
        // rebuilds the grid with the rows the reports module selected.
        IReadOnlyList<ValidationReport> CurrentReport() => report.Value is { } current ? [current] : [];

        IReadOnlyList<(int Key, IReadOnlyList<ReportFinding> Rows)> CurrentRows()
        {
            var current = report.Value;
            var selected = filter.Value;
            if (current is null) return [];
            var started = StudioBrowser.Now();
            var rows = selected.Apply(current.Findings);
            filterMs.Value = StudioBrowser.Now() - started;
            return [(++renders, rows)];
        }

        return Div(Class("studio"),
            Header(Class("studio-header"),
                H1("AAK Studio"),
                P(Class("studio-lede"), "Open the JSON written by ", Code("aak validate --format json"), ". The report stays in this browser."),
                Label(Class("studio-file"), Attr("for", FileInputId), Span("Open validation report"),
                    Input(Type("file"), Id(FileInputId), Attr("accept", ".json,application/json"),
                        On("change", _ => StudioBrowser.ReadReport(FileInputId, Load))))),
            When(() => error.Value is not null,
                () => Div(Class("studio-error"), Id("report-error"), Attr("role", "alert"), Text(() => error.Value ?? "")),
                () => Text("")),
            When(() => report.Value is not null,
                () => Main(Class("studio-main"), Id("report"),
                    Attr("data-parse-ms", () => parseMs.Value.ToString("F1")),
                    Attr("data-filter-ms", () => filterMs.Value.ToString("F1")),
                    P(Class("studio-file-name"), Id("report-file-name"), Text(() => fileName.Value)),
                    Each(CurrentReport, current => current, Summary),
                    Label(Class("studio-search"), Attr("for", "finding-search"), Span("Find"),
                        Input(Type("search"), Id("finding-search"), Attr("autocomplete", "off"), Attr("spellcheck", "false"),
                            Attr("placeholder", "Rule, scope or message"),
                            Value(() => filter.Value.Text),
                            OnInput(e => filter.Value = filter.Value with { Text = e.Value ?? "" }))),
                    Each(CurrentRows, item => item.Key, item => new FindingsGrid(item.Rows, ShowFinding).Render())),
                () => Text("")),
            new DnetOverlay { BaseZindex = 1100 });
    }

    private static Node Meta(string term, string value) => Div(El("dt", term), El("dd", Text(value)));

    private static Node FindingDetails(ReportFinding finding, Action close) => Div(Class("studio-detail"), Id("finding-detail"),
        El("dl",
            Meta("Rule", finding.Rule),
            Meta("Status", finding.Status),
            Meta("Scope", finding.Scope),
            Meta("Message", finding.Message),
            Meta("Reference", finding.Reference),
            finding.Waiver is null ? Spread() : Meta("Waiver", finding.Waiver),
            finding.Review is null ? Spread() : Meta("Review", finding.Review)),
        H3("Evidence"),
        Pre(Class("studio-evidence"), Text(finding.Evidence)),
        new DnetButton { Attributes = [Id("finding-detail-close")], OnClick = close, ChildContent = new Slot(() => Text("Close")) });
}

/// <summary>The findings in a sortable Dnet grid. Clicking a row opens its details.</summary>
internal sealed class FindingsGrid(IReadOnlyList<ReportFinding> findings, Action<ReportFinding> open) : Component
{
    protected override Node Build()
    {
        var columns = new List<GridColumn<ReportFinding>>
        {
            new() { ColumnId = 1, ColumnOrder = 1, HeaderName = "Status", DataField = "Status", Width = 170, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Status },
            new() { ColumnId = 2, ColumnOrder = 2, HeaderName = "Rule", DataField = "Rule", Width = 110, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Rule },
            new() { ColumnId = 3, ColumnOrder = 3, HeaderName = "Scope", DataField = "Scope", Width = 260, CanGrow = 1, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Scope },
            new() { ColumnId = 4, ColumnOrder = 4, HeaderName = "Message", DataField = "Message", Width = 420, CanGrow = 2, Sortable = true, CellDataType = CellDataType.Text, CellDataFn = p => p.RowData!.Message },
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
