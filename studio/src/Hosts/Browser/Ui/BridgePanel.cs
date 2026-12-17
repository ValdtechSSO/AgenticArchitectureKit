using System.Text.Json;
using AakStudio.Reports.Features.ReportBrowsing;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// Shown when the page was opened from `aak studio`: the bound repository, a Validate action with strict mode and an
/// optional Git base, the run's progress, and whether the bridge is still reachable. A finished report goes to the
/// report view exactly as the CLI printed it.
/// </summary>
internal sealed class BridgePanel(Action<ValidationReport, string> showReport) : Component
{
    private const int PollMilliseconds = 400;
    private const int HeartbeatMilliseconds = 3000;

    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var state = Inject<StudioState>();
        var connection = new Signal<string>("checking");
        var project = new Signal<string>("");
        var revision = new Signal<string>("");
        var dirty = new Signal<bool>(false);
        var kitVersion = new Signal<string>("");
        var strict = new Signal<bool>(true);
        var baseRef = new Signal<string>("");
        var runState = new Signal<string?>(null);
        var runMessage = new Signal<string?>(null);
        var configurationError = new Signal<string?>(null);
        string? currentRun = null;
        var alive = true;

        OnCleanup(() => alive = false);

        void Disconnected() => connection.Value = "disconnected";

        void ReadSession(BridgeAnswer answer)
        {
            if (!answer.HasData)
            {
                if (answer.Outcome is BridgeOutcome.Disconnected or BridgeOutcome.TimedOut) Disconnected();
                return;
            }
            using var document = JsonDocument.Parse(answer.Data);
            var data = document.RootElement;
            connection.Value = "connected";
            project.Value = Field(data, "project") ?? Field(data, "repositoryName") ?? "";
            revision.Value = ReportView.Short(Field(data, "repositoryRevision") ?? "");
            dirty.Value = data.TryGetProperty("worktreeDirty", out var value) && value.ValueKind == JsonValueKind.True;
            kitVersion.Value = Field(data, "kitVersion") ?? "";
            if (data.TryGetProperty("inputs", out var inputs) && inputs.ValueKind == JsonValueKind.Object)
            {
                var current = (Field(inputs, "repositoryRevision") ?? "", Field(inputs, "policyDigest") ?? "");
                if (state.SessionInputs.Peek() != current) state.SessionInputs.Value = current;
            }
        }

        void Heartbeat()
        {
            if (!alive) return;
            BridgeClient.GetSession(answer =>
            {
                ReadSession(answer);
                StudioBrowser.After(HeartbeatMilliseconds, Heartbeat);
            });
        }

        void Fail(BridgeAnswer answer)
        {
            runState.Value = answer.Outcome switch
            {
                BridgeOutcome.Disconnected => "disconnected",
                BridgeOutcome.TimedOut => "unanswered",
                BridgeOutcome.InvalidResponse => "invalid-response",
                _ => "refused",
            };
            runMessage.Value = answer.Outcome == BridgeOutcome.ApiError ? answer.ErrorMessage : null;
            if (answer.Outcome == BridgeOutcome.Disconnected) Disconnected();
        }

        void Track(string id, BridgeAnswer answer)
        {
            if (id != currentRun) return; // a late answer for a run the user has replaced
            if (!answer.HasData)
            {
                Fail(answer);
                return;
            }

            using var document = JsonDocument.Parse(answer.Data);
            var run = document.RootElement;
            var state = Field(run, "state") ?? "";
            if (state == "running")
            {
                runState.Value = "running";
                StudioBrowser.After(PollMilliseconds, () => BridgeClient.GetValidation(id, next => Track(id, next)));
                return;
            }

            runState.Value = state;
            runMessage.Value = Field(run, "error");
            if (state == "configuration-error")
            {
                configurationError.Value = Field(run, "error") ?? "";
                return;
            }
            if (state != "succeeded") return;

            var exitCode = run.TryGetProperty("exitCode", out var code) && code.TryGetInt32(out var number) ? number : -1;
            var read = run.TryGetProperty("report", out var report) && report.ValueKind == JsonValueKind.Object
                ? ReportReader.Read(report.GetRawText())
                : null;
            if (read is not { Succeeded: true })
            {
                runState.Value = "invalid-response";
                runMessage.Value = read?.Error is { } problem ? labels.Describe(problem) : null;
                return;
            }
            var completed = Field(run, "completedAt") ?? "";
            showReport(read.Report!, labels.T($"Validado por aak studio · {completed} · salida {exitCode}", $"Validated by aak studio · {completed} · exit {exitCode}"));
        }

        void Validate()
        {
            configurationError.Value = null;
            runMessage.Value = null;
            runState.Value = "starting";
            var requested = "pending-" + Guid.NewGuid().ToString("N");
            currentRun = requested;
            BridgeClient.StartValidation(strict.Value, baseRef.Value, answer =>
            {
                if (currentRun != requested) return;
                if (!answer.HasData)
                {
                    Fail(answer);
                    return;
                }
                using var document = JsonDocument.Parse(answer.Data);
                var id = Field(document.RootElement, "id") ?? "";
                currentRun = id;
                Track(id, answer);
            });
        }

        void Cancel()
        {
            if (currentRun is { } id && !id.StartsWith("pending-", StringComparison.Ordinal))
            {
                BridgeClient.CancelValidation(id, answer => Track(id, answer));
            }
        }

        OnMount(Heartbeat);

        bool Running() => runState.Value is "starting" or "running";

        string StateText() => runState.Value switch
        {
            null => "",
            "starting" or "running" => labels.T("Validando…", "Validating…"),
            "succeeded" => labels.T("Validación terminada.", "Validation finished."),
            "configuration-error" => labels.T("La configuración del repositorio no es válida (salida 2).", "The repository configuration is invalid (exit 2)."),
            "cancelled" => labels.T("Validación cancelada.", "Validation cancelled."),
            "timeout" => labels.T("La validación superó el tiempo límite y se detuvo.", "The validation exceeded its time limit and was stopped."),
            "disconnected" => labels.T("No se pudo contactar con aak studio.", "aak studio could not be reached."),
            "unanswered" => labels.T("aak studio no respondió a tiempo.", "aak studio did not answer in time."),
            "invalid-response" => labels.T("aak studio devolvió una respuesta que no se puede leer.", "aak studio returned an answer that cannot be read."),
            "refused" => labels.T("aak studio rechazó la petición.", "aak studio refused the request."),
            _ => labels.T("La validación falló.", "The validation failed."),
        } + (runMessage.Value is { Length: > 0 } detail && runState.Value is not "configuration-error" ? " " + detail : "");

        return Section(Class("studio-bridge"), Id("bridge"), Attr("data-connection", () => connection.Value), Attr("data-run-state", () => runState.Value ?? ""),
            Div(Class("studio-bridge-head"),
                Strong(Text(() => labels.T("Repositorio conectado", "Connected repository"))),
                Span(Class(() => "studio-connection studio-connection-" + connection.Value), Id("bridge-connection"), Attr("role", "status"),
                    Text(() => connection.Value switch
                    {
                        "connected" => labels.T("Conectado a aak studio", "Connected to aak studio"),
                        "disconnected" => labels.T("Desconectado: se muestra el último informe", "Disconnected: showing the last report"),
                        _ => labels.T("Conectando…", "Connecting…"),
                    }))),
            El("dl", Class("studio-meta studio-meta-compact"), Id("bridge-session"),
                Meta(() => labels.T("Proyecto", "Project"), () => project.Value),
                Meta(() => labels.T("Revisión", "Revision"), () => revision.Value + (dirty.Value ? labels.T(" (con cambios)", " (with changes)") : "")),
                Meta(() => labels.T("Versión de AAK", "AAK version"), () => kitVersion.Value)),
            Div(Class("studio-bridge-actions"),
                Label(Class("studio-check"), Input(Type("checkbox"), Id("bridge-strict"), Spread(Bind(strict))),
                    Span(Text(() => labels.T("Estricto (--fail-on-review)", "Strict (--fail-on-review)")))),
                Label(Class("studio-search"), Attr("for", "bridge-base"), Span(Text(() => labels.T("Base Git", "Git base"))),
                    Input(Type("text"), Id("bridge-base"), Attr("autocomplete", "off"), Attr("spellcheck", "false"),
                        Attr("placeholder", () => labels.T("Opcional, p. ej. main", "Optional, e.g. main")), Spread(Bind(baseRef)))),
                Button(Type("button"), Id("bridge-validate"), Class("studio-action studio-action-primary"),
                    Attr("disabled", () => Running() || connection.Value != "connected" ? "" : null),
                    OnClick(Validate),
                    Text(() => runState.Value is null or "starting" or "running" ? labels.T("Validar", "Validate") : labels.T("Validar de nuevo", "Validate again"))),
                Button(Type("button"), Id("bridge-cancel"), Class("studio-action"),
                    Attr("hidden", () => runState.Value == "running" ? null : ""),
                    OnClick(Cancel),
                    Text(() => labels.T("Cancelar", "Cancel")))),
            P(Class("studio-bridge-state"), Id("bridge-state"), Attr("aria-live", "polite"), Text(StateText)),
            When(() => configurationError.Value is not null,
                () => Div(Class("studio-error"), Id("bridge-configuration-error"), Attr("role", "alert"),
                    Strong(Text(() => labels.T("Error de configuración", "Configuration error"))),
                    Pre(Class("studio-evidence"), Text(() => configurationError.Value ?? ""))),
                () => Text("")));
    }

    private static string? Field(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Node Meta(Func<string> term, Func<string> value) => Div(El("dt", Text(term)), El("dd", Text(value)));
}
