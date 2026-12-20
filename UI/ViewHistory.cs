using System.Text.Json;

namespace Workbench;

/// <summary>
/// Requests this user opened in the Workbench, kept on this computer (%LOCALAPPDATA%\EWCR\recent.json).
/// The Workbench does not write to ACRS, so ACRS's own Recently Viewed (tblUserMRV) never learns about these;
/// the Recently viewed page shows both, newest first. One list per ACRS user name, at most <see cref="Limit"/> entries.
/// </summary>
public sealed class ViewHistory
{
    public const int Limit = 50;
    private readonly string path;
    private Dictionary<string, List<Entry>> users;

    public sealed record Entry(int Id, DateTime ViewedUtc);

    public ViewHistory(string? folder = null)
    {
        path = Path.Combine(folder ?? Account.Folder, "recent.json");
        users = Read(path);
    }

    public IReadOnlyList<Entry> For(string user) =>
        users.TryGetValue(Key(user), out var list) ? list : [];

    public void Record(string user, int id, DateTime? utc = null)
    {
        var key = Key(user);
        if (!users.TryGetValue(key, out var list)) users[key] = list = [];
        list.RemoveAll(entry => entry.Id == id);
        list.Insert(0, new Entry(id, utc ?? DateTime.UtcNow));
        if (list.Count > Limit) list.RemoveRange(Limit, list.Count - Limit);
        try { Account.SaveFile(path, users, Path.GetDirectoryName(path)!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>ACRS rows and Workbench views together: one row per request at its latest view, newest first.</summary>
    public static IReadOnlyList<ViewedRequest> Merge(IEnumerable<ViewedRequest> acrs, IEnumerable<Entry> local, IEnumerable<Request> all)
    {
        var byId = all.GroupBy(request => request.Id).ToDictionary(group => group.Key, group => group.First());
        return acrs.Concat(local.Where(entry => byId.ContainsKey(entry.Id)).Select(entry => new ViewedRequest(byId[entry.Id], entry.ViewedUtc)))
            .GroupBy(viewed => viewed.Request.Id)
            .Select(group => group.MaxBy(viewed => viewed.ViewedUtc)!)
            .OrderByDescending(viewed => viewed.ViewedUtc).ThenBy(viewed => viewed.Request.Id)
            .ToArray();
    }

    private static string Key(string user) => user.Trim().ToLowerInvariant();

    private static Dictionary<string, List<Entry>> Read(string file)
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Dictionary<string, List<Entry>>>(File.ReadAllText(file)) is { } stored)
                return stored.Where(pair => pair.Value is not null)
                    .ToDictionary(pair => pair.Key, pair => pair.Value.Where(entry => entry is not null).Take(Limit).ToList());
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return [];
    }
}
