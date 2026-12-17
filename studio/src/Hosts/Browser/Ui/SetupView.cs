using System.Globalization;
using System.Text.Json;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// A stepper over the bridge's setup protocol (ADR-008): the session's directory, the governance answers, a preview of
/// every file `aak init` or `aak adopt` would create in a staging copy, and an apply step that adds new files only.
/// The page only adapts the protocol; it never writes, stages or commits anything itself.
/// </summary>
internal sealed class SetupView : Component
{
    private sealed record PlannedFile(string Path, int Size, string Content);

    private sealed record Preview(string Id, bool Valid, bool EditsEnabled, string? Error, IReadOnlyList<PlannedFile> Files,
        IReadOnlyList<string> Preserved, IReadOnlyList<string> Actions, int? ValidationExit, string ValidationSummary);

    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var step = new Signal<int>(1);
        var repository = new Signal<string>("");
        var configured = new Signal<bool>(false);
        var incomplete = new Signal<IReadOnlyList<string>>([]);
        var mode = new Signal<string>("adopt");
        var codeowner = new Signal<string>("");
        var authorityId = new Signal<string>("architecture-maintainers");
        var solo = new Signal<bool>(false);
        var branch = new Signal<string>("main");
        var adapter = new Signal<string>("auto");
        var githubCi = new Signal<bool>(false);
        var preview = new Signal<Preview?>(null);
        var confirmed = new Signal<bool>(false);
        var busy = new Signal<bool>(false);
        var problem = new Signal<string?>(null);
        var outcome = new Signal<(string Kind, string Text)?>(null);
        var renders = 0;

        if (!StudioBrowser.HasBridge())
        {
            return Div(Class("studio-view"), P(Class("studio-muted"), Id("setup-unavailable"), Text(() => labels.T(
                "La configuración de un proyecto se prepara con `aak studio` iniciado en el directorio de destino.",
                "Project setup is prepared with `aak studio` started on the target directory."))));
        }

        OnMount(() => BridgeClient.GetSession(answer =>
        {
            if (!answer.HasData) return;
            using var document = JsonDocument.Parse(answer.Data);
            var data = document.RootElement;
            repository.Value = Str(data, "repositoryName") ?? "";
            configured.Value = data.TryGetProperty("configured", out var c) && c.ValueKind == JsonValueKind.True;
            mode.Value = Str(data, "setupRecommendation") ?? "adopt";
            incomplete.Value = Items(data, "incompleteSetup").Select(i => i.GetString() ?? "").ToList();
        }));

        void RunPreview()
        {
            busy.Value = true;
            problem.Value = null;
            outcome.Value = null;
            preview.Value = null;
            var options = new Dictionary<string, string>
            {
                ["mode"] = mode.Value,
                ["codeowner"] = codeowner.Value.Trim(),
                ["authorityId"] = authorityId.Value.Trim(),
                ["authorityMode"] = solo.Value ? "solo-maintainer" : "team",
                ["protectedBranch"] = branch.Value.Trim(),
                ["adapter"] = adapter.Value,
                ["ci"] = mode.Value == "adopt" && githubCi.Value ? "github" : "none",
            };
            BridgeClient.PreviewSetup(options, answer =>
            {
                busy.Value = false;
                if (!answer.HasData) { problem.Value = answer.ErrorMessage.Length > 0 ? answer.ErrorMessage : labels.T("No se pudo preparar la vista previa.", "The preview could not be prepared."); return; }
                using var document = JsonDocument.Parse(answer.Data);
                var data = document.RootElement;
                var validation = data.TryGetProperty("validation", out var v) && v.ValueKind == JsonValueKind.Object ? v : default;
                int? exit = validation.ValueKind == JsonValueKind.Object && validation.TryGetProperty("exitCode", out var e) && e.TryGetInt32(out var n) ? n : null;
                var summary = validation.ValueKind == JsonValueKind.Object && validation.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.Object
                    ? string.Join(" · ", s.EnumerateObject().Select(p => $"{p.Name} {p.Value}"))
                    : "";
                preview.Value = new Preview(
                    Str(data, "id") ?? "",
                    data.TryGetProperty("valid", out var valid) && valid.ValueKind == JsonValueKind.True,
                    data.TryGetProperty("editsEnabled", out var edits) && edits.ValueKind == JsonValueKind.True,
                    Str(data, "error"),
                    Items(data, "files").Select(f => new PlannedFile(Str(f, "path") ?? "", f.TryGetProperty("size", out var size) && size.TryGetInt32(out var bytes) ? bytes : 0, Str(f, "content") ?? "")).ToList(),
                    Items(data, "preserved").Select(p => p.GetString() ?? "").ToList(),
                    Items(data, "requiredActions").Select(a => a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : Str(a, "message") ?? Str(a, "action") ?? a.GetRawText()).ToList(),
                    exit, summary);
                confirmed.Value = false;
                step.Value = 3;
            });
        }

        void Apply()
        {
            if (preview.Value is not { Valid: true, EditsEnabled: true } current || !confirmed.Value) return;
            busy.Value = true;
            BridgeClient.ApplySetup(current.Id, answer =>
            {
                busy.Value = false;
                if (!answer.HasData)
                {
                    outcome.Value = ("failed", answer.ErrorMessage.Length > 0 ? answer.ErrorMessage : labels.T("No se pudo aplicar la configuración.", "The setup could not be applied."));
                    return;
                }
                using var document = JsonDocument.Parse(answer.Data);
                var data = document.RootElement;
                var created = Items(data, "created").Count();
                var kept = Items(data, "preserved").Select(p => p.GetString() ?? "").ToList();
                var exit = data.GetProperty("validation").TryGetProperty("exitCode", out var e) && e.TryGetInt32(out var n) ? n : -1;
                outcome.Value = ("applied", labels.T(
                    $"Se crearon {created} archivos sin commit; se conservaron {kept.Count} existentes{(kept.Count > 0 ? ": " + string.Join(", ", kept) : "")}. La validación terminó con salida {exit}. Revisa los archivos y sigue las acciones pendientes.",
                    $"Created {created} files, not committed; kept {kept.Count} existing{(kept.Count > 0 ? ": " + string.Join(", ", kept) : "")}. Validation exited {exit}. Review the files and follow the required actions."));
                preview.Value = null;
                step.Value = 4;
            });
        }

        Node StepMarker(int number, Func<string> title) => Li(Attr("aria-current", () => step.Value == number ? "step" : null),
            Class(() => step.Value == number ? "studio-step studio-step-current" : step.Value > number ? "studio-step studio-step-done" : "studio-step"),
            Text(() => $"{number}. {title()}"));

        Node Field(string id, Func<string> label, Signal<string> value, string placeholder = "") =>
            Label(Class("studio-search"), Attr("for", id), Span(Text(label)),
                Input(Type("text"), Id(id), Attr("autocomplete", "off"), Attr("placeholder", placeholder), Spread(Bind(value))));

        Node Choice(string name, string value, Func<string> label, Signal<string> selected) =>
            Label(Class("studio-check"), Input(Type("radio"), Attr("name", name), Id($"{name}-{value}"), Attr("value", value),
                Attr("checked", () => selected.Value == value ? "" : null), OnChange(_ => selected.Value = value)), Span(Text(label)));

        Node Target() => Section(Class("studio-expanded"), Id("setup-target"),
            P(Text(() => labels.T($"Directorio de esta sesión: {repository.Value}", $"This session's directory: {repository.Value}"))),
            When(() => configured.Value, () => P(Class("studio-warning"), Id("setup-configured"), Text(() => labels.T(
                "Este directorio ya tiene política de AAK. La adopción solo añadiría los archivos que falten.",
                "This directory already has AAK policy. Adoption would only add missing files."))), () => Text("")),
            When(() => incomplete.Value.Count > 0, () => P(Class("studio-error"), Id("setup-incomplete"), Attr("role", "alert"), Text(() => labels.T(
                $"Una configuración anterior se interrumpió tras crear: {string.Join(", ", incomplete.Value)}. Revísalos antes de continuar.",
                $"An earlier setup was interrupted after creating: {string.Join(", ", incomplete.Value)}. Review them before continuing."))), () => Text("")),
            Div(Class("studio-bridge-actions"), Attr("role", "radiogroup"), Attr("aria-label", () => labels.T("Tipo de configuración", "Kind of setup")),
                Choice("setup-mode", "adopt", () => labels.T("Adoptar un repositorio existente", "Adopt an existing repository"), mode),
                Choice("setup-mode", "init", () => labels.T("Inicializar un proyecto nuevo", "Initialize a new project"), mode)),
            Button(Type("button"), Id("setup-next-1"), Class("studio-action studio-action-primary"), OnClick(() => step.Value = 2), Text(() => labels.T("Siguiente", "Next"))));

        Node Governance() => Section(Class("studio-expanded"), Id("setup-governance"),
            Div(Class("studio-bridge-actions"),
                Field("setup-codeowner", () => labels.T("CODEOWNER", "CODEOWNER"), codeowner, "@team/architecture"),
                Field("setup-authority", () => labels.T("Id de autoridad", "Authority id"), authorityId),
                Field("setup-branch", () => labels.T("Rama protegida", "Protected branch"), branch)),
            Div(Class("studio-bridge-actions"),
                Label(Class("studio-check"), Input(Type("checkbox"), Id("setup-solo"), Spread(Bind(solo))), Span(Text(() => labels.T("Mantenedor único (atestación)", "Single maintainer (attestation)")))),
                Choice("setup-adapter", "auto", () => labels.T("Adaptador automático", "Automatic adapter"), adapter),
                Choice("setup-adapter", "dotnet", () => ".NET", adapter),
                Choice("setup-adapter", "python", () => "Python", adapter),
                When(() => mode.Value == "adopt",
                    () => Label(Class("studio-check"), Input(Type("checkbox"), Id("setup-ci"), Spread(Bind(githubCi))), Span(Text(() => labels.T("Añadir CI de GitHub", "Add GitHub CI")))),
                    () => Text(""))),
            Div(Class("studio-bridge-actions"),
                Button(Type("button"), Class("studio-action"), OnClick(() => step.Value = 1), Text(() => labels.T("Atrás", "Back"))),
                Button(Type("button"), Id("setup-preview"), Class("studio-action studio-action-primary"),
                    Attr("disabled", () => busy.Value || codeowner.Value.Trim().Length == 0 ? "" : null), OnClick(RunPreview),
                    Text(() => busy.Value ? labels.T("Preparando…", "Preparing…") : labels.T("Vista previa", "Preview")))));

        Node PreviewStep(Preview current) => Section(Class("studio-main"), Id("setup-preview-result"), Attr("data-valid", current.Valid ? "true" : "false"),
            Attr("data-files", current.Files.Count.ToString(CultureInfo.InvariantCulture)),
            current.Valid
                ? P(Class("studio-muted"), labels.T("Archivos que se crearían. Se prepararon en una copia aislada; tu directorio no ha cambiado.", "Files that would be created. They were prepared in an isolated copy; your directory has not changed."))
                : P(Class("studio-error"), Attr("role", "alert"), labels.T("La vista previa falló: ", "The preview failed: ") + (current.Error ?? labels.T("no se crearía ningún archivo.", "no file would be created."))),
            Ul(Class("studio-files"), Id("setup-files"), Spread(current.Files.Select(file => (Content)Li(Attr("data-path", file.Path),
                El("details", El("summary", Code(file.Path), $" · {file.Size} B"), Pre(Class("studio-evidence"), Text(file.Content))))).ToArray())),
            current.Preserved.Count == 0 ? Spread() : P(Id("setup-preserved"), Strong(labels.T("Se conservan sin cambios: ", "Kept unchanged: ")), string.Join(", ", current.Preserved)),
            current.ValidationExit is null ? Spread() : P(Id("setup-validation"), Strong(labels.T("Validación del resultado: ", "Validation of the result: ")),
                labels.T($"salida {current.ValidationExit} · ", $"exit {current.ValidationExit} · ") + current.ValidationSummary),
            current.Actions.Count == 0 ? Spread() : Div(Class("studio-attention"), Id("setup-actions"), Strong(labels.T("Acciones pendientes después", "Actions required afterwards")),
                Ul(Spread(current.Actions.Select(a => (Content)Li(a)).ToArray()))),
            !current.Valid ? Spread()
            : current.EditsEnabled
                ? Div(Class("studio-bridge-actions"),
                    Label(Class("studio-check"), Input(Type("checkbox"), Id("setup-confirm"), Spread(Bind(confirmed))),
                        Span(Text(() => labels.T("He revisado los archivos. Créalos sin commit y sin tocar los existentes.", "I reviewed the files. Create them without a commit and without touching existing ones.")))),
                    Button(Type("button"), Id("setup-apply"), Class("studio-action studio-action-primary"),
                        Attr("disabled", () => confirmed.Value && !busy.Value ? null : ""), OnClick(Apply), Text(() => labels.T("Crear los archivos", "Create the files"))))
                : P(Class("studio-warning"), Id("setup-read-only"), labels.T(
                    "Esta sesión no puede escribir. Inicia `aak studio --allow-edits` para crear estos archivos, o ejecuta tú `aak adopt` o `aak init`.",
                    "This session cannot write. Start `aak studio --allow-edits` to create these files, or run `aak adopt` or `aak init` yourself.")),
            Button(Type("button"), Class("studio-action"), OnClick(() => step.Value = 2), Text(() => labels.T("Atrás", "Back"))));

        IReadOnlyList<(int Key, int Step)> CurrentStep()
        {
            _ = labels.Language.Value;
            _ = configured.Value;
            _ = incomplete.Value;
            return [(++renders, step.Value)];
        }

        IReadOnlyList<(int Key, Preview Preview)> CurrentPreview()
        {
            _ = labels.Language.Value;
            return step.Value == 3 && preview.Value is { } current ? [(++renders, current)] : [];
        }

        return Div(Class("studio-view"), Id("setup"),
            Ol(Class("studio-stepper"), Id("setup-steps"),
                StepMarker(1, () => labels.T("Directorio", "Directory")),
                StepMarker(2, () => labels.T("Gobierno", "Governance")),
                StepMarker(3, () => labels.T("Vista previa", "Preview")),
                StepMarker(4, () => labels.T("Aplicar", "Apply"))),
            When(() => problem.Value is not null, () => Div(Class("studio-error"), Id("setup-error"), Attr("role", "alert"), Text(() => problem.Value ?? "")), () => Text("")),
            Each(CurrentStep, item => item.Key, item => item.Step switch
            {
                1 => Target(),
                2 => Governance(),
                _ => Text(""),
            }),
            Each(CurrentPreview, item => item.Key, item => PreviewStep(item.Preview)),
            When(() => outcome.Value is not null,
                () => P(Class(() => outcome.Value?.Kind == "applied" ? "studio-muted" : "studio-error"), Id("setup-result"),
                    Attr("data-outcome", () => outcome.Value?.Kind ?? ""), Attr("role", "status"), Text(() => outcome.Value?.Text ?? "")),
                () => Text("")));
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? Str(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
