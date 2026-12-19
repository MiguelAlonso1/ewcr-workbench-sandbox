using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Workbench;

public static class LocalGit
{
    public const string OnMasterPrefix = "On origin/master · ";
    public const string OffMasterPrefix = "Branch only · ";
    public const string UnknownMasterPrefix = "Ancestry unknown · ";

    private enum Command { Repository, Master, Log, Ancestry, Branches, Diff }

    public static async Task<List<string>> ReadAsync(string directory, int id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Directory.Exists(directory))
            throw new InvalidOperationException("The configured Git directory does not exist.");

        var number = id.ToString("D5", CultureInfo.InvariantCulture);
        var subjectReference = new Regex($@"(?<![\p{{L}}\p{{N}}])EWCR\s*[:#-]?\s*{number}(?!\d)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var deadline = timeout.Token;
        try
        {
            var repository = await RunAsync(directory, Command.Repository, deadline);
            if (!repository.Output.StartsWith('\n')
                && !repository.Output.StartsWith("\r\n", StringComparison.Ordinal))
                throw new InvalidOperationException("Select the root folder of the Git checkout.");

            var log = await RunAsync(directory, Command.Log, deadline, number);
            var entries = log.Output.Split('\0');
            var master = await RunAsync(directory, Command.Master, deadline);
            var shallow = repository.Output.Trim().Equals("true", StringComparison.Ordinal);
            var results = new List<string>();
            for (var index = 0; index + 4 < entries.Length; index += 5)
            {
                deadline.ThrowIfCancellationRequested();
                var subject = entries[index + 4];
                if (!subjectReference.IsMatch(subject))
                    continue;

                var sha = entries[index].Trim();
                if (sha.Length < 8 || !sha.All(Uri.IsHexDigit))
                    continue;
                var parents = entries[index + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var prefix = UnknownMasterPrefix;
                if (master.ExitCode == 0)
                {
                    var ancestry = await RunAsync(directory, Command.Ancestry, deadline, sha, master.Output.Trim());
                    prefix = ancestry.ExitCode == 0 ? OnMasterPrefix : shallow ? UnknownMasterPrefix : OffMasterPrefix;
                }

                var branches = await RunAsync(directory, Command.Branches, deadline, sha);
                var diff = await RunAsync(directory, Command.Diff, deadline, sha, parents.FirstOrDefault());
                var changes = DescribeGitlinks(diff.Output);
                var merge = parents.Length > 1 ? " · Merge commit" : "";
                var branchList = string.Join(", ", branches.Output.Split('\n',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                var branchContext = branchList.Length > 0 ? $" · Branches {branchList}" : "";
                results.Add($"{prefix}{sha[..8]} · {Display(subject, 300)} · {Display(entries[index + 2], 120)} · {Display(entries[index + 3], 40)}"
                    + merge + branchContext + changes);
            }
            return results;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Reading the local Git checkout timed out.");
        }
        catch (RegexMatchTimeoutException)
        {
            throw new TimeoutException("A commit subject was too complex to match.");
        }
    }

    /// <summary>Single-line, bounded text for display; control characters become spaces.</summary>
    internal static string Display(string text, int limit)
    {
        var line = new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (line.Length <= limit)
            return line;
        var cut = char.IsHighSurrogate(line[limit - 2]) ? limit - 2 : limit - 1;
        return line[..cut] + "…";
    }

    private static string DescribeGitlinks(string output)
    {
        var fields = output.Split('\0');
        var changes = new StringBuilder();
        // Rename detection is disabled, so every raw header is followed by exactly one path.
        for (var index = 0; index + 1 < fields.Length; index += 2)
        {
            var header = fields[index].Split(' ');
            if (header.Length < 5)
                continue;

            var oldLink = header[0] == ":160000";
            var newLink = header[1] == "160000";
            if (oldLink && newLink)
                changes.Append($" · Submodule {fields[index + 1]} {header[2]} → {header[3]}");
            else if (newLink)
                changes.Append($" · Submodule {fields[index + 1]} added at {header[3]}");
            else if (oldLink)
                changes.Append($" · Submodule {fields[index + 1]} removed from {header[2]}");
        }
        return changes.ToString();
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(
        string directory, Command command, CancellationToken token, string? value = null, string? other = null)
    {
        token.ThrowIfCancellationRequested();
        string[] arguments = command switch
        {
            Command.Repository => ["rev-parse", "--show-prefix", "--is-shallow-repository"],
            Command.Master => ["rev-parse", "--verify", "--quiet", "refs/remotes/origin/master^{commit}"],
            Command.Log => ["log", "--all", "--fixed-strings", $"--grep={value}", "--encoding=UTF-8",
                "-z", "--format=%H%x00%P%x00%an%x00%aI%x00%s"],
            Command.Ancestry => ["merge-base", "--is-ancestor", value!, other!],
            Command.Branches => ["for-each-ref", $"--contains={value}", "--format=%(refname:short)",
                "refs/heads", "refs/remotes"],
            Command.Diff => ["diff-tree", "--root", "--no-commit-id", "--raw", "-r", "-z", "--no-abbrev",
                "--no-renames", "--no-ext-diff", "--ignore-submodules=none", .. (other is null ? new[] { value! } : new[] { other, value! })],
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };

        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        string[] commandLine = ["--no-pager", "--no-optional-locks", "--no-replace-objects", .. arguments];
        foreach (var argument in commandLine)
            start.ArgumentList.Add(argument);
        foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(name);
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_ALLOW_PROTOCOL"] = "";
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException("Git could not be started. Check Git and the configured checkout path.", error);
        }

        var output = process.StandardOutput.ReadToEndAsync(token);
        var errors = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            await Task.WhenAll(output, errors);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            throw;
        }

        var exitCode = process.ExitCode;
        if (exitCode != 0 && !(exitCode == 1 && command is Command.Master or Command.Ancestry))
            throw new InvalidOperationException($"Git could not read the configured checkout ({command}).");

        return (exitCode, await output);
    }
}

