using System.Text.RegularExpressions;

namespace Workbench;

/// <summary>Bounded retry shape shared by the LocalDB resolver and the connection retry loop.</summary>
public sealed record RetryPolicy(int MaxAttempts = 4, TimeSpan? BaseDelay = null, TimeSpan? MaxDelay = null)
{
    public TimeSpan Base => BaseDelay ?? TimeSpan.FromMilliseconds(500);
    public TimeSpan Max => MaxDelay ?? TimeSpan.FromSeconds(4);

    /// <summary>Exponential backoff (base * 2^(attempt-1)) with up to 20% jitter, never above <see cref="Max"/>.</summary>
    public TimeSpan DelayFor(int attempt, Func<double>? jitter = null)
    {
        double ms = Base.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1));
        ms *= 1 + 0.2 * (jitter?.Invoke() ?? Random.Shared.NextDouble());
        return TimeSpan.FromMilliseconds(Math.Min(ms, Max.TotalMilliseconds));
    }
}

public sealed class LocalDbResolverOptions
{
    public RetryPolicy Retry { get; init; } = new();
    /// <summary>Waits between attempts. Tests inject a recorder.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = (span, token) => Task.Delay(span, token);
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;
    /// <summary>True when the tool runs outside the MSIX container (Desktop sets this).</summary>
    public bool OutsidePackage { get; init; }
    /// <summary>How long to wait for another process that is starting the same instance.</summary>
    public TimeSpan MutexTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Tests turn the cross-process mutex off.</summary>
    public bool UseCrossProcessMutex { get; init; } = true;
}

/// <summary>Thrown by <see cref="SqlConnector"/> when a LocalDB instance cannot be resolved to a pipe. Carries the status for Diagnostics.</summary>
public sealed class LocalDbUnavailableException(LocalDbStatus status)
    : InvalidOperationException(status.Problem ?? "LocalDB instance is unavailable.")
{
    public LocalDbStatus Status { get; } = status;
}

/// <summary>
/// Finds the current named pipe of an existing LocalDB instance through <see cref="ILocalDbTool"/>, starting the instance when it
/// is stopped. Only "info" and "start" are ever run. A missing instance is never created.
/// </summary>
public sealed class LocalDbResolver
{
    private static readonly Regex PipeRegex = new(@"np:\\\\\.\\pipe\\LOCALDB#[0-9A-F]+\\tsql\\query",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex VersionRegex = new(@"\b\d+\.\d+\.\d+\.\d+\b", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex InstanceRegex = new(@"\A\(localdb\)\\(?<name>[^\\\s]+)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly ILocalDbTool tool;
    private readonly LocalDbResolverOptions options;
    private readonly object gate = new();
    private readonly Dictionary<string, Task<LocalDbStatus>> inFlight = new(StringComparer.OrdinalIgnoreCase);
    private LocalDbStatus? last;

    public LocalDbResolver(ILocalDbTool tool, LocalDbResolverOptions? options = null)
    {
        this.tool = tool;
        this.options = options ?? new();
    }

    /// <summary>The most recent status of any instance, for Diagnostics.</summary>
    public LocalDbStatus? Last { get { lock (gate) return last; } }

    /// <summary>Raised after every resolve with the new status.</summary>
    public event Action<LocalDbStatus>? StatusChanged;

    public static bool IsLocalDb(string server, out string instance)
    {
        instance = "";
        if (string.IsNullOrWhiteSpace(server)) return false;
        var m = InstanceRegex.Match(server.Trim());
        if (!m.Success) return false;
        instance = m.Groups["name"].Value;
        return true;
    }

    public Task<LocalDbStatus> ResolveAsync(string instance, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        token.ThrowIfCancellationRequested();
        Task<LocalDbStatus> shared;
        lock (gate)
        {
            // A finished task is never reused: its removal below runs asynchronously, and a caller that resolves
            // again right after (Retry) must read the pipe afresh.
            if (!inFlight.TryGetValue(instance, out shared!) || shared.IsCompleted)
            {
                // The shared work is not tied to one caller's token: each caller stops waiting on its own token.
                shared = Task.Run(() => ResolveCoreAsync(instance));
                inFlight[instance] = shared;
                var mine = shared;
                _ = mine.ContinueWith(_ => { lock (gate) if (inFlight.TryGetValue(instance, out var current) && current == mine) inFlight.Remove(instance); }, TaskScheduler.Default);
            }
        }
        return shared.WaitAsync(token);
    }

    private async Task<LocalDbStatus> ResolveCoreAsync(string instance)
    {
        var token = CancellationToken.None;
        var status = await AttemptsAsync(instance, token);
        lock (gate) last = status;
        StatusChanged?.Invoke(status);
        return status;
    }

    private async Task<LocalDbStatus> AttemptsAsync(string instance, CancellationToken token)
    {
        if (!tool.Available) return ToolMissing(instance);
        int max = Math.Max(1, options.Retry.MaxAttempts);
        string failure = "";
        int attempt = 0;
        while (true)
        {
            attempt++;
            var info = await InfoAsync(instance, token);
            if (info.State is LocalDbState.Running or LocalDbState.Missing or LocalDbState.ToolMissing)
                return Build(instance, info, attempt);
            if (info.State == LocalDbState.Stopped)
            {
                var started = await StartSectionAsync(instance, token);
                if (started.State is LocalDbState.Running or LocalDbState.Missing or LocalDbState.ToolMissing)
                    return Build(instance, started, attempt);
                failure = started.Failure ?? "the instance did not report a pipe after start";
            }
            else failure = info.Failure ?? "info failed";
            if (attempt >= max) break;
            await options.Delay(options.Retry.DelayFor(attempt), token);
        }
        return Failed(instance, attempt, failure);
    }

    private sealed record Probe(LocalDbState State, string? Pipe, string? Version, string? Failure);

    private async Task<Probe> InfoAsync(string instance, CancellationToken token)
    {
        LocalDbToolResult r;
        try { r = await tool.RunAsync(["info", instance], token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            return new(LocalDbState.ToolMissing, null, null, ex.Message);
        }
        var text = (r.Output ?? "") + "\n" + (r.Error ?? "");
        var pipe = PipeRegex.Match(text);
        var version = VersionRegex.Match(r.Output ?? "");
        if (pipe.Success) return new(LocalDbState.Running, pipe.Value, version.Success ? version.Value : null, null);
        if (r.ExitCode == 0) return new(LocalDbState.Stopped, null, version.Success ? version.Value : null, null);
        if (DoesNotExist(text)) return new(LocalDbState.Missing, null, null, FirstLine(r));
        return new(LocalDbState.Failed, null, null, $"info exited with code {r.ExitCode}: {FirstLine(r)}");
    }

    private static bool DoesNotExist(string text) =>
        text.Contains("does not exist", StringComparison.OrdinalIgnoreCase)
        || text.Contains("0x89c50107", StringComparison.OrdinalIgnoreCase)
        || text.Contains("89C50107", StringComparison.OrdinalIgnoreCase)
        || text.Contains("-1983577849", StringComparison.Ordinal);

    private static string FirstLine(LocalDbToolResult r)
    {
        var text = string.IsNullOrWhiteSpace(r.Error) ? r.Output : r.Error;
        var line = (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "no output";
        return line.Length > 200 ? line[..200] : line;
    }

    // Starting is serialized across processes (a second start while the first is in progress is what raises error 575).
    private Task<Probe> StartSectionAsync(string instance, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() || !options.UseCrossProcessMutex) return StartCoreAsync(instance, token);
        var timeout = options.MutexTimeout;
        // A Mutex is thread-affine: acquire, work and release on one dedicated thread.
        var tcs = new TaskCompletionSource<Probe>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var mutex = new Mutex(false, @"Local\EwcrWorkbench.LocalDb." + instance);
                bool held = false;
                try
                {
                    try { held = mutex.WaitOne(timeout); }
                    catch (AbandonedMutexException) { held = true; }
                    // If the wait timed out, carry on: the info check inside still prevents a blind second start when it is already up.
                    tcs.SetResult(StartCoreAsync(instance, token).GetAwaiter().GetResult());
                }
                finally { if (held) mutex.ReleaseMutex(); }
            }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }) { IsBackground = true, Name = "LocalDB start" };
        thread.Start();
        return tcs.Task;
    }

    private async Task<Probe> StartCoreAsync(string instance, CancellationToken token)
    {
        // Another process may have started it while this one waited.
        var again = await InfoAsync(instance, token);
        if (again.State != LocalDbState.Stopped) return again;
        LocalDbToolResult start;
        try { start = await tool.RunAsync(["start", instance], token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            return new(LocalDbState.ToolMissing, null, null, ex.Message);
        }
        if (start.ExitCode != 0)
            return new(LocalDbState.Failed, null, null, $"start exited with code {start.ExitCode}: {FirstLine(start)}");
        var after = await InfoAsync(instance, token);
        return after.State == LocalDbState.Running ? after
            : new(LocalDbState.Failed, null, after.Version, after.Failure ?? "start reported success but the instance has no pipe");
    }

    private LocalDbStatus Build(string instance, Probe p, int attempts) => p.State switch
    {
        LocalDbState.Running => new(instance, LocalDbState.Running, p.Pipe, p.Version, options.OutsidePackage, attempts, options.UtcNow(), null, null),
        LocalDbState.Missing => new(instance, LocalDbState.Missing, null, null, options.OutsidePackage, attempts, options.UtcNow(),
            $"The LocalDB instance named {instance} does not exist.",
            $"The Workbench will not create it, because your databases are attached to the existing instance. Run `sqllocaldb info` in a terminal and check the Connections setting names an existing instance."),
        LocalDbState.ToolMissing => ToolMissing(instance),
        _ => Failed(instance, attempts, p.Failure ?? "unknown error")
    };

    private LocalDbStatus ToolMissing(string instance) => new(instance, LocalDbState.ToolMissing, null, null, options.OutsidePackage, 0, options.UtcNow(),
        "SqlLocalDB.exe was not found, so the LocalDB instance cannot be located.",
        "Install SQL Server Express LocalDB (SqlLocalDB.msi from the SQL Server Express download), then choose Retry.");

    private LocalDbStatus Failed(string instance, int attempts, string failure) => new(instance, LocalDbState.Failed, null, null,
        options.OutsidePackage, attempts, options.UtcNow(),
        $"LocalDB instance {instance} could not be reached after {attempts} attempt(s): {failure}",
        $"Open a terminal and run `sqllocaldb start {instance}`, then choose Retry. If it still fails, look in the Windows Event Viewer (Application log, source SQLLocalDB, for example error 575) for details.");
}
