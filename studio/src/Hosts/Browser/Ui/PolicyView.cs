using System.Globalization;
using System.Text.Json;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// Edits one module's feature areas through the bridge's write protocol (ADR-007): preview a candidate validated in
/// isolation, read its diff, changed findings and required decisions, confirm, and let the bridge write it atomically.
/// The page only adapts the protocol; it never writes, stages or commits anything itself.
/// </summary>
internal sealed class PolicyView : Component
{
    private sealed record ModuleAreas(string Id, string FeatureRoot, IReadOnlyList<string> Areas);

    private sealed record Candidate(string Id, string Module, bool Valid, string? Rejection, string Diff, string OriginalDigest,
        IReadOnlyList<(string Rule, string Scope, string Message, string? Before, string? After)> Changes,
        IReadOnlyList<(string Rule, string Scope, string Message)> Decisions);

    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var editsEnabled = new Signal<bool?>(null);
        var authorities = new Signal<IReadOnlyList<string>>([]);
        var modules = new Signal<IReadOnlyList<ModuleAreas>>([]);
        var selected = new Signal<string?>(null);
        var draft = new Signal<IReadOnlyList<string>>([]);
        var newArea = new Signal<string>("");
        var baseRef = new Signal<string>("");
        var candidate = new Signal<Candidate?>(null);
        var confirmed = new Signal<bool>(false);
        var busy = new Signal<bool>(false);
        var problem = new Signal<string?>(null);
        var outcome = new Signal<(string Kind, string Text)?>(null);
        var renders = 0;

        if (!StudioBrowser.HasBridge())
        {
            return Div(Class("studio-view"), P(Class("studio-muted"), Id("policy-unavailable"), Text(() => labels.T(
                "La política se edita a través de `aak studio --allow-edits`. Abre AAK Studio desde la dirección que imprime.",
                "Policy is edited through `aak studio --allow-edits`. Open AAK Studio from the address it printed."))));
        }

        void LoadModules()
        {
            BridgeClient.GetSession(answer =>
            {
                if (!answer.HasData) return;
                using var document = JsonDocument.Parse(answer.Data);
                var data = document.RootElement;
                editsEnabled.Value = data.TryGetProperty("editsEnabled", out var enabled) && enabled.ValueKind == JsonValueKind.True;
                authorities.Value = Items(data, "policyAuthorities").Select(item => item.GetString() ?? "").ToList();
            });
            BridgeClient.GetArchitecture(answer =>
            {
                if (!answer.HasData) { problem.Value = answer.ErrorMessage.Length > 0 ? answer.ErrorMessage : labels.T("No se pudo leer la política.", "The policy could not be read."); return; }
                using var document = JsonDocument.Parse(answer.Data);
                var declared = document.RootElement.GetProperty("declared");
                modules.Value = Items(declared, "modules")
                    .Where(item => Str(item, "featureRoot") is not null)
                    .Select(item => new ModuleAreas(Str(item, "id") ?? "", Str(item, "featureRoot")!, Items(item, "featureAreas").Select(a => a.GetString() ?? "").ToList()))
                    .ToList();
                if (selected.Value is { } id && modules.Value.FirstOrDefault(m => m.Id == id) is { } module) draft.Value = module.Areas;
            });
        }

        void Select(ModuleAreas module)
        {
            selected.Value = module.Id;
            draft.Value = module.Areas;
            candidate.Value = null;
            outcome.Value = null;
            problem.Value = null;
        }

        void Changed()
        {
            candidate.Value = null;
            confirmed.Value = false;
        }

        void Add()
        {
            var name = newArea.Value.Trim();
            if (name.Length == 0 || draft.Value.Contains(name)) return;
            draft.Value = [.. draft.Value, name];
            newArea.Value = "";
            Changed();
        }

        void Remove(string area)
        {
            draft.Value = draft.Value.Where(item => item != area).ToList();
            Changed();
        }

        void Preview()
        {
            if (selected.Value is not { } module) return;
            busy.Value = true;
            problem.Value = null;
            outcome.Value = null;
            BridgeClient.PrepareFeatureAreas(module, draft.Value, baseRef.Value, answer =>
            {
                busy.Value = false;
                if (!answer.HasData) { problem.Value = answer.ErrorMessage.Length > 0 ? answer.ErrorMessage : labels.T("No se pudo preparar el cambio.", "The change could not be prepared."); return; }
                using var document = JsonDocument.Parse(answer.Data);
                var data = document.RootElement;
                candidate.Value = new Candidate(
                    Str(data, "id") ?? "",
                    Str(data, "module") ?? module,
                    data.TryGetProperty("valid", out var valid) && valid.ValueKind == JsonValueKind.True,
                    Str(data, "rejection"),
                    Str(data, "diff") ?? "",
                    Str(data, "originalDigest") ?? "",
                    Items(data, "changedFindings").Select(c => (Str(c, "rule") ?? "", Str(c, "scope") ?? "", Str(c, "message") ?? "", Str(c, "before"), Str(c, "after"))).ToList(),
                    Items(data, "requiredDecisions").Select(c => (Str(c, "rule") ?? "", Str(c, "scope") ?? "", Str(c, "message") ?? "")).ToList());
                confirmed.Value = false;
            });
        }

        void Apply()
        {
            if (candidate.Value is not { Valid: true } current || !confirmed.Value) return;
            busy.Value = true;
            BridgeClient.ApplyEdit(current.Id, current.OriginalDigest, answer =>
            {
                busy.Value = false;
                candidate.Value = null;
                confirmed.Value = false;
                if (answer.HasData)
                {
                    using var document = JsonDocument.Parse(answer.Data);
                    var revalidation = document.RootElement.GetProperty("revalidation");
                    var code = revalidation.TryGetProperty("exitCode", out var exit) && exit.TryGetInt32(out var number) ? number : -1;
                    outcome.Value = ("written", labels.T(
                        $"Cambio escrito en {Str(document.RootElement, "policy")} sin commit. La revalidación terminó con salida {code}. Revísalo, regístralo con las decisiones necesarias y abre un PR.",
                        $"Change written to {Str(document.RootElement, "policy")}, not committed. Revalidation exited {code}. Review it, record the required decisions and open a pull request."));
                    LoadModules();
                }
                else if (answer.ErrorCode == "concurrent-edit")
                {
                    outcome.Value = ("conflict", answer.ErrorMessage);
                    LoadModules();
                }
                else
                {
                    outcome.Value = ("failed", answer.ErrorMessage.Length > 0 ? answer.ErrorMessage : labels.T("El cambio no se pudo escribir.", "The change could not be written."));
                }
            });
        }

        OnMount(LoadModules);

        Node CandidateView(Candidate current) => Section(Class("studio-main"), Id("policy-candidate"), Attr("data-valid", current.Valid ? "true" : "false"),
            P(Class(current.Valid ? "studio-muted" : "studio-error"), Attr("role", current.Valid ? "status" : "alert"),
                current.Valid ? labels.T("El motor acepta este cambio. Revisa el diff y las decisiones que requiere.", "The engine accepts this change. Review the diff and the decisions it requires.")
                    : labels.T("Cambio rechazado: ", "Change rejected: ") + current.Rejection),
            H3(labels.T("Diff", "Diff")),
            Pre(Class("studio-evidence"), Id("policy-diff"), Text(current.Diff)),
            H3(labels.T("Hallazgos que cambian", "Findings that change")),
            Table(Class("studio-table"), Id("policy-changes"),
                Thead(Tr(Th(labels.T("Regla", "Rule")), Th(labels.T("Ámbito", "Scope")), Th(labels.T("Antes", "Before")), Th(labels.T("Después", "After")), Th(labels.T("Mensaje", "Message")))),
                Tbody(current.Changes.Count == 0
                    ? Tr(Td(Attr("colspan", "5"), labels.T("Ningún hallazgo cambia.", "No finding changes.")))
                    : Spread(current.Changes.Select(c => (Content)Tr(Td(c.Rule), Td(c.Scope), Td(c.Before ?? "—"), Td(c.After ?? "—"), Td(c.Message))).ToArray()))),
            current.Decisions.Count == 0 ? Spread() : Div(Class("studio-attention"), Id("policy-decisions"),
                Strong(labels.T("Decisiones necesarias", "Required decisions")),
                Ul(Spread(current.Decisions.Select(d => (Content)Li(Code(d.Rule), $" {d.Scope}: {d.Message}")).ToArray())),
                P(labels.T("Regístralas con su referencia de decisión y la revisión de la autoridad antes de fusionar.", "Record them with their decision reference and the authority's review before merging."))),
            current.Valid
                ? Div(Class("studio-bridge-actions"),
                    Label(Class("studio-check"), Input(Type("checkbox"), Id("policy-confirm"), Spread(Bind(confirmed))),
                        Span(Text(() => labels.T(
                            $"Confirmo este cambio. Se escribe en el árbol de trabajo sin commit y debe revisarlo {Authorities()} antes de fusionarse.",
                            $"I confirm this change. It is written to the worktree, not committed, and must be reviewed by {Authorities()} before it merges.")))),
                    Button(Type("button"), Id("policy-apply"), Class("studio-action studio-action-primary"),
                        Attr("disabled", () => confirmed.Value && !busy.Value ? null : ""), OnClick(Apply),
                        Text(() => labels.T("Escribir el cambio", "Write the change"))))
                : Spread());

        string Authorities() => authorities.Value.Count == 0 ? labels.T("la autoridad declarada", "the declared authority") : string.Join(", ", authorities.Value);

        Node Editor(ModuleAreas module) => Section(Class("studio-expanded"), Id("policy-editor"), Attr("data-module", module.Id),
            H3(module.Id),
            P(Class("studio-muted"), labels.T($"Raíz de features: {module.FeatureRoot}. Cada área debe existir como carpeta bajo esa raíz.", $"Feature root: {module.FeatureRoot}. Each area must exist as a folder under that root.")),
            Ul(Class("studio-chips"), Id("policy-areas"), Spread(draft.Value.Select(area => (Content)Li(Class("studio-chip"), Attr("data-area", area),
                Span(area),
                editsEnabled.Value == true
                    ? Button(Type("button"), Class("studio-chip-remove"), Attr("aria-label", labels.T($"Quitar {area}", $"Remove {area}")), OnClick(() => Remove(area)), "×")
                    : Spread())).ToArray())),
            editsEnabled.Value == true
                ? Div(Class("studio-bridge-actions"),
                    Label(Class("studio-search"), Attr("for", "policy-new-area"), Span(Text(() => labels.T("Nueva área", "New area"))),
                        Input(Type("text"), Id("policy-new-area"), Attr("autocomplete", "off"), Spread(Bind(newArea)))),
                    Button(Type("button"), Id("policy-add"), Class("studio-action"), OnClick(Add), Text(() => labels.T("Añadir", "Add"))),
                    Label(Class("studio-search"), Attr("for", "policy-base"), Span(Text(() => labels.T("Base Git", "Git base"))),
                        Input(Type("text"), Id("policy-base"), Attr("placeholder", "HEAD"), Attr("autocomplete", "off"), Spread(Bind(baseRef)))),
                    Button(Type("button"), Id("policy-preview"), Class("studio-action studio-action-primary"),
                        Attr("disabled", () => busy.Value ? "" : null), OnClick(Preview),
                        Text(() => busy.Value ? labels.T("Validando…", "Validating…") : labels.T("Vista previa", "Preview"))))
                : Spread());

        IReadOnlyList<(int Key, ModuleAreas Module)> CurrentEditor()
        {
            _ = labels.Language.Value;
            _ = draft.Value;
            _ = editsEnabled.Value;
            return selected.Value is { } id && modules.Value.FirstOrDefault(m => m.Id == id) is { } module ? [(++renders, module)] : [];
        }

        IReadOnlyList<(int Key, Candidate Candidate)> CurrentCandidate()
        {
            _ = labels.Language.Value;
            _ = authorities.Value;
            return candidate.Value is { } current ? [(++renders, current)] : [];
        }

        return Div(Class("studio-view"),
            When(() => editsEnabled.Value == false,
                () => P(Class("studio-warning"), Id("policy-disabled"), Attr("role", "status"), Text(() => labels.T(
                    "La edición está desactivada en esta sesión. Inicia `aak studio --allow-edits` para cambiar la política desde aquí; mientras tanto, solo se muestra.",
                    "Editing is off for this session. Start `aak studio --allow-edits` to change policy from here; until then it is shown read-only."))),
                () => Text("")),
            P(Class("studio-muted"), Text(() => labels.T(
                "Por ahora solo se editan las áreas de feature de un módulo. El cambio se valida aparte, se escribe de forma atómica tras tu confirmación y nunca se hace commit.",
                "For now only a module's feature areas can be edited. The change is validated apart, written atomically after you confirm it, and never committed."))),
            When(() => problem.Value is not null, () => Div(Class("studio-error"), Id("policy-error"), Attr("role", "alert"), Text(() => problem.Value ?? "")), () => Text("")),
            Each(() => modules.Value.Count == 0 ? [] : new[] { modules.Value }, list => list, list => Ul(Class("studio-task-list"), Id("policy-modules"),
                Spread(list.Select(module => (Content)Li(Button(Type("button"), Class("studio-task"), Attr("data-module", module.Id),
                    Attr("aria-pressed", () => selected.Value == module.Id ? "true" : "false"), OnClick(() => Select(module)),
                    Strong(module.Id), Span(Class("studio-muted"), $" · {string.Join(", ", module.Areas)}")))).ToArray()))),
            Each(CurrentEditor, item => item.Key, item => Editor(item.Module)),
            Each(CurrentCandidate, item => item.Key, item => CandidateView(item.Candidate)),
            When(() => outcome.Value is not null,
                () => P(Class(() => outcome.Value?.Kind == "written" ? "studio-muted" : "studio-error"), Id("policy-result"),
                    Attr("data-outcome", () => outcome.Value?.Kind ?? ""), Attr("role", "status"), Text(() => outcome.Value?.Text ?? "")),
                () => Text("")));
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? Str(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
