using Dnet.NetWasm.Components.Overlay;
using Dnet.NetWasm.Components.PillTabs;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// The page shell: title, language, and two views. Both views stay mounted, so switching keeps what each one opened.
/// </summary>
internal sealed class StudioApp : Component
{
    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var view = new Signal<string?>("report");

        Node LanguageButton(string language, string text) =>
            Button(Type("button"), Id("language-" + language), Class("studio-language"), Attr("lang", language),
                Attr("aria-pressed", () => labels.Language.Value == language ? "true" : "false"),
                OnClick(() =>
                {
                    labels.Language.Value = language;
                    StudioBrowser.SetLanguage(language);
                }),
                text);

        var tabs = new DnetPillTabs<string>
        {
            Value = view,
            AriaLabel = new(() => labels.T("Vistas", "Views")),
            Items = new(() => new List<DnetPillTabItem<string>>
            {
                new("report", labels.T("Informe", "Report")),
                new("compare", labels.T("Comparar", "Compare")),
                new("architecture", labels.T("Arquitectura", "Architecture")),
                new("tasks", labels.T("Tareas", "Tasks")),
                new("policy", labels.T("Política", "Policy")),
                new("governance", labels.T("Gobierno", "Governance")),
                new("setup", labels.T("Configuración", "Setup")),
            }),
            Attributes = [Id("studio-views")],
        };

        return Div(Class("studio"),
            Header(Class("studio-header"),
                Div(Class("studio-title"),
                    H1("AAK Studio"),
                    Div(Class("studio-languages"), Attr("role", "group"), Attr("aria-label", () => labels.T("Idioma", "Language")),
                        LanguageButton("es", "Español"),
                        LanguageButton("en", "English"))),
                P(Class("studio-lede"),
                    Text(() => labels.T("Abre el JSON que escribe ", "Open the JSON written by ")),
                    Code("aak validate --format json"),
                    Text(() => labels.T(". Los informes no salen de este navegador.", ". Reports stay in this browser."))),
                tabs.Render()),
            Section(Id("view-report"), Attr("hidden", () => view.Value == "report" ? null : ""), new ReportView().Render()),
            Section(Id("view-compare"), Attr("hidden", () => view.Value == "compare" ? null : ""), new CompareView().Render()),
            Section(Id("view-architecture"), Attr("hidden", () => view.Value == "architecture" ? null : ""), new ArchitectureView().Render()),
            Section(Id("view-tasks"), Attr("hidden", () => view.Value == "tasks" ? null : ""), new TasksView().Render()),
            Section(Id("view-policy"), Attr("hidden", () => view.Value == "policy" ? null : ""), new PolicyView().Render()),
            Section(Id("view-governance"), Attr("hidden", () => view.Value == "governance" ? null : ""), new GovernanceView().Render()),
            Section(Id("view-setup"), Attr("hidden", () => view.Value == "setup" ? null : ""), new SetupView().Render()),
            new DnetOverlay { BaseZindex = 1100 });
    }
}
