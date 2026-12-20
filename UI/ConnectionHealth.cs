namespace Workbench;

/// <summary>What the UI knows about the LocalDB instance behind the current connection. Core's resolver backs this later; Desktop adds the stale-copy path.</summary>
public interface IConnectionHealth
{
    /// <summary>Last status the resolver produced, if any.</summary>
    LocalDbStatus? LocalDb { get; }
    /// <summary>Asks for a fresh status (never stops or changes the instance). Null when nothing can be checked.</summary>
    Task<LocalDbStatus?> CheckAsync(CancellationToken token);
    /// <summary>Folder or file where an earlier package kept a private copy of LocalDB settings, when one was found. The Workbench never deletes it.</summary>
    string? StaleCopyPath => null;
}

/// <summary>Default when nothing is registered: no status, nothing to check.</summary>
public sealed class NoConnectionHealth : IConnectionHealth
{
    public LocalDbStatus? LocalDb => null;
    public Task<LocalDbStatus?> CheckAsync(CancellationToken token) => Task.FromResult<LocalDbStatus?>(null);
}

public static class LocalDbServer
{
    /// <summary>Instance name for "(localdb)\NAME" (also "(LocalDB)\NAME" with spaces), else null.</summary>
    public static string? Instance(string? server)
    {
        var s = (server ?? "").Trim();
        const string prefix = @"(localdb)\";
        return s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && s.Length > prefix.Length ? s[prefix.Length..].Trim() : null;
    }
}

/// <summary>Backed by the Core LocalDB resolver (<see cref="SqlConnector.LocalDb"/>). Checking only runs "info" (and "start" for a
/// stopped instance), exactly what a connection would do; it never stops, deletes or creates anything.</summary>
public sealed class ResolverConnectionHealth(Func<string?>? staleCopy = null) : IConnectionHealth
{
    /// <summary>The automatic instance the sandbox uses when nothing has been resolved yet.</summary>
    public const string DefaultInstance = "MSSQLLocalDB";

    public LocalDbStatus? LocalDb => SqlConnector.LocalDb?.Last;

    public async Task<LocalDbStatus?> CheckAsync(CancellationToken token) =>
        SqlConnector.LocalDb is { } resolver ? await resolver.ResolveAsync(resolver.Last?.Instance ?? DefaultInstance, token) : null;

    public string? StaleCopyPath => staleCopy?.Invoke();
}
