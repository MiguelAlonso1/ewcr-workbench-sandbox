namespace Workbench;

/// <summary>Maps a completed request write onto the notification pipeline's input contract.</summary>
public static class WriteNotifications
{
    public static RequestChange ToChange(WriteResult result, string actorName) =>
        new(Snapshot(result.ReqId, result.Before), Snapshot(result.ReqId, result.After), result.Login, actorName,
            result.AtUtc == default ? DateTime.UtcNow : result.AtUtc);

    private static RequestSnapshot? Snapshot(int reqId, RequestDraft? draft) => draft is null ? null :
        new(reqId, draft.SimpleDesc, draft.System, draft.Status, draft.Environment, draft.TargetDate,
            (draft.Assignments ?? []).Select(a => new AssignmentSnapshot(a.UserName, a.Role, a.DueDate, a.Current)).ToList());

    public static string? RepositoryUrl(Connections connections) => connections.Mode == "Sample"
        ? $"https://github.com/{Evidence.SampleRepository}"
        : connections.Repository.Length > 0 ? $"https://github.com/{connections.Repository}" : null;

    /// <summary>SQL modes read recipient addresses at send time; Sample files already carry them.</summary>
    public static RecipientRows? RecipientLookup(Connections connections) => connections.Mode is "Sandbox" or "Live"
        ? (names, token) => SqlSources.ReadRecipientsAsync(
            new SqlSourceOptions(connections.AcrsServer, connections.AcrsDatabase, connections.Mode == "Sandbox"), names, token)
        : null;
}
