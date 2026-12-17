using System.Globalization;
using AakStudio.Reports.Features.TaskEvidence;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// Long-running tasks recorded with `aak checkpoint`: pick a task, see how it stands against its original plan, what needs
/// attention, and every checkpoint on a timeline. It shows recorded evidence only; reading never writes a resume receipt
/// and nothing here claims that an agent is working now.
/// </summary>
internal sealed class TasksView : Component
{
    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var tasks = new Signal<IReadOnlyList<TaskSummary>?>(null);
        var selected = new Signal<string?>(null);
        var timeline = new Signal<TaskTimeline?>(null);
        var problem = new Signal<string?>(null);
        var loading = new Signal<bool>(false);
        var renders = 0;

        if (!StudioBrowser.HasBridge())
        {
            return Div(Class("studio-view"), P(Class("studio-muted"), Id("tasks-unavailable"), Text(() => labels.T(
                "Las tareas se leen de los checkpoints del repositorio. Abre AAK Studio desde la dirección que imprime `aak studio` para verlas.",
                "Tasks are read from the repository's checkpoints. Open AAK Studio from the address `aak studio` printed to see them."))));
        }

        void Fail(BridgeAnswer answer) =>
            problem.Value = answer.Outcome == BridgeOutcome.ApiError ? answer.ErrorMessage : labels.T("No se pudo leer la información de aak studio.", "The information could not be read from aak studio.");

        void Open(string id)
        {
            selected.Value = id;
            timeline.Value = null;
            problem.Value = null;
            BridgeClient.GetTask(id, answer =>
            {
                if (selected.Value != id) return;
                if (!answer.HasData) { Fail(answer); return; }
                timeline.Value = TaskEvidenceReader.ReadTimeline(answer.Data);
                if (timeline.Value is null) problem.Value = labels.T("aak studio devolvió una tarea que no se puede leer.", "aak studio returned a task that cannot be read.");
            });
        }

        void Load()
        {
            loading.Value = true;
            problem.Value = null;
            BridgeClient.GetTasks(answer =>
            {
                loading.Value = false;
                if (!answer.HasData) { Fail(answer); return; }
                tasks.Value = TaskEvidenceReader.ReadList(answer.Data) ?? [];
                if (selected.Value is { } id) Open(id);
            });
        }

        OnMount(Load);

        Node TaskList(IReadOnlyList<TaskSummary> items) => items.Count == 0
            ? P(Class("studio-muted"), Id("tasks-empty"), labels.T(
                "Este repositorio no tiene tareas con checkpoints. Se crean con `aak checkpoint create`.",
                "This repository has no tasks with checkpoints. They are created with `aak checkpoint create`."))
            : Ul(Class("studio-task-list"), Id("tasks-list"), Spread(items.Select(task => (Content)Li(
                Button(Type("button"), Class("studio-task"), Attr("data-task", task.TaskId),
                    Attr("aria-pressed", () => selected.Value == task.TaskId ? "true" : "false"),
                    OnClick(() => Open(task.TaskId)),
                    Strong(task.TaskId),
                    Span(Class("studio-muted"), task.Valid
                        ? labels.T($" · {task.CheckpointCount} checkpoints · plan {task.PlanPath} · último {task.LatestCreatedAt}", $" · {task.CheckpointCount} checkpoints · plan {task.PlanPath} · last {task.LatestCreatedAt}")
                        : labels.T(" · cadena no válida", " · invalid chain")),
                    task.Valid ? Spread() : P(Class("studio-error"), Attr("role", "alert"), task.Error ?? "")))).ToArray()));

        string StatusText(string? status) => status switch
        {
            "RESUMED" => labels.T("Reanudada: el plan original y el último checkpoint se entregaron antes de continuar, y el espacio de trabajo coincide.", "Resumed: the original plan and latest checkpoint were supplied before continuing, and the workspace matches."),
            "IN_PROGRESS" => labels.T("En curso según la evidencia: hubo una reanudación válida y el espacio de trabajo ha cambiado desde el último checkpoint.", "In progress by the evidence: there was a valid resume and the workspace changed since the latest checkpoint."),
            "RESUME_REQUIRED" => labels.T("Reanudación pendiente: el siguiente segmento debe empezar con `aak checkpoint resume`.", "Resume required: the next segment must start with `aak checkpoint resume`."),
            "UNRESUMED_WORKSPACE_DRIFT" => labels.T("El espacio de trabajo cambió sin una reanudación válida. La cadena no garantiza la continuidad.", "The workspace changed without a valid resume. The chain does not prove continuity."),
            "PLAN_MISMATCH" => labels.T("El plan original cambió respecto al que registra la cadena.", "The original plan differs from the one the chain records."),
            null => labels.T("No se pudo verificar el estado actual.", "The current state could not be verified."),
            _ => status,
        };

        string AttentionText(TaskAttention item) => item switch
        {
            TaskAttention.PlanMissing => labels.T("Falta el plan original registrado.", "The recorded original plan is missing."),
            TaskAttention.PlanChanged => labels.T("El plan original cambió.", "The original plan changed."),
            TaskAttention.WorkspaceDriftWithoutResume => labels.T("Cambios sin reanudación válida.", "Changes without a valid resume."),
            TaskAttention.ResumeRequired => labels.T("Falta la reanudación del siguiente segmento.", "The next segment has not been resumed."),
            TaskAttention.TestsNotPassing => labels.T("Las pruebas del último checkpoint no pasaron o no se ejecutaron.", "The latest checkpoint's tests did not pass or did not run."),
            TaskAttention.InvariantsAtRisk => labels.T("Hay invariantes en riesgo o desconocidos.", "Some invariants are at risk or unknown."),
            TaskAttention.OpenRisks => labels.T("Hay riesgos abiertos.", "There are open risks."),
            TaskAttention.InvalidChain => labels.T("La cadena no es válida.", "The chain is invalid."),
            _ => item.ToString(),
        };

        Node Entry(TimelineEntry entry, TaskTimeline current) => Li(Class("studio-timeline-entry"), Attr("data-sequence", entry.Sequence.ToString(CultureInfo.InvariantCulture)),
            Attr("data-tests", entry.TestStatus),
            Div(Class("studio-timeline-head"),
                Strong($"#{entry.Sequence}"), " ",
                Span(entry.CreatedAt), " · ",
                Code(ReportView.Short(entry.Revision) + (entry.WorkspaceDirty ? "+dirty" : "")), " · ",
                Span(Class("studio-tag studio-tag-tests-" + entry.TestStatus), labels.T($"pruebas: {entry.TestStatus}", $"tests: {entry.TestStatus}"))),
            P(Class("studio-muted"), entry.TestReason),
            entry.Tests.Count == 0 ? Spread() : Ul(Class("studio-tests"), Spread(entry.Tests.Select(test => (Content)Li(
                Attr("data-outcome", test.Outcome),
                Code(test.Command), $" → {test.Outcome} (exit {test.ExitCode}) · {test.CompletedAt}")).ToArray())),
            P(Strong(labels.T("Siguiente objetivo: ", "Next objective: ")), entry.NextObjective),
            entry.OpenRisks.Count == 0 ? Spread() : P(Strong(labels.T("Riesgos abiertos: ", "Open risks: ")),
                string.Join("; ", entry.OpenRisks.Select(risk => $"{risk.Id} ({risk.Severity}) {risk.Description}"))),
            entry.ResolvedRisks.Count == 0 ? Spread() : P(Strong(labels.T("Riesgos resueltos: ", "Resolved risks: ")), string.Join(", ", entry.ResolvedRisks)),
            entry.Invariants.All(i => i.Status == "holds") ? Spread() : P(Strong(labels.T("Invariantes que no se cumplen con certeza: ", "Invariants not known to hold: ")),
                string.Join("; ", entry.Invariants.Where(i => i.Status != "holds").Select(i => $"{i.Id} {i.Status}"))),
            P(Class("studio-muted"), labels.T($"{entry.Decisions} decisiones · {entry.PlanDeviations} desviaciones del plan", $"{entry.Decisions} decisions · {entry.PlanDeviations} plan deviations")),
            Spread(current.Receipts.Where(r => r.CheckpointSequence == entry.Sequence).Select(r => (Content)P(Class("studio-timeline-resume"),
                labels.T($"Reanudada desde este checkpoint el {r.ResumedAt}", $"Resumed from this checkpoint at {r.ResumedAt}"))).ToArray()));

        Node Timeline(TaskTimeline current)
        {
            var attention = current.Attention;
            return Section(Class("studio-main"), Id("task"), Attr("data-task", current.TaskId), Attr("data-status", current.Status ?? "unknown"),
                Attr("data-attention", string.Join(",", attention)),
                H3(current.TaskId),
                El("dl", Class("studio-meta"),
                    FindingView.Meta(labels.T("Objetivo global", "Global objective"), current.GlobalObjective),
                    FindingView.Meta(labels.T("Plan original", "Original plan"), current.PlanPath),
                    FindingView.Meta(labels.T("Checkpoints", "Checkpoints"), current.Checkpoints.Count.ToString(CultureInfo.InvariantCulture)),
                    FindingView.Meta(labels.T("Último checkpoint", "Latest checkpoint"), current.Latest?.CreatedAt ?? "—")),
                P(Class(current.Status is "RESUMED" or "IN_PROGRESS" ? "studio-muted" : "studio-warning"), Id("task-status"), Attr("role", "status"), StatusText(current.Status)),
                current.PlanError is null ? Spread() : P(Class("studio-error"), Id("task-plan-error"), Attr("role", "alert"), current.PlanError),
                attention.Count == 0 ? Spread() : Div(Class("studio-attention"), Id("task-attention"),
                    Strong(labels.T("Requiere atención", "Needs attention")),
                    Ul(Spread(attention.Select(item => (Content)Li(Attr("data-attention", item.ToString()), AttentionText(item))).ToArray()))),
                current.Findings.Count == 0 ? Spread() : Ul(Class("studio-findings"), Id("task-findings"),
                    Spread(current.Findings.Select(f => (Content)Li(Code(f.Rule), $" {f.Status} — {f.Message}")).ToArray())),
                P(Class("studio-muted"), Id("task-evidence-note"), labels.T(
                    "AAK Studio muestra la evidencia registrada. No sabe si un agente está trabajando ahora, y leer una tarea no crea ningún recibo de reanudación.",
                    "AAK Studio shows recorded evidence. It does not know whether an agent is working now, and reading a task never creates a resume receipt.")),
                H3(labels.T("Línea temporal", "Timeline")),
                Ol(Class("studio-timeline"), Id("task-timeline"), Spread(current.Checkpoints.Select(entry => (Content)Entry(entry, current)).ToArray())));
        }

        IReadOnlyList<(int Key, TaskTimeline Timeline)> Current()
        {
            _ = labels.Language.Value;
            return timeline.Value is { } current ? [(++renders, current)] : [];
        }

        IReadOnlyList<(int Key, IReadOnlyList<TaskSummary> Tasks)> CurrentTasks()
        {
            _ = labels.Language.Value;
            _ = selected.Value;
            return tasks.Value is { } items ? [(++renders, items)] : [];
        }

        return Div(Class("studio-view"),
            Div(Class("studio-bridge-actions"),
                Button(Type("button"), Id("tasks-refresh"), Class("studio-action studio-action-primary"),
                    Attr("disabled", () => loading.Value ? "" : null), OnClick(Load),
                    Text(() => labels.T("Actualizar", "Refresh")))),
            When(() => problem.Value is not null, () => Div(Class("studio-error"), Id("tasks-error"), Attr("role", "alert"), Text(() => problem.Value ?? "")), () => Text("")),
            Each(CurrentTasks, item => item.Key, item => TaskList(item.Tasks)),
            Each(Current, item => item.Key, item => Timeline(item.Timeline)));
    }
}
