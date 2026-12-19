using System.Text;

namespace Workbench;

/// <summary>Links shown in an email. ACRS and Workbench links appear only when an https template is configured.</summary>
public record EmailLinks(string? AcrsUrl, string? WorkbenchUrl, string? RepositoryUrl)
{
    public static EmailLinks For(int reqId, NotificationOptions settings, string? repositoryUrl) => new(
        Expand(settings.AcrsUrlTemplate, reqId), Expand(settings.WorkbenchUrlTemplate, reqId),
        string.IsNullOrWhiteSpace(repositoryUrl) ? null : repositoryUrl);

    private static string? Expand(string? template, int reqId) =>
        !string.IsNullOrWhiteSpace(template) && template.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? template.Replace("{id}", reqId.ToString()) : null;
}

public static class NotificationText
{
    public static string KindLabel(NotificationKind kind) => kind switch
    {
        NotificationKind.NewlyAssigned => "Assigned to you",
        NotificationKind.Unassigned => "Unassigned",
        NotificationKind.Returned => "Returned",
        NotificationKind.ReadyForPeerReview => "Ready for peer review",
        NotificationKind.DueDateChanged => "Date changed",
        NotificationKind.StatusChanged => "Status changed",
        _ => "Deleted"
    };

    public static string KindIcon(NotificationKind kind) => kind switch
    {
        NotificationKind.NewlyAssigned => "📋",
        NotificationKind.Unassigned => "🚫",
        NotificationKind.Returned => "↩️",
        NotificationKind.ReadyForPeerReview => "🔍",
        NotificationKind.DueDateChanged => "📅",
        NotificationKind.StatusChanged => "🔁",
        _ => "🗑️"
    };

    public static string Footer(Notification n) => n.Kind == NotificationKind.Deleted || n.Kind == NotificationKind.Unassigned
        ? $"You receive this because you were {(n.Role == "" ? "assigned" : n.Role)} on EWCR {n.ReqId}."
        : $"You receive this because you are {(n.Role == "" ? "assigned" : n.Role)} on EWCR {n.ReqId}.";

    public static string Plain(Notification n, EmailLinks links)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{KindLabel(n.Kind).ToUpperInvariant()} - EWCR {n.ReqId}: {n.Title}").AppendLine();
        sb.AppendLine(n.Headline).AppendLine();
        foreach (var fact in n.Facts) sb.AppendLine($"{fact.Label}: {fact.Value}");
        sb.AppendLine();
        if (links.WorkbenchUrl is not null) sb.AppendLine($"Open in Workbench: {links.WorkbenchUrl}");
        if (links.AcrsUrl is not null) sb.AppendLine($"Open in ACRS: {links.AcrsUrl}");
        if (links.RepositoryUrl is not null) sb.AppendLine($"Commits and pull requests: {links.RepositoryUrl}");
        sb.AppendLine().AppendLine("--").AppendLine(Footer(n));
        sb.AppendLine("Sent from the EWCR Developer Workbench.");
        return sb.ToString();
    }
}
