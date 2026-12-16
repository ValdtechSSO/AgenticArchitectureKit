namespace AakStudio.Reports.Features.ReportBrowsing;

/// <summary>What the user asked to see: one status, only unresolved findings, or everything, narrowed by text.</summary>
public sealed record FindingFilter(string? Status = null, bool UnresolvedOnly = false, string Text = "")
{
    public static FindingFilter Everything { get; } = new();

    public IReadOnlyList<ReportFinding> Apply(IReadOnlyList<ReportFinding> findings)
    {
        var text = Text.Trim();
        var result = new List<ReportFinding>();
        foreach (var finding in findings)
        {
            if (Status is not null && finding.Status != Status) continue;
            if (UnresolvedOnly && !FindingStatus.IsUnresolved(finding.Status)) continue;
            if (text.Length > 0 && !Matches(finding, text)) continue;
            result.Add(finding);
        }
        return result;
    }

    private static bool Matches(ReportFinding finding, string text) =>
        finding.Rule.Contains(text, StringComparison.OrdinalIgnoreCase)
        || finding.Scope.Contains(text, StringComparison.OrdinalIgnoreCase)
        || finding.Message.Contains(text, StringComparison.OrdinalIgnoreCase);
}
