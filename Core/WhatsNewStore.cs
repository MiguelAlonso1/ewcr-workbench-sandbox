using System.Text.Json;

namespace Workbench;

/// <summary>Remembers the version whose notes the user has already been shown, in <c>whatsnew.json</c> in the data folder.</summary>
public sealed class WhatsNewStore
{
    private readonly string path;

    public WhatsNewStore(string? folder = null) => path = Path.Combine(folder ?? DataFolder.Root, "whatsnew.json");

    public string? LastSeen()
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("lastSeenVersion", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Atomic: writes a temporary file, then replaces the real one. Failure is swallowed (the dialog may then show again).</summary>
    public void Save(string version)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { lastSeenVersion = version }));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What to show at start-up, and records the current version. First run only records (nothing to compare with, and a
    /// new user has no "before"); a downgrade records without showing.</summary>
    public IReadOnlyList<ReleaseVersion> TakeUnseen(string currentVersion, IReadOnlyList<ReleaseVersion>? all = null)
    {
        var last = LastSeen();
        var unseen = ReleaseNotes.Between(all ?? ReleaseNotes.All, last, currentVersion);
        if (ReleaseNotes.TryVersion(currentVersion, out _) && !string.Equals(last, currentVersion, StringComparison.Ordinal)) Save(currentVersion);
        return unseen;
    }
}
