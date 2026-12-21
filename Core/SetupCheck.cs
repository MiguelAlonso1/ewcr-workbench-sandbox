using System.ComponentModel;
using System.Text.RegularExpressions;

namespace Workbench;

public enum SetupState { Ok, Missing, Optional, NotChecked, Warning }

/// <summary>One line of the Diagnostics setup check: what was looked at, how it came out, and one short way to fix it.</summary>
public sealed record SetupItem(string Name, SetupState State, string Detail, string? Fix = null)
{
    /// <summary>Text shown in the status chip; the state is never conveyed by colour alone.</summary>
    public string Label => State switch
    {
        SetupState.Ok => "OK",
        SetupState.Missing => "Missing",
        SetupState.Optional => "Not found (optional)",
        SetupState.Warning => "Needs attention",
        _ => "Not checked"
    };
}

/// <summary>Pure mapping from probe results to <see cref="SetupItem"/>, plus the two tool-version probes. No network, no credentials.</summary>
public static class SetupCheck
{
    public static string? ParseGitVersion(string? output)
    {
        var match = Regex.Match(output ?? "", @"git version (\d+(?:\.\d+){1,3})");
        return match.Success ? match.Groups[1].Value : null;
    }

    public static string? ParseGhVersion(string? output)
    {
        var match = Regex.Match(output ?? "", @"gh version (\d+(?:\.\d+){1,3})");
        return match.Success ? match.Groups[1].Value : null;
    }

    public static SetupItem Git(bool found, string? version) => found
        ? new("Git for Windows", SetupState.Ok, version is null ? "git.exe found" : $"Version {version}")
        : new("Git for Windows", SetupState.Missing, "git.exe was not found on PATH.",
            "Install Git for Windows from https://git-scm.com, then reopen the Workbench.");

    public static SetupItem GitHubCli(bool found, string? version) => found
        ? new("GitHub CLI", SetupState.Ok, version is null ? "gh.exe found" : $"Version {version}")
        : new("GitHub CLI", SetupState.Optional, "gh.exe was not found. Git Credential Manager can sign you in instead.",
            "Optional: install it from https://cli.github.com and run gh auth login.");

    /// <param name="probed">False when the host has no way to look (DevHost, test hosts).</param>
    public static SetupItem LocalDb(bool probed, string? toolPath) =>
        !probed ? new("SQL Server Express LocalDB", SetupState.NotChecked, "Only the desktop app can check this.")
        : toolPath is { Length: > 0 } ? new("SQL Server Express LocalDB", SetupState.Ok, $"SqlLocalDB.exe found at {toolPath}")
        : new("SQL Server Express LocalDB", SetupState.Missing, "SqlLocalDB.exe was not found.",
            "Install SQL Server Express LocalDB (part of SQL Server Express), then check again.");

    /// <param name="installed">Null when the host has no way to look.</param>
    public static SetupItem Outlook(bool? installed) => installed switch
    {
        null => new("Classic Outlook", SetupState.NotChecked, "Only the desktop app can check this."),
        true => new("Classic Outlook", SetupState.Ok, "Outlook.Application is registered. Needed only to send email."),
        false => new("Classic Outlook", SetupState.Optional, "Outlook.Application is not registered. Needed only to send email.",
            "Install classic Outlook, or keep using the outbox folder instead of sending.")
    };

    public static SetupItem DataFolderItem(string path, bool exists) => exists
        ? new("Data folder", SetupState.Ok, path)
        : new("Data folder", SetupState.Optional, $"{path} (not created yet)", "It is created the first time the Workbench saves something.");

    public static SetupItem Sandbox(string path, bool exists) => exists
        ? new("sandbox.json", SetupState.Ok, $"Found at {path}")
        : new("sandbox.json", SetupState.Optional, $"Not found at {path}", "Only needed for the Local SQL sandbox; create it with Create local sandbox on the Connections page of the desktop app.");

    public static SetupItem LinkTemplates(string? acrs, string? workbench)
    {
        var a = !string.IsNullOrWhiteSpace(acrs);
        var w = !string.IsNullOrWhiteSpace(workbench);
        if (a && w) return new("Email link templates", SetupState.Ok, "ACRS and Workbench link templates are set.");
        var missing = a ? "Workbench" : w ? "ACRS" : "ACRS and Workbench";
        return new("Email link templates", SetupState.Warning, $"{missing} link template not set; emails go out without those links.",
            "Set them in the email notification settings on the Profile page.");
    }

    public static async Task<SetupItem> GitAsync(string file, CancellationToken token)
    {
        var (found, output) = await Probe(file, token);
        return Git(found, found ? ParseGitVersion(output) : null);
    }

    public static async Task<SetupItem> GitHubCliAsync(string file, CancellationToken token)
    {
        var (found, output) = await Probe(file, token);
        return GitHubCli(found, found ? ParseGhVersion(output) : null);
    }

    private static async Task<(bool Found, string? Output)> Probe(string file, CancellationToken token)
    {
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(token);
        bound.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            return (true, await GitHubEvidence.RunAsync(file, ["--version"], null, bound.Token));
        }
        catch (Win32Exception) { return (false, null); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return (true, null); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { return (false, null); }
    }
}
