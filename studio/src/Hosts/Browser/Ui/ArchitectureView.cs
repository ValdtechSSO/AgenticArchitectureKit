using System.Globalization;
using System.Text.Json;
using AakStudio.Reports.Features.ArchitectureMap;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace AakStudio.Browser.Ui;

/// <summary>
/// The bound repository's architecture from `aak studio`: declared owners and the observed links between them as an SVG map
/// and an accessible table, edges the engine could not attribute, one owner expanded at a time, and the direct consumers of
/// a selected path. A finding is linked to an edge only when the open report comes from the snapshot's exact inputs.
/// </summary>
internal sealed class ArchitectureView : Component
{
    private const int BoxWidth = 200;
    private const int BoxHeight = 56;
    private const int Gap = 48;

    protected override Node Build()
    {
        var labels = Inject<Labels>();
        var state = Inject<StudioState>();
        var snapshot = new Signal<ArchitectureSnapshot?>(null);
        var loading = new Signal<bool>(false);
        var problem = new Signal<string?>(null);
        var expanded = new Signal<string?>(null);
        var impactPath = new Signal<string?>(null);
        var impact = new Signal<string?>(null);
        var renders = 0;

        if (!StudioBrowser.HasBridge())
        {
            return Div(Class("studio-view"), P(Class("studio-muted"), Id("architecture-unavailable"), Text(() => labels.T(
                "Un informe por sí solo no permite reconstruir el grafo. Abre AAK Studio desde la dirección que imprime `aak studio` para explorar la arquitectura.",
                "A report alone cannot reconstruct the dependency graph. Open AAK Studio from the address `aak studio` printed to explore the architecture."))));
        }

        void Load()
        {
            loading.Value = true;
            problem.Value = null;
            BridgeClient.GetArchitecture(answer =>
            {
                loading.Value = false;
                if (!answer.HasData)
                {
                    problem.Value = answer.Outcome == BridgeOutcome.ApiError ? answer.ErrorMessage : labels.T("No se pudo obtener la arquitectura de aak studio.", "The architecture could not be read from aak studio.");
                    return;
                }
                var read = ArchitectureReader.Read(answer.Data);
                if (read is null)
                {
                    problem.Value = labels.T("aak studio devolvió una vista de arquitectura que no se puede leer.", "aak studio returned an architecture view that cannot be read.");
                    return;
                }
                impact.Value = null;
                impactPath.Value = null;
                snapshot.Value = read;
            });
        }

        bool Stale()
        {
            var current = snapshot.Value;
            var session = state.SessionInputs.Value;
            return current is not null && session.Revision.Length > 0
                && (session.Revision != current.Inputs.Revision || session.PolicyDigest != current.Inputs.PolicyDigest);
        }

        void ShowImpact(string path)
        {
            if (Stale()) return;
            impactPath.Value = path;
            impact.Value = null;
            BridgeClient.GetImpact(path, answer =>
            {
                if (impactPath.Value != path) return;
                impact.Value = answer.HasData ? answer.Data : "!" + (answer.ErrorMessage.Length > 0 ? answer.ErrorMessage : labels.T("No se pudo calcular el impacto.", "The impact could not be computed."));
            });
        }

        OnMount(Load);

        IReadOnlyList<(int Key, ArchitectureSnapshot Snapshot, ArchitectureProjection Projection, ViolationLinks Violations, bool Stale)> Current()
        {
            var current = snapshot.Value;
            _ = labels.Language.Value;
            if (current is null) return [];
            var stale = Stale();
            var violations = stale ? ViolationLinks.None : ViolationLinker.Link(current, state.CurrentReport.Value);
            return [(++renders, current, ArchitectureMapper.Project(current, expanded.Value), violations, stale)];
        }

        Node Map((int Key, ArchitectureSnapshot Snapshot, ArchitectureProjection Projection, ViolationLinks Violations, bool Stale) view)
        {
            var (_, current, projection, violations, stale) = view;
            var report = state.CurrentReport.Value;
            var linkedEdges = violations.ByEdge.Keys.ToHashSet();

            string Correlation() =>
                stale ? labels.T("La vista está desactualizada: el repositorio cambió. Actualízala antes de relacionarla con un informe.", "This view is stale: the repository changed. Refresh it before relating it to a report.")
                : report is null ? labels.T("Abre o valida un informe para enlazar sus hallazgos con las dependencias.", "Open or validate a report to link its findings to dependencies.")
                : violations.SameInputs ? labels.T($"Hallazgos enlazados desde el informe abierto ({violations.ByEdge.Count} dependencias con evidencia).", $"Findings linked from the open report ({violations.ByEdge.Count} dependencies with evidence).")
                : labels.T("El informe abierto procede de otras entradas (revisión, política u observación); sus hallazgos no se enlazan.", "The open report comes from other inputs (revision, policy or observation); its findings are not linked.");

            return Div(Class("studio-main"), Id("architecture"),
                Attr("data-stale", stale ? "true" : "false"),
                Attr("data-linked", violations.SameInputs ? violations.ByEdge.Count.ToString(CultureInfo.InvariantCulture) : "none"),
                El("dl", Class("studio-meta"), Id("architecture-meta"),
                    Meta(labels.T("Proyecto", "Project"), current.Project),
                    Meta(labels.T("Revisión", "Revision"), current.Inputs.Revision),
                    Meta(labels.T("Adaptador", "Adapter"), current.Adapter),
                    Meta(labels.T("Observación semántica", "Semantic observation"), current.SemanticCoverage),
                    Meta(labels.T("Propietarios", "Owners"), current.Owners.Count.ToString(CultureInfo.InvariantCulture)),
                    Meta(labels.T("Dependencias observadas", "Observed dependencies"), current.Edges.Count.ToString(CultureInfo.InvariantCulture))),
                P(Class(stale ? "studio-warning" : "studio-muted"), Id("architecture-correlation"), Attr("role", "status"), Correlation()),
                Svg(projection, linkedEdges),
                H3(labels.T("Dependencias entre propietarios declarados", "Dependencies between declared owners")),
                Table(Class("studio-table"), Id("architecture-links"),
                    Thead(Tr(Th(labels.T("Desde", "From")), Th(labels.T("Hacia", "To")), Th(labels.T("Observadas", "Observed")),
                        Th(labels.T("Resolución", "Resolution")), Th(labels.T("Confianza", "Confidence")), Th(labels.T("Hallazgos", "Findings")))),
                    Tbody(projection.Links.Count == 0
                        ? Tr(Td(Attr("colspan", "6"), labels.T("No se observaron dependencias entre propietarios distintos.", "No dependencies were observed between different owners.")))
                        : Spread(projection.Links.Select(link => (Content)Tr(
                            Attr("data-from", link.From), Attr("data-to", link.To),
                            Td(link.From), Td(link.To), Td(link.Count.ToString(CultureInfo.InvariantCulture)),
                            Td(string.Join(", ", link.Resolutions)), Td(link.Confidence),
                            Td(Findings(link.Edges, violations)))).ToArray()))),
                H3(labels.T("Dependencias sin un propietario declarado", "Dependencies without a declared owner")),
                P(Class("studio-muted"), labels.T(
                    "El motor no pudo atribuir estas dependencias a un único módulo o host declarado: pueden ser bibliotecas externas, archivos fuera de un proyecto o espacios de nombres ambiguos.",
                    "The engine could not attribute these dependencies to a single declared module or host: they may be external libraries, files outside a project, or ambiguous namespaces.")),
                Table(Class("studio-table"), Id("architecture-unattributed"), Attr("data-count", projection.Unattributed.Count.ToString(CultureInfo.InvariantCulture)),
                    Thead(Tr(Th(labels.T("Desde", "From")), Th(labels.T("Hacia", "To")), Th(labels.T("Archivo", "File")), Th(labels.T("Motivo", "Reason")), Th(labels.T("Procedencia", "Provenance")))),
                    Tbody(projection.Unattributed.Count == 0
                        ? Tr(Td(Attr("colspan", "5"), labels.T("Ninguna.", "None.")))
                        : Spread(projection.Unattributed.Select(edge => (Content)Tr(
                            Td(edge.FromOwner ?? edge.From), Td(edge.ToOwner ?? edge.To), Td(edge.SourcePath ?? edge.FromProject ?? "—"),
                            Td(Reason(edge)), Td($"{edge.Provider} · {edge.Resolution} · {edge.Confidence}"))).ToArray()))),
                H3(labels.T("Permisos declarados", "Declared permissions")),
                Ul(Id("architecture-permissions"),
                    current.DeclaredPermissions.Count == 0 && current.DependencyRules.Count == 0
                        ? Li(labels.T("La política no declara permisos de dependencia.", "Policy declares no dependency permissions."))
                        : Spread(current.DeclaredPermissions.Select(p => (Content)Li(Code($"{p.From} → {p.To}")))
                            .Concat(current.DependencyRules.Select(rule => (Content)Li(Code(rule)))).ToArray())),
                Expanded(projection, current, stale, violations));
        }

        Node Svg(ArchitectureProjection projection, HashSet<ArchitectureEdge> linkedEdges)
        {
            var hosts = projection.Owners.Where(o => o.Kind == "host").ToList();
            var modules = projection.Owners.Where(o => o.Kind != "host").ToList();
            var columns = Math.Max(1, Math.Max(hosts.Count, modules.Count));
            var width = columns * (BoxWidth + Gap) + Gap;
            var height = 2 * BoxHeight + 3 * Gap + 40;
            var positions = new Dictionary<string, (double X, double Y)>();
            void Place(List<Owner> row, double y)
            {
                var offset = (width - (row.Count * BoxWidth + (row.Count - 1) * Gap)) / 2.0;
                for (var i = 0; i < row.Count; i++) positions[row[i].Id] = (offset + i * (BoxWidth + Gap), y);
            }
            Place(hosts, Gap);
            Place(modules, Gap * 2 + BoxHeight + 40);

            Content Line(OwnerLink link)
            {
                var (fx, fy) = positions[link.From];
                var (tx, ty) = positions[link.To];
                var x1 = fx + BoxWidth / 2.0;
                var x2 = tx + BoxWidth / 2.0;
                var (y1, y2) = fy <= ty ? (fy + BoxHeight, ty) : (fy, ty + BoxHeight);
                if (Math.Abs(fy - ty) < 1) (y1, y2) = (fy + BoxHeight / 2.0, ty + BoxHeight / 2.0);
                var violated = link.Edges.Any(linkedEdges.Contains);
                return SvgEl("g", Attr("class", violated ? "studio-map-link studio-map-link-violated" : "studio-map-link"),
                    SvgEl("line", Attr("x1", F(x1)), Attr("y1", F(y1)), Attr("x2", F(x2)), Attr("y2", F(y2)), Attr("marker-end", violated ? "url(#studio-arrow-violated)" : "url(#studio-arrow)")),
                    SvgEl("text", Attr("x", F((x1 + x2) / 2 + 6)), Attr("y", F((y1 + y2) / 2)), Attr("class", "studio-map-count"),
                        Text(link.Count.ToString(CultureInfo.InvariantCulture) + (violated ? " !" : ""))));
            }

            Content Box(Owner owner)
            {
                var (x, y) = positions[owner.Id];
                var selected = projection.Expanded == owner.Id;
                return SvgEl("g", Attr("class", selected ? "studio-map-owner studio-map-owner-selected" : "studio-map-owner"),
                    Attr("role", "button"), Attr("tabindex", "0"), Attr("data-owner", owner.Id),
                    Attr("aria-pressed", selected ? "true" : "false"),
                    Attr("aria-label", labels.T($"{owner.Id}: mostrar sus proyectos y dependencias", $"{owner.Id}: show its projects and dependencies")),
                    OnClick(() => expanded.Value = selected ? null : owner.Id),
                    On("keydown", e => { if (e.Key is "Enter" or " ") expanded.Value = selected ? null : owner.Id; }),
                    SvgEl("rect", Attr("x", F(x)), Attr("y", F(y)), Attr("width", F(BoxWidth)), Attr("height", F(BoxHeight)), Attr("rx", "10")),
                    SvgEl("text", Attr("x", F(x + BoxWidth / 2.0)), Attr("y", F(y + 24)), Attr("text-anchor", "middle"), Attr("class", "studio-map-kind"), Text(owner.Kind)),
                    SvgEl("text", Attr("x", F(x + BoxWidth / 2.0)), Attr("y", F(y + 42)), Attr("text-anchor", "middle"), Attr("class", "studio-map-name"), Text(owner.Name)));
            }

            return Div(Class("studio-map"),
                SvgEl("svg", Id("architecture-map"), Attr("viewBox", $"0 0 {width} {height}"), Attr("width", F(width)), Attr("height", F(height)),
                    Attr("role", "group"), Attr("aria-label", labels.T("Mapa de propietarios declarados y dependencias observadas", "Map of declared owners and observed dependencies")),
                    SvgEl("defs",
                        Marker("studio-arrow", "studio-map-arrow"),
                        Marker("studio-arrow-violated", "studio-map-arrow studio-map-arrow-violated")),
                    Spread(projection.Links.Select(Line).ToArray()),
                    Spread(projection.Owners.Select(Box).ToArray())));
        }

        Node Expanded(ArchitectureProjection projection, ArchitectureSnapshot current, bool stale, ViolationLinks violations)
        {
            if (projection.Expanded is not { } owner)
            {
                return P(Class("studio-muted"), Id("architecture-expanded-empty"), labels.T("Elige un propietario en el mapa para ver sus proyectos y dependencias.", "Choose an owner on the map to see its projects and dependencies."));
            }

            Node ImpactButton(string path) => Button(Type("button"), Class("studio-link"), Attr("data-impact-path", path),
                stale ? Attr("disabled", "") : Spread(), OnClick(() => ShowImpact(path)),
                labels.T("Impacto directo", "Direct impact"));

            var root = current.Owners.First(o => o.Id == owner).Root;
            return Section(Class("studio-expanded"), Id("architecture-expanded"), Attr("data-owner", owner),
                H3(owner),
                P(Code(root), " ", ImpactButton(root)),
                Table(Class("studio-table"), Id("architecture-projects"),
                    Thead(Tr(Th(labels.T("Proyecto", "Project")), Th(labels.T("Ruta", "Path")), Th(labels.T("Rol", "Role")), Th(labels.T("Estado", "State")), Th(""))),
                    Tbody(projection.ExpandedProjects.Count == 0
                        ? Tr(Td(Attr("colspan", "5"), labels.T("No hay proyectos declarados para este propietario.", "No projects are declared for this owner.")))
                        : Spread(projection.ExpandedProjects.Select(project => (Content)Tr(
                            Td(project.Name), Td(Code(project.Path)), Td(project.Role ?? "—"),
                            Td(project.Declared && project.Observed ? labels.T("Declarado y observado", "Declared and observed")
                                : project.Declared ? labels.T("Declarado, no observado", "Declared, not observed") : labels.T("Observado, no declarado", "Observed, not declared")),
                            Td(ImpactButton(project.Path)))).ToArray()))),
                Table(Class("studio-table"), Id("architecture-owner-edges"),
                    Thead(Tr(Th(labels.T("Desde", "From")), Th(labels.T("Hacia", "To")), Th(labels.T("Archivo", "File")), Th(labels.T("Procedencia", "Provenance")), Th(labels.T("Hallazgos", "Findings")), Th(""))),
                    Tbody(Spread(projection.ExpandedEdges.Select(edge => (Content)Tr(
                        Td(edge.From), Td(edge.To), Td(edge.SourcePath ?? edge.FromProject ?? "—"),
                        Td($"{edge.Kind} · {edge.Provider} · {edge.Resolution} · {edge.Confidence}"),
                        Td(Findings([edge], violations)),
                        Td(edge.SourcePath is { } source ? ImpactButton(source) : edge.FromProject is { } project ? ImpactButton(project) : Spread()))).ToArray()))),
                Each(() => impactPath.Value is null ? [] : new[] { (impactPath.Value, impact.Value) }, item => item, item => Impact(item.Item1!, item.Item2)));
        }

        Node Impact(string path, string? data)
        {
            if (data is null) return P(Class("studio-muted"), Id("architecture-impact"), labels.T($"Calculando el impacto de {path}…", $"Computing the impact of {path}…"));
            if (data.StartsWith('!')) return P(Class("studio-error"), Id("architecture-impact"), Attr("role", "alert"), data[1..]);
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            var owners = Items(root, "owners").Select(o => Str(o, "path") ?? "").ToList();
            var modules = Items(root, "modules").Select(m => Str(m, "id") ?? "").ToList();
            var consumers = Items(root, "directConsumers").Select(c => (From: Str(c, "from") ?? "", Kind: Str(c, "kind") ?? "", Provider: Str(c, "provider") ?? "", Confidence: Str(c, "confidence") ?? "")).ToList();
            return Section(Class("studio-impact"), Id("architecture-impact"), Attr("data-path", path), Attr("data-consumers", consumers.Count.ToString(CultureInfo.InvariantCulture)),
                H3(labels.T($"Impacto directo de {path}", $"Direct impact of {path}")),
                El("dl", Class("studio-meta studio-meta-compact"),
                    Meta(labels.T("Proyectos propietarios", "Owning projects"), owners.Count == 0 ? "—" : string.Join(", ", owners)),
                    Meta(labels.T("Módulos", "Modules"), modules.Count == 0 ? "—" : string.Join(", ", modules))),
                consumers.Count == 0
                    ? P(Class("studio-muted"), labels.T("No se observaron consumidores directos.", "No direct consumers were observed."))
                    : Ul(Spread(consumers.Select(c => (Content)Li(Code(c.From), $" · {c.Kind} · {c.Provider} · {c.Confidence}")).ToArray())));
        }

        Node Findings(IEnumerable<ArchitectureEdge> edges, ViolationLinks violations)
        {
            var findings = edges.SelectMany(edge => violations.ByEdge.TryGetValue(edge, out var list) ? list : []).ToList();
            return findings.Count == 0 ? Text("—") : Span(Class("studio-finding-tags"),
                Spread(findings.Select(f => (Content)Span(Class("studio-tag studio-tag-" + f.Status.ToLowerInvariant().Replace('_', '-')), $"{f.Rule} {f.Status}")).ToArray()));
        }

        string Reason(ArchitectureEdge edge) =>
            edge.FromOwner is null ? labels.T("El origen no pertenece a un propietario declarado", "The source has no declared owner")
            : edge.ToOwnerCandidates.Count > 1 ? labels.T($"Destino ambiguo: {string.Join(", ", edge.ToOwnerCandidates)}", $"Ambiguous target: {string.Join(", ", edge.ToOwnerCandidates)}")
            : labels.T("El destino no pertenece a un propietario declarado", "The target has no declared owner");

        return Div(Class("studio-view"),
            Div(Class("studio-bridge-actions"),
                Button(Type("button"), Id("architecture-refresh"), Class("studio-action studio-action-primary"),
                    Attr("disabled", () => loading.Value ? "" : null), OnClick(Load),
                    Text(() => snapshot.Value is null ? labels.T("Cargar arquitectura", "Load architecture") : labels.T("Actualizar", "Refresh"))),
                Span(Class("studio-muted"), Text(() => loading.Value ? labels.T("Leyendo la arquitectura…", "Reading the architecture…") : ""))),
            When(() => problem.Value is not null, () => Div(Class("studio-error"), Id("architecture-error"), Attr("role", "alert"), Text(() => problem.Value ?? "")), () => Text("")),
            Each(Current, item => item.Key, Map));
    }

    private static string F(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static Content Marker(string id, string cssClass) =>
        SvgEl("marker", Attr("id", id), Attr("viewBox", "0 0 10 10"), Attr("refX", "9"), Attr("refY", "5"), Attr("markerWidth", "8"), Attr("markerHeight", "8"), Attr("orient", "auto-start-reverse"),
            SvgEl("path", Attr("d", "M 0 0 L 10 5 L 0 10 z"), Attr("class", cssClass)));

    private static Node Meta(string term, string value) => Div(El("dt", term), El("dd", Text(value)));

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
