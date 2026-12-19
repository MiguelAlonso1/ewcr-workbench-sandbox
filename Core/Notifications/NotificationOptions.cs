using System.Text.Json;

namespace Workbench;

public sealed record NotificationOptions
{
    public bool Enabled { get; set; } = true;
    public bool PreviewBeforeSending { get; set; } = true;
    /// <summary>Use {id} for the EWCR number. Placeholder host until the real ACRS web address is configured.</summary>
    public string AcrsUrlTemplate { get; set; } = "https://acrs.example.invalid/ewcr/{id}";
    public string WorkbenchUrlTemplate { get; set; } = "https://workbench.example.invalid/ewcr/{id}";
    public string SampleRepositoryUrl { get; set; } = "https://github.com/MiguelAlonso1/ewcr-workbench-sandbox";

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EWCR", "notifications.json");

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

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(temp, JsonSerializer.Serialize(this)); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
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
