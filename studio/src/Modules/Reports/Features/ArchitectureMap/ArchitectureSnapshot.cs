using System.Text.Json;

namespace AakStudio.Reports.Features.ArchitectureMap;

/// <summary>What a snapshot was taken from: the repository revision and the digests `aak validate` also reports.</summary>
public sealed record SnapshotInputs(string Revision, string PolicyDigest, string ObservedDigest);

/// <summary>A declared module or host, named as AAK names owners: <c>module:orders</c>, <c>host:cli</c>.</summary>
public sealed record Owner(string Id, string Kind, string Name, string Root);

/// <summary>A project as declared by policy and as observed by the adapter.</summary>
public sealed record ProjectNode(string Path, string Name, string? Owner, string? Role, bool Declared, bool Observed);

/// <summary>An exact project-to-project edge that policy declares, with the decisions it cites.</summary>
public sealed record DeclaredPermission(string From, string To);

/// <summary>
/// One observed dependency with its provenance. Project edges come from manifests; source edges from source files, resolved
/// to declared owners by the engine. <see cref="Resolved"/> is false when the engine found no single owner for the target.
/// </summary>
public sealed record ArchitectureEdge(
    string Level,
    string From,
    string To,
    string? FromProject,
    string? ToProject,
    string? FromOwner,
    string? ToOwner,
    string? SourcePath,
    string Kind,
    string Provider,
    string Resolution,
    string Confidence,
    bool Resolved,
    IReadOnlyList<string> ToOwnerCandidates);

/// <summary>The architecture view `aak studio` returns for one snapshot, read without changing any fact.</summary>
public sealed record ArchitectureSnapshot(
    string Project,
    string Adapter,
    SnapshotInputs Inputs,
    IReadOnlyList<Owner> Owners,
    IReadOnlyList<ProjectNode> Projects,
    IReadOnlyList<ArchitectureEdge> Edges,
    IReadOnlyList<DeclaredPermission> DeclaredPermissions,
    IReadOnlyList<string> DependencyRules,
    string SemanticCoverage);

/// <summary>Reads the bridge's architecture view. A view without its inputs cannot be correlated, so it is rejected.</summary>
public static class ArchitectureReader
{
    public static ArchitectureSnapshot? Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("inputs", out var inputs) || !root.TryGetProperty("declared", out var declared) || !root.TryGetProperty("observed", out var observed))
            {
                return null;
            }

            var snapshotInputs = new SnapshotInputs(Text(inputs, "repositoryRevision") ?? "", Text(inputs, "policyDigest") ?? "", Text(inputs, "observedDigest") ?? "");
            if (snapshotInputs.PolicyDigest.Length == 0 || snapshotInputs.ObservedDigest.Length == 0) return null;

            var owners = new List<Owner>();
            foreach (var (kind, property) in new[] { ("module", "modules"), ("host", "hosts") })
            {
                foreach (var item in Items(declared, property))
                {
                    var id = Text(item, "id") ?? "";
                    owners.Add(new Owner($"{kind}:{id}", kind, id, Text(item, "root") ?? ""));
                }
            }

            var declaredProjects = Items(declared, "projects").ToDictionary(item => Text(item, "path") ?? "", item => item);
            var observedProjects = Items(observed, "projects").ToDictionary(item => Text(item, "path") ?? "", item => item);
            var projects = declaredProjects.Keys.Union(observedProjects.Keys).Order(StringComparer.Ordinal).Select(path =>
            {
                declaredProjects.TryGetValue(path, out var d);
                observedProjects.TryGetValue(path, out var o);
                var name = (d.ValueKind == JsonValueKind.Object ? Text(d, "name") : null) ?? (o.ValueKind == JsonValueKind.Object ? Text(o, "name") : null) ?? path;
                return new ProjectNode(path, name,
                    d.ValueKind == JsonValueKind.Object ? Text(d, "owner") : null,
                    d.ValueKind == JsonValueKind.Object ? Text(d, "role") : null,
                    d.ValueKind == JsonValueKind.Object, o.ValueKind == JsonValueKind.Object);
            }).ToList();

            var edges = Items(observed, "edges").Select(item => new ArchitectureEdge(
                Text(item, "level") ?? "",
                Text(item, "from") ?? "",
                Text(item, "to") ?? "",
                Text(item, "fromProject"),
                Text(item, "toProject"),
                Text(item, "fromOwner"),
                Text(item, "toOwner"),
                Text(item, "sourcePath"),
                Text(item, "kind") ?? "",
                Text(item, "provider") ?? "",
                Text(item, "resolution") ?? "",
                Text(item, "confidence") ?? "",
                item.TryGetProperty("resolved", out var resolved) && resolved.ValueKind == JsonValueKind.True,
                item.TryGetProperty("toOwnerCandidates", out var candidates) && candidates.ValueKind == JsonValueKind.Array
                    ? candidates.EnumerateArray().Select(c => c.GetString() ?? "").ToList()
                    : [])).ToList();

            var permissions = Items(declared, "allowedProjectDependencies")
                .Select(item => new DeclaredPermission(Text(item, "from") ?? "", Text(item, "to") ?? "")).ToList();
            var rules = Items(declared, "dependencyRules").Select(item => item.GetRawText()).ToList();
            var coverage = observed.TryGetProperty("semantic", out var semantic) && semantic.ValueKind == JsonValueKind.Object
                ? Text(semantic, "coverage") ?? "unknown"
                : "unknown";

            return new ArchitectureSnapshot(Text(root, "project") ?? "", Text(root, "adapter") ?? "", snapshotInputs, owners, projects, edges, permissions, rules, coverage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
