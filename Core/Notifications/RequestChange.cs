namespace Workbench;

public record AssignmentSnapshot(string UserName, string Role, DateTime? DueDate, bool Current);

public record RequestSnapshot(int ReqId, string Title, string System, string Status, string Environment,
    DateTime? TargetDate, IReadOnlyList<AssignmentSnapshot> Assignments);

/// <summary>Before is null for a create, After is null for a delete.</summary>
public record RequestChange(RequestSnapshot? Before, RequestSnapshot? After, string ActorLogin, string ActorName, DateTime Utc);
