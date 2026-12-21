using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Workbench;

/// <summary>
/// Builds the small throwaway Git repository the sandbox uses for code evidence: a bare "origin" and a developer clone
/// ("work") whose commit subjects mention the mock EWCR numbers (including two branch-only commits). It only runs the local
/// git.exe, never touches the network, ignores the user's and system Git configuration, and refuses to write into a folder
/// that already exists.
/// </summary>
public static class SandboxGit
{
    private sealed record Commit(string Who, string When, string Subject, string File, string Content, string? Body = null);

    private static readonly Dictionary<string, (string Name, string Email)> Authors = new()
    {
        ["dev"] = ("Test Developer", "n900001@example.test"),
        ["jose"] = ("Jose Munoz", "n900002@example.test"),
        ["sean"] = ("Sean O'Brien", "n900003@example.test"),
        ["anne"] = ("Anne-Marie Dupont", "n900004@example.test")
    };

    private static string Form(string n) => $"src/MockForm{n}.txt";
    private static string Phase(string n) => $"Run Phase III review process prompt on frmMockForm{n}";

    private static readonly Commit[] Master =
    [
        new("sean", "2026-12-08T10:00:00-05:00", $"EWCR 90006 - {Phase("006")}", Form("006"), "phase III first pass\n"),
        new("dev", "2026-12-09T11:30:00-05:00", $"EWCR 90019 - {Phase("019")}", Form("019"), "phase III\n"),
        new("dev", "2026-12-10T09:15:00-05:00", $"EWCR 90001 - {Phase("001")}", Form("001"), "phase III\n"),
        new("jose", "2026-12-11T14:20:00-05:00", $"EWCR 90002: {Phase("002")}", Form("002"), "phase III\n"),
        new("sean", "2026-12-11T16:45:00-05:00", $"EWCR 90003 : {Phase("003")}", Form("003"), "phase III\n"),
        new("anne", "2026-12-12T10:10:00-05:00", $"EWCR 90008 - {Phase("008")}", Form("008"), "phase III\n"),
        new("anne", "2026-12-12T15:30:00-05:00", $"EWCR 90014 - {Phase("014")}", Form("014"), "phase III\n"),
        new("dev", "2026-12-14T09:40:00-05:00", $"ewcr90004 {Phase("004")}", Form("004"), "phase III\n"),
        new("dev", "2026-12-14T13:00:00-05:00", "EWCR 90009 and EWCR 90010 - Extract shared MockGrid helper", "src/MockGrid.txt", "shared helper\n"),
        new("sean", "2026-12-15T15:10:00-05:00", "EWCR 90006 - Rework after review round 1 on frmMockForm006", Form("006"), "rework round 1\n"),
        new("dev", "2026-12-16T10:00:00-05:00", $"EWCR 90015 - {Phase("015")}", Form("015"), "phase III\n")
    ];

    private static readonly Commit BranchPhase = new("dev", "2026-12-17T09:00:00-05:00", $"EWCR 90005 - {Phase("005")}", Form("005"), "phase III on branch\n");
    private static readonly Commit BranchReview = new("jose", "2026-12-17T10:30:00-05:00", "EWCR 90012 - Peer review notes for frmMockForm012", "docs/review/MockForm012/review.txt", "review notes\n");

    /// <summary>The git executable on PATH, or null when it cannot be started.</summary>
    public static async Task<string?> FindGitAsync(CancellationToken token)
    {
        try
        {
            var (code, _) = await RunAsync("git", null, null, token, "--version");
            return code == 0 ? "git" : null;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException) { return null; }
    }

    /// <summary>Creates origin.git and work under <paramref name="folder"/>. Throws if the folder already exists and is not empty.</summary>
    public static async Task CreateAsync(string folder, CancellationToken token)
    {
        var full = Path.GetFullPath(folder);
        if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any())
            throw new InvalidOperationException("The sandbox Git folder already exists and is not empty.");
        Directory.CreateDirectory(full);
        var origin = Path.Combine(full, "origin.git");
        var work = Path.Combine(full, "work");
        var emptyConfig = Path.Combine(full, "empty.gitconfig");
        await File.WriteAllTextAsync(emptyConfig, "", token);
        var env = new Dictionary<string, string>
        {
            ["GIT_CONFIG_GLOBAL"] = emptyConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_TERMINAL_PROMPT"] = "0"
        };

        await Git(full, env, token, "init", "--quiet", "--bare", "-b", "master", origin);
        await Git(full, env, token, "init", "--quiet", "-b", "master", work);
        foreach (var setting in new[] { ("core.autocrlf", "false"), ("commit.gpgsign", "false"), ("user.useConfigOnly", "false") })
            await Git(work, env, token, "config", setting.Item1, setting.Item2);
        await Git(work, env, token, "remote", "add", "origin", origin);

        await CommitAsync(work, env, token, new Commit("dev", "2026-11-02T09:00:00-05:00", "Initial mock repository", "README.md",
            "# Mock ERNIE Web repository\nThrowaway repository for the sandbox. Contains no real code.\n"));
        foreach (var commit in Master) await CommitAsync(work, env, token, commit);
        await Git(work, env, token, "push", "--quiet", "-u", "origin", "master");

        await Git(work, env, token, "checkout", "--quiet", "-b", "EWCR/90005-MockForm-P3");
        await CommitAsync(work, env, token, BranchPhase);
        await Git(work, env, token, "push", "--quiet", "-u", "origin", "EWCR/90005-MockForm-P3");
        await Git(work, env, token, "checkout", "--quiet", "master");
        await Git(work, env, token, "checkout", "--quiet", "-b", "EWCR/90012-MockForm-review");
        await CommitAsync(work, env, token, BranchReview);
        await Git(work, env, token, "push", "--quiet", "-u", "origin", "EWCR/90012-MockForm-review");
        await Git(work, env, token, "checkout", "--quiet", "master");
        await Git(work, env, token, "fetch", "--quiet", "origin");
    }

    private static async Task CommitAsync(string work, Dictionary<string, string> baseEnv, CancellationToken token, Commit commit)
    {
        var (name, email) = Authors[commit.Who];
        var env = new Dictionary<string, string>(baseEnv)
        {
            ["GIT_AUTHOR_NAME"] = name, ["GIT_AUTHOR_EMAIL"] = email, ["GIT_AUTHOR_DATE"] = commit.When,
            ["GIT_COMMITTER_NAME"] = name, ["GIT_COMMITTER_EMAIL"] = email, ["GIT_COMMITTER_DATE"] = commit.When
        };
        var path = Path.Combine(work, commit.File.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.AppendAllTextAsync(path, commit.Content, new UTF8Encoding(false), token);
        await Git(work, env, token, "add", "--", commit.File);
        await Git(work, env, token, "commit", "--quiet", "--no-gpg-sign", "-m", commit.Subject);
    }

    private static async Task Git(string directory, Dictionary<string, string> env, CancellationToken token, params string[] args)
    {
        var (code, output) = await RunAsync("git", directory, env, token, args);
        if (code != 0) throw new InvalidOperationException($"git {args[0]} failed: {output.Trim()}");
    }

    private static async Task<(int Code, string Output)> RunAsync(string exe, string? directory, Dictionary<string, string>? env,
        CancellationToken token, params string[] args)
    {
        var start = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = directory ?? Environment.CurrentDirectory
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        if (env is not null) foreach (var (k, v) in env) start.Environment[k] = v;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { try { process.Kill(true); } catch (InvalidOperationException) { } throw; }
        return (process.ExitCode, await stdout + await stderr);
    }
}
