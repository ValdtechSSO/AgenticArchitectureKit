using System.Globalization;
using System.Text.Json;
using AakStudio.Reports.Features.GovernanceRecords;
using AakStudio.Reports.Features.ReportBrowsing;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// Pending reviews with their exact fingerprints, review and waiver records with the state the engine gave them, and the
/// declared authority. It prepares a review template or a waiver draft to copy; it never writes, approves or merges one.
/// </summary>
internal sealed class GovernanceView : Component
{
    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var snapshot = new Signal<GovernanceSnapshot?>(null);
        var loading = new Signal<bool>(false);
        var problem = new Signal<string?>(null);
        var chosen = new Signal<IReadOnlyList<string>>([]);
        var draft = new Signal<(string Kind, string File, string Text)?>(null);
        var renders = 0;

        if (!StudioBrowser.HasBridge())
        {
            return Div(Class("studio-view"), P(Class("studio-muted"), Id("governance-unavailable"), Text(() => labels.T(
                "Las revisiones y excepciones se leen del repositorio. Abre AAK Studio desde la dirección que imprime `aak studio`.",
                "Reviews and waivers are read from the repository. Open AAK Studio from the address `aak studio` printed."))));
        }

        void Load()
        {
            loading.Value = true;
            problem.Value = null;
            BridgeClient.GetGovernance(answer =>
            {
                loading.Value = false;
                if (!answer.HasData) { problem.Value = answer.ErrorMessage.Length > 0 ? answer.ErrorMessage : labels.T("No se pudo leer el gobierno del repositorio.", "The repository's governance could not be read."); return; }
                snapshot.Value = GovernanceReader.Read(answer.Data);
                chosen.Value = [];
                draft.Value = null;
                if (snapshot.Value is null) problem.Value = labels.T("aak studio devolvió datos que no se pueden leer.", "aak studio returned data that cannot be read.");
            });
        }

        void ShowDraft(BridgeAnswer answer, string kind, string property)
        {
            if (!answer.HasData) { problem.Value = answer.ErrorMessage; return; }
            using var document = JsonDocument.Parse(answer.Data);
            var root = document.RootElement;
            // Utf8JsonWriter needs no reflection, unlike JsonSerializer, so it works in the trimmed AOT build.
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                root.GetProperty(property).WriteTo(writer);
            }
            var text = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            draft.Value = (kind, root.GetProperty("file").GetString() ?? "", text);
        }

        void Toggle(string fingerprint) =>
            chosen.Value = chosen.Value.Contains(fingerprint) ? chosen.Value.Where(f => f != fingerprint).ToList() : [.. chosen.Value, fingerprint];

        OnMount(Load);

        string State(RecordState state) => state switch
        {
            RecordState.Applied => labels.T("Aplicada", "Applied"),
            RecordState.Stale => labels.T("Obsoleta: su sujeto cambió y sigue pendiente", "Stale: its subject changed and stays pending"),
            RecordState.NeedsJustification => labels.T("Aplicada, pero requiere justificar su alcance", "Applied, but its scope needs justification"),
            RecordState.Invalid => labels.T("No válida", "Invalid"),
            RecordState.NotApplied => labels.T("No se aplica a ningún hallazgo", "Applies to no finding"),
            _ => state.ToString(),
        };

        Node View(GovernanceSnapshot current)
        {
            var reviews = current.ReviewStatuses;
            var waivers = current.WaiverStatuses;
            return Div(Class("studio-main"), Id("governance"),
                P(Class("studio-muted"), Id("governance-note"), labels.T(
                    "AAK Studio no aprueba nada. Prepara borradores para copiar; la autoridad declarada los completa, los registra en un PR revisado y los fusiona.",
                    "AAK Studio approves nothing. It prepares drafts to copy; the declared authority completes them, records them in a reviewed pull request, and merges them.")),
                H3(labels.T("Autoridad", "Authority")),
                Ul(Id("governance-authorities"), Spread(current.Authorities.Select(a => (Content)Li(
                    Strong(a.Id), $" ({current.AuthorityMode}) · ", string.Join(", ", a.Principals), " · ", Code(string.Join(", ", a.ProtectedScopes)))).ToArray())),

                H3(labels.T("Revisiones pendientes", "Pending reviews")),
                Table(Class("studio-table"), Id("governance-pending"), Attr("data-count", current.PendingReviews.Count.ToString(CultureInfo.InvariantCulture)),
                    Thead(Tr(Th(""), Th(labels.T("Regla", "Rule")), Th(labels.T("Ámbito", "Scope")), Th(labels.T("Huella exacta", "Exact fingerprint")), Th(labels.T("Mensaje", "Message")))),
                    Tbody(current.PendingReviews.Count == 0
                        ? Tr(Td(Attr("colspan", "5"), labels.T("No hay revisiones pendientes.", "No reviews are pending.")))
                        : Spread(current.PendingReviews.Select(f => (Content)Tr(Attr("data-fingerprint", f.Fingerprint!),
                            Td(Input(Type("checkbox"), Attr("aria-label", labels.T($"Incluir {f.Rule} {f.Scope}", $"Include {f.Rule} {f.Scope}")),
                                Attr("data-select", f.Fingerprint!), OnChange(_ => Toggle(f.Fingerprint!)))),
                            Td(f.Rule), Td(Code(f.Scope)), Td(Code(f.Fingerprint!)), Td(f.Message))).ToArray()))),
                Button(Type("button"), Id("governance-review-template"), Class("studio-action"),
                    Attr("disabled", () => chosen.Value.Count == 0 ? "" : null),
                    OnClick(() => BridgeClient.ReviewTemplate(chosen.Value, answer => ShowDraft(answer, "review", "reviews"))),
                    Text(() => labels.T("Preparar plantilla de revisión", "Prepare review template"))),

                H3(labels.T("Registros de revisión", "Review records")),
                Table(Class("studio-table"), Id("governance-reviews"),
                    Thead(Tr(Th("Id"), Th(labels.T("Regla", "Rule")), Th(labels.T("Ámbito", "Scope")), Th(labels.T("Estado", "State")),
                        Th(labels.T("Autoridad", "Authority")), Th(labels.T("Caduca", "Expires")), Th(labels.T("Motor", "Engine")))),
                    Tbody(reviews.Count == 0
                        ? Tr(Td(Attr("colspan", "7"), labels.T("No hay registros de revisión.", "There are no review records.")))
                        : Spread(reviews.Select(s => (Content)Tr(Attr("data-review", s.Record.Id), Attr("data-state", s.State.ToString()),
                            Td(Code(s.Record.Id)), Td(s.Record.Rule), Td(Code(s.Record.Scope)), Td(State(s.State)),
                            Td($"{s.Record.AuthorityId} · {string.Join(", ", s.Record.ReviewedBy)}"), Td(s.Record.ExpiresOn ?? "—"),
                            Td(string.Join(" ", s.Messages)))).ToArray()))),

                H3(labels.T("Hallazgos que se podrían eximir", "Findings a waiver could cover")),
                Table(Class("studio-table"), Id("governance-waivable"),
                    Thead(Tr(Th(labels.T("Regla", "Rule")), Th(labels.T("Ámbito", "Scope")), Th(labels.T("Mensaje", "Message")), Th(""))),
                    Tbody(current.Waivable.Count == 0
                        ? Tr(Td(Attr("colspan", "4"), labels.T("No hay hallazgos que fallen.", "No findings fail.")))
                        : Spread(current.Waivable.Select(f => (Content)Tr(Attr("data-rule", f.Rule), Attr("data-scope", f.Scope),
                            Td(f.Rule), Td(Code(f.Scope)), Td(f.Message),
                            Td(Button(Type("button"), Class("studio-link"), Attr("data-draft", f.Rule),
                                OnClick(() => BridgeClient.WaiverDraft(f.Rule, f.Scope, answer => ShowDraft(answer, "waiver", "waiver"))),
                                labels.T("Borrador de excepción", "Draft waiver"))))).ToArray()))),

                H3(labels.T("Registros de excepción", "Waiver records")),
                Table(Class("studio-table"), Id("governance-waivers"),
                    Thead(Tr(Th("Id"), Th(labels.T("Regla", "Rule")), Th(labels.T("Ámbito", "Scope")), Th(labels.T("Estado", "State")),
                        Th(labels.T("Cubre", "Covers")), Th(labels.T("Caduca", "Expires")), Th(labels.T("Motor", "Engine")))),
                    Tbody(waivers.Count == 0
                        ? Tr(Td(Attr("colspan", "7"), labels.T("No hay registros de excepción.", "There are no waiver records.")))
                        : Spread(waivers.Select(s => (Content)Tr(Attr("data-waiver", s.Record.Id), Attr("data-state", s.State.ToString()),
                            Td(Code(s.Record.Id)), Td(s.Record.Rule), Td(Code(s.Record.Scope)), Td(State(s.State)),
                            Td(s.Covers.Count == 0 ? "—" : string.Join(", ", s.Covers.Select(f => $"{f.Rule} {f.Status}"))),
                            Td(s.Record.ExpiresOn ?? "—"), Td(string.Join(" ", s.Messages)))).ToArray()))));
        }

        Node Draft((string Kind, string File, string Text) current) => Section(Class("studio-main"), Id("governance-draft"), Attr("data-kind", current.Kind),
            H3(current.Kind == "review" ? labels.T("Plantilla de revisión", "Review template") : labels.T("Borrador de excepción", "Waiver draft")),
            P(Class("studio-attention"), current.Kind == "review"
                ? labels.T(
                    $"Esto no es una aprobación. La autoridad publica su atestación, sustituye la decisión y la evidencia, añade el registro a {current.File} y lo fusiona mediante un PR revisado.",
                    $"This is not an approval. The authority posts its attestation, replaces the decision and evidence, adds the record to {current.File}, and merges it through a reviewed pull request.")
                : labels.T(
                    $"Esto no es una aprobación. La referencia de decisión es un marcador que no existe, así que pegado tal cual falla en WVR001. La autoridad lo completa con una decisión aceptada y lo añade a {current.File} mediante un PR revisado.",
                    $"This is not an approval. Its decision reference is a placeholder that does not exist, so pasted unchanged it fails WVR001. The authority completes it with an accepted decision and adds it to {current.File} through a reviewed pull request.")),
            Pre(Class("studio-evidence"), Id("governance-draft-text"), Text(current.Text)),
            Button(Type("button"), Id("governance-copy"), Class("studio-action"), OnClick(() => StudioBrowser.CopyText(current.Text)), Text(() => labels.T("Copiar", "Copy"))));

        IReadOnlyList<(int Key, GovernanceSnapshot Snapshot)> Current()
        {
            _ = labels.Language.Value;
            return snapshot.Value is { } current ? [(++renders, current)] : [];
        }

        IReadOnlyList<(int Key, (string Kind, string File, string Text) Draft)> CurrentDraft()
        {
            _ = labels.Language.Value;
            return draft.Value is { } current ? [(++renders, current)] : [];
        }

        return Div(Class("studio-view"),
            Div(Class("studio-bridge-actions"),
                Button(Type("button"), Id("governance-refresh"), Class("studio-action studio-action-primary"),
                    Attr("disabled", () => loading.Value ? "" : null), OnClick(Load),
                    Text(() => loading.Value ? labels.T("Validando…", "Validating…") : labels.T("Actualizar", "Refresh")))),
            When(() => problem.Value is not null, () => Div(Class("studio-error"), Id("governance-error"), Attr("role", "alert"), Text(() => problem.Value ?? "")), () => Text("")),
            Each(Current, item => item.Key, item => View(item.Snapshot)),
            Each(CurrentDraft, item => item.Key, item => Draft(item.Draft)));
    }
}
