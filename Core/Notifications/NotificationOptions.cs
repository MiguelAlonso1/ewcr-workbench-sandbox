using System.Text.Json;
using System.Text.Json.Nodes;

namespace Workbench;

public sealed record NotificationOptions
{
    public bool Enabled { get; set; } = true;
    public bool PreviewBeforeSending { get; set; } = true;
    /// <summary>Use {id} for the EWCR number. Placeholder host until the real ACRS web address is configured.</summary>
    public string AcrsUrlTemplate { get; set; } = "";
    public string WorkbenchUrlTemplate { get; set; } = "";
    public string SampleRepositoryUrl { get; set; } = "https://github.com/MiguelAlonso1/ewcr-workbench-sandbox";

    public static string DefaultPath => Path.Combine(DataFolder.Root, "notifications.json");

    public static NotificationOptions Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<NotificationOptions>(File.ReadAllText(path)) is { } value) return value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    /// <summary>
    /// Writes the options atomically (temp file, then move), keeping any other properties already in the file.
    /// If the existing file is not valid JSON it is copied to "name.invalid" before being replaced, never lost silently.
    /// </summary>
    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var root = ReadExisting(path);
        foreach (var (name, value) in (JsonObject)JsonSerializer.SerializeToNode(this)!) root[name] = value?.DeepClone();
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static JsonObject ReadExisting(string path)
    {
        if (!File.Exists(path)) return new();
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject existing) return existing;
        }
        catch (JsonException) { }
        File.Copy(path, path + ".invalid", true);
        return new();
    }

    /// <summary>Null when the template is acceptable. Empty means the link is left out of emails.</summary>
    public static string? ValidateUrlTemplate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        template = template.Trim();
        if (!template.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "Must start with https://";
        if (!template.Contains("{id}", StringComparison.Ordinal)) return "Must contain {id}, which is replaced by the EWCR number";
        var authority = template[8..].Split('/', '?', '#')[0];
        if (authority.Contains("{id}", StringComparison.Ordinal)) return "{id} belongs in the path or query, not the server name";
        if (!Uri.TryCreate(template.Replace("{id}", "90001"), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host))
            return "Must be a complete web address, such as https://server/ewcr/{id}";
        return null;
    }
}

/// <summary>Shared, persisted holder so every component sees the same switches.</summary>
public sealed class NotificationSettingsStore(string? path = null)
{
    public NotificationOptions Current { get; private set; } = NotificationOptions.Load(path);
    public event Action? Changed;
    public void Update(Action<NotificationOptions> change)
    {
        change(Current);
        Current.Save(path);
        Changed?.Invoke();
    }
}
