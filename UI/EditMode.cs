using System.Text.Json;

namespace Workbench;

/// <summary>
/// The Editing switch and the writer behind it. Register as AddScoped (one per app/circuit). The owner calls <see cref="Use"/>
/// whenever the active connection changes. Default is OFF; a Live connection is always OFF after an app start.
/// </summary>
public sealed class EditMode
{
    private sealed record Saved(bool Enabled, string Mode);

    private readonly string path;
    private bool enabled;
    private readonly bool restorable;

    public EditMode() : this(Path.Combine(WriteContext.DefaultFolder, "editing.json")) { }

    public EditMode(string settingsPath)
    {
        path = settingsPath;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is { } saved)
            {
                restorable = saved is { Enabled: true } && saved.Mode != "Live";
                enabled = restorable;
                Mode = saved.Mode;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
    }

    public string Mode { get; private set; } = "Sample";
    public string Target { get; private set; } = "";
    public IRequestWriter? Writer { get; private set; }
    public bool IsLive => Mode == "Live";
    public bool IsAvailable => Writer is not null;
    public bool IsEnabled => enabled && Writer is not null;

    /// <summary>Raised when the switch or the connection changes.</summary>
    public event Action? Changed;
    /// <summary>Raised after a successful create, update or delete so the app can reload its data.</summary>
    public event Action<WriteResult>? Written;

    public void Use(Connections connections, string fixtureRoot, string login, string userName)
    {
        bool modeChanged = connections.Mode != Mode;
        Mode = connections.Mode;
        var audit = WriteContext.DefaultAuditPath;
        switch (connections.Mode)
        {
            case "Sample":
                Target = "Sample data";
                Writer = new SampleRequestWriter(fixtureRoot, new("Sample", "", "", login, userName, audit));
                break;
            case "Sandbox" or "Live":
                var options = new SqlSourceOptions(connections.AcrsServer, connections.AcrsDatabase);
                if (connections.Mode == "Sandbox" && !SqlSources.IsSandbox(options, "Acrs"))
                {
                    Writer = null; Target = "";
                    break;
                }
                Target = $"{connections.AcrsServer} / {connections.AcrsDatabase}";
                Writer = new SqlRequestWriter(new(connections.AcrsServer, connections.AcrsDatabase, connections.Mode,
                        connections.Mode == "Sandbox"),
                    new(connections.Mode, connections.AcrsServer, connections.AcrsDatabase, login, userName, audit));
                break;
            default:
                Writer = null; Target = "";
                break;
        }
        if (IsLive && (modeChanged || !restorable)) enabled = false;
        Save();
        Changed?.Invoke();
    }

    public void Set(bool value)
    {
        if (enabled == value) return;
        enabled = value;
        Save();
        Changed?.Invoke();
    }

    public void NotifyWritten(WriteResult result) => Written?.Invoke(result);

    private void Save()
    {
        try { Account.SaveFile(path, new Saved(enabled, Mode)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
