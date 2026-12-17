using System.Text.Json;
using AakStudio.Reports.Features.ReportBrowsing;

namespace AakStudio.Reports.Features.ArchitectureMap;

/// <summary>Observed edges between two declared owners, with the weakest provenance among them.</summary>
public sealed record OwnerLink(string From, string To, IReadOnlyList<ArchitectureEdge> Edges)
{
    public int Count => Edges.Count;

    /// <summary>"exact" only when every edge is exact; otherwise the first weaker confidence observed.</summary>
    public string Confidence => Edges.Select(edge => edge.Confidence).FirstOrDefault(value => value != "exact") ?? "exact";

    public IReadOnlyList<string> Resolutions => Edges.Select(edge => edge.Resolution).Distinct().Order(StringComparer.Ordinal).ToList();
}

/// <summary>
/// The map shown to the user: owners, the observed links between them, one owner expanded to its projects, and the edges
/// the engine could not attribute to a declared owner, kept apart so missing evidence stays visible.
/// </summary>
public sealed record ArchitectureProjection(
    IReadOnlyList<Owner> Owners,
    IReadOnlyList<OwnerLink> Links,
    IReadOnlyList<ArchitectureEdge> Unattributed,
    string? Expanded,
    IReadOnlyList<ProjectNode> ExpandedProjects,
    IReadOnlyList<ArchitectureEdge> ExpandedEdges);

/// <summary>Groups a snapshot by declared owner. It reports what was declared and observed and never judges an edge.</summary>
public static class ArchitectureMapper
{
    public static ArchitectureProjection Project(ArchitectureSnapshot snapshot, string? expanded = null)
    {
        var known = snapshot.Owners.Select(owner => owner.Id).ToHashSet(StringComparer.Ordinal);
        var attributed = snapshot.Edges.Where(edge => edge.FromOwner is not null && edge.ToOwner is not null && known.Contains(edge.FromOwner) && known.Contains(edge.ToOwner)).ToList();
        var links = attributed
            .Where(edge => edge.FromOwner != edge.ToOwner)
            .GroupBy(edge => (edge.FromOwner!, edge.ToOwner!))
            .OrderBy(group => group.Key.Item1, StringComparer.Ordinal).ThenBy(group => group.Key.Item2, StringComparer.Ordinal)
            .Select(group => new OwnerLink(group.Key.Item1, group.Key.Item2, group.ToList()))
            .ToList();
        var unattributed = snapshot.Edges.Except(attributed).ToList();

        var owner = expanded is not null && known.Contains(expanded) ? expanded : null;
        var projects = owner is null ? [] : snapshot.Projects.Where(project => project.Owner == owner).ToList();
        var edges = owner is null ? [] : snapshot.Edges.Where(edge => edge.FromOwner == owner || edge.ToOwner == owner).ToList();
        return new ArchitectureProjection(snapshot.Owners, links, unattributed, owner, projects, edges);
    }
}

/// <summary>Whether a report and a snapshot describe the same inputs, and which findings point at which edges.</summary>
public sealed record ViolationLinks(bool SameInputs, IReadOnlyDictionary<ArchitectureEdge, IReadOnlyList<ReportFinding>> ByEdge)
{
    public static ViolationLinks None { get; } = new(false, new Dictionary<ArchitectureEdge, IReadOnlyList<ReportFinding>>());
}

/// <summary>
/// Links a finding to an edge only when the report was produced from the snapshot's exact inputs and the finding's own
/// evidence names that edge. A report from other inputs is stale for the map and links nothing.
/// </summary>
public static class ViolationLinker
{
    public static ViolationLinks Link(ArchitectureSnapshot snapshot, ValidationReport? report)
    {
        if (report is null || report.PolicyDigest != snapshot.Inputs.PolicyDigest || report.ObservedDigest != snapshot.Inputs.ObservedDigest)
        {
            return ViolationLinks.None;
        }

        var links = new Dictionary<ArchitectureEdge, List<ReportFinding>>();
        foreach (var finding in report.Findings.Where(f => f.Status is FindingStatus.Fail or FindingStatus.ReviewRequired or FindingStatus.Waived or FindingStatus.Reviewed))
        {
            using var document = Parse(finding.Evidence);
            if (document is null) continue;
            var evidence = document.RootElement;
            var sourcePath = Text(evidence, "sourcePath") ?? (Text(evidence, "sourceNamespace") is not null ? finding.Scope : null);
            var sourceNamespace = Text(evidence, "sourceNamespace");
            var targetNamespace = Text(evidence, "targetNamespace");
            var from = Text(evidence, "from");
            var to = Text(evidence, "to");

            foreach (var edge in snapshot.Edges)
            {
                var named = edge.Level == "source"
                    ? sourceNamespace == edge.From && targetNamespace == edge.To && sourcePath == edge.SourcePath
                    : from == edge.From && to == edge.To;
                if (!named) continue;
                if (!links.TryGetValue(edge, out var list)) links[edge] = list = [];
                list.Add(finding);
            }
        }
        return new ViolationLinks(true, links.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<ReportFinding>)pair.Value));
    }

    private static JsonDocument? Parse(string json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
