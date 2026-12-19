using System.Globalization;

namespace Workbench;

public enum NotificationKind { NewlyAssigned, Unassigned, Returned, ReadyForPeerReview, DueDateChanged, StatusChanged, Deleted }

public record Fact(string Label, string Value, string Icon);

/// <summary>One email for one person about one change. AlsoKinds holds the other reasons merged into the same email.</summary>
public record Notification(NotificationKind Kind, string RecipientUserName, int ReqId, string Subject,
    IReadOnlyList<Fact> Facts, IReadOnlyList<NotificationKind> AlsoKinds, string Title, string System,
    string Role, string ActorName, DateTime Utc, string? StatusFrom, string? StatusTo, string Headline);

public static class NotificationPlanner
{
    public const string ReviewStatus = "Pending Programming Peer Review";
    public const string PeerReviewerRole = "Programmer Peer Reviewer";
    public const string ProgrammerRole = "Programmer";

    private static readonly NotificationKind[] Priority =
    [
        NotificationKind.Deleted, NotificationKind.NewlyAssigned, NotificationKind.Unassigned, NotificationKind.ReadyForPeerReview,
        NotificationKind.Returned, NotificationKind.DueDateChanged, NotificationKind.StatusChanged
    ];

    private sealed class Draft(string user)
    {
        public string User { get; } = user;
        public List<NotificationKind> Kinds { get; } = [];
        public List<string> Lines { get; } = [];
        public string Role = "";
        public void Add(NotificationKind kind, string line, string? role = null)
        {
            if (!Kinds.Contains(kind)) Kinds.Add(kind);
            if (!Lines.Contains(line)) Lines.Add(line);
            if (Role == "" && role is not null) Role = role;
        }
    }

    public static IReadOnlyList<Notification> Plan(RequestChange change, StatusOrder? order = null)
    {
        order ??= StatusOrder.Default;
        var reference = change.After ?? change.Before;
        if (reference is null) return [];
        var drafts = new Dictionary<string, Draft>(StringComparer.OrdinalIgnoreCase);
        Draft For(string user) => drafts.TryGetValue(user, out var draft) ? draft : drafts[user] = new Draft(user);
        var before = Current(change.Before);
        var after = Current(change.After);

        if (change.After is null)
        {
            foreach (var a in before) For(a.UserName).Add(NotificationKind.Deleted, $"EWCR {reference.ReqId} was deleted.", a.Role);
        }
        else
        {
            AssignmentChanges(before, after, For);
            if (change.Before is not null)
            {
                StatusChanges(change, order, after, For);
                DateChanges(change, before, after, For);
            }
        }

        var result = new List<Notification>();
        foreach (var draft in drafts.Values)
        {
            if (Same(draft.User, change.ActorName)) continue;
            var kind = Priority.First(draft.Kinds.Contains);
            var also = Priority.Where(k => k != kind && draft.Kinds.Contains(k)).ToArray();
            var role = draft.Role != "" ? draft.Role : after.Concat(before).FirstOrDefault(a => Same(a.UserName, draft.User))?.Role ?? "";
            var from = change.Before?.Status; var to = change.After?.Status;
            var shownFrom = from is not null && to is not null && from != to ? from : null;
            result.Add(new Notification(kind, draft.User, reference.ReqId, Subject(kind, reference, to),
                Facts(change, reference, role, shownFrom, to, after.FirstOrDefault(a => Same(a.UserName, draft.User) && a.Role == role)),
                also, reference.Title, reference.System, role, change.ActorName, change.Utc, shownFrom, to,
                string.Join(" ", draft.Lines)));
        }
        return result.OrderBy(n => n.RecipientUserName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void AssignmentChanges(List<AssignmentSnapshot> before, List<AssignmentSnapshot> after, Func<string, Draft> draft)
    {
        foreach (var gained in after.Where(a => !before.Any(b => Same(b.UserName, a.UserName) && b.Role == a.Role)))
            draft(gained.UserName).Add(NotificationKind.NewlyAssigned, $"You were assigned as {gained.Role}.", gained.Role);
        foreach (var lost in before.Where(b => !after.Any(a => Same(b.UserName, a.UserName) && b.Role == a.Role)))
        {
            var successor = after.FirstOrDefault(a => a.Role == lost.Role && !before.Any(b => Same(b.UserName, a.UserName) && b.Role == a.Role));
            draft(lost.UserName).Add(NotificationKind.Unassigned, successor is null
                ? $"You are no longer {lost.Role}."
                : $"You are no longer {lost.Role}; it was reassigned to {successor.UserName}.", lost.Role);
        }
    }

    private static void StatusChanges(RequestChange change, StatusOrder order, List<AssignmentSnapshot> after, Func<string, Draft> draft)
    {
        var from = change.Before!.Status; var to = change.After!.Status;
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to) || from == to) return;
        var system = change.After.System;
        var oldOrder = order.Of(system, from); var newOrder = order.Of(system, to);
        var backward = oldOrder is not null && newOrder is not null && newOrder < oldOrder;
        if (to == ReviewStatus)
        {
            foreach (var reviewer in after.Where(a => a.Role == PeerReviewerRole))
                draft(reviewer.UserName).Add(NotificationKind.ReadyForPeerReview, $"EWCR {change.After.ReqId} is ready for your peer review.", reviewer.Role);
            return;
        }
        var programmers = after.Where(a => a.Role == ProgrammerRole).ToArray();
        if (backward)
        {
            var line = from == ReviewStatus
                ? $"Peer review sent EWCR {change.After.ReqId} back: {from} → {to}."
                : $"EWCR {change.After.ReqId} was returned: {from} → {to}.";
            foreach (var p in programmers) draft(p.UserName).Add(NotificationKind.Returned, line, p.Role);
            if (from == ReviewStatus)
                foreach (var r in after.Where(a => a.Role == PeerReviewerRole))
                    draft(r.UserName).Add(NotificationKind.StatusChanged, $"Status changed: {from} → {to}.", r.Role);
        }
        else
            foreach (var p in programmers) draft(p.UserName).Add(NotificationKind.StatusChanged, $"Status changed: {from} → {to}.", p.Role);
    }

    private static void DateChanges(RequestChange change, List<AssignmentSnapshot> before, List<AssignmentSnapshot> after, Func<string, Draft> draft)
    {
        var targetChanged = change.Before!.TargetDate?.Date != change.After!.TargetDate?.Date;
        foreach (var a in after)
        {
            var old = before.FirstOrDefault(b => Same(b.UserName, a.UserName) && b.Role == a.Role);
            if (old is null) continue;
            if (old.DueDate?.Date != a.DueDate?.Date)
                draft(a.UserName).Add(NotificationKind.DueDateChanged, $"Your due date changed: {Date(old.DueDate)} → {Date(a.DueDate)}.", a.Role);
            else if (targetChanged)
                draft(a.UserName).Add(NotificationKind.DueDateChanged, $"The target date changed: {Date(change.Before.TargetDate)} → {Date(change.After.TargetDate)}.", a.Role);
        }
    }

    private static List<AssignmentSnapshot> Current(RequestSnapshot? snapshot) =>
        snapshot?.Assignments.Where(a => a.Current && !string.IsNullOrWhiteSpace(a.UserName)).ToList() ?? [];

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static string Date(DateTime? value) => value?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "not set";

    private static string Subject(NotificationKind kind, RequestSnapshot r, string? to) => kind switch
    {
        NotificationKind.NewlyAssigned => $"EWCR {r.ReqId} assigned to you: {r.Title}",
        NotificationKind.Unassigned => $"EWCR {r.ReqId} no longer assigned to you: {r.Title}",
        NotificationKind.Returned => $"EWCR {r.ReqId} returned to {to}: {r.Title}",
        NotificationKind.ReadyForPeerReview => $"EWCR {r.ReqId} ready for peer review: {r.Title}",
        NotificationKind.DueDateChanged => $"EWCR {r.ReqId} date changed: {r.Title}",
        NotificationKind.StatusChanged => $"EWCR {r.ReqId} is now {to}: {r.Title}",
        _ => $"EWCR {r.ReqId} was deleted: {r.Title}"
    };

    private static IReadOnlyList<Fact> Facts(RequestChange change, RequestSnapshot r, string role, string? from, string? to, AssignmentSnapshot? mine)
    {
        var facts = new List<Fact> { new("System", r.System, "🖥️") };
        if (r.Status != "")
            facts.Add(new("Status", from is not null && to is not null ? $"{from} → {to}" : r.Status, "🔁"));
        if (role != "") facts.Add(new("Your role", role, "👤"));
        if (mine?.DueDate is not null) facts.Add(new("Your due date", Date(mine.DueDate), "📅"));
        if (r.TargetDate is not null) facts.Add(new("Target date", Date(r.TargetDate), "🎯"));
        if (r.Environment != "") facts.Add(new("Environment", r.Environment, "🌐"));
        facts.Add(new("Changed by", change.ActorName, "✍️"));
        facts.Add(new("When", change.Utc.ToUniversalTime().ToString("d MMM yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture), "🕒"));
        return facts;
    }
}
