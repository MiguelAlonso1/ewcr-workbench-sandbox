namespace Workbench;

// Contract shared by Core (resolver, retries), Desktop (out-of-package tool runner) and UI (Diagnostics, Retry).
//
// Why: inside the MSIX, SqlClient's in-process LocalDB API sees a virtualized copy of the per-user LocalDB registration, and any
// sqlservr.exe it starts runs inside the package container. The packaged app then cannot see an instance started outside
// (it tries to start a second one on the same files: SQLLocalDB error 575) and an instance it starts is invisible outside.
// So the Workbench never lets SqlClient manage LocalDB. It asks SqlLocalDB.exe (run outside the package by Desktop) for the
// instance's current named pipe, starting the existing instance if it is stopped, and connects to that pipe.
// Only "info" and "start" are ever run: never stop, delete, create, share or kill.

/// <summary>Runs SqlLocalDB.exe with the given arguments. Desktop runs it outside the package container; tests fake it.</summary>
public interface ILocalDbTool
{
    /// <summary>False when SqlLocalDB.exe is not installed (or not on this OS).</summary>
    bool Available { get; }
    Task<LocalDbToolResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token);
}

public sealed record LocalDbToolResult(int ExitCode, string Output, string Error);

public enum LocalDbState { Unknown, Running, Stopped, Missing, ToolMissing, Failed }

/// <summary>What Diagnostics shows for one LocalDB instance. Pipe is read fresh on every resolve; it changes after every restart.</summary>
public sealed record LocalDbStatus(
    string Instance,
    LocalDbState State,
    string? Pipe,
    string? Version,
    bool OutsidePackage,
    int Attempts,
    DateTime CheckedUtc,
    string? Problem,
    string? Guidance);
