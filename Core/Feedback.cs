using System.Text;
using System.Text.RegularExpressions;

namespace Workbench;

public enum FeedbackKind { Bug, Suggestion }

/// <summary>What the person typed into the feedback form.</summary>
public sealed class FeedbackDraft
{
    public const int TitleMin = 5;
    public const int TitleMax = 120;

    public FeedbackKind Kind { get; set; } = FeedbackKind.Bug;
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Steps { get; set; } = "";
    public string Expected { get; set; } = "";
    public string Actual { get; set; } = "";
    public bool IncludeEnvironment { get; set; } = true;

    /// <summary>The reasons the form cannot be sent yet; empty when it can.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        var title = Feedback.OneLine(Title);
        if (title.Length < TitleMin) problems.Add($"Title needs at least {TitleMin} characters.");
        if (title.Length > TitleMax) problems.Add($"Title can have at most {TitleMax} characters.");
        if (string.IsNullOrWhiteSpace(Description)) problems.Add("Description is required.");
        return problems;
    }
}

/// <summary>
/// What the app adds about itself. Deliberately limited to version, install type, Windows version, connection mode and the
/// status word of each data source: never server or database names, user names, paths, e-mail addresses or tokens.
/// </summary>
public sealed record FeedbackEnvironment(string Version, string Build, string? Commit, string InstallType, string Windows,
    string ConnectionMode, IReadOnlyList<(string Source, string Status)> DataSources)
{
    public string ToMarkdown()
    {
        var lines = new List<string>
        {
            "### Environment",
            $"- App version: {Feedback.Scrub(Version)}" + (Build.Length > 0 ? $" (build {Feedback.Scrub(Build)})" : ""),
        };
        if (!string.IsNullOrWhiteSpace(Commit)) lines.Add($"- Commit: {Feedback.Scrub(Commit)}");
        lines.Add($"- Install type: {Feedback.Scrub(InstallType)}");
        lines.Add($"- Windows: {Feedback.Scrub(Windows)}");
        lines.Add($"- Connection mode: {Feedback.Scrub(ConnectionMode)}");
        if (DataSources.Count > 0)
            lines.Add("- Data sources: " + string.Join("; ", DataSources.Select(x => $"{Feedback.Scrub(x.Source)} {Feedback.Scrub(x.Status)}")));
        return string.Join("\n", lines);
    }
}

/// <summary>The issue that would be created: exactly what is shown in the preview and sent.</summary>
public sealed record FeedbackIssue(string Title, string Body, IReadOnlyList<string> Labels);

public static partial class Feedback
{
    /// <summary>Keeps the pre-filled browser URL well below the limits of browsers and GitHub.</summary>
    public const int MaxUrlLength = 7500;

    public static string TitleFor(FeedbackDraft draft) => OneLine(draft.Title);

    public static IReadOnlyList<string> LabelsFor(FeedbackKind kind) => [kind == FeedbackKind.Bug ? "bug" : "enhancement", "from-app"];

    public static FeedbackIssue Build(FeedbackDraft draft, FeedbackEnvironment? environment)
    {
        var body = new StringBuilder();
        body.Append(draft.Description.Trim());
        if (draft.Kind == FeedbackKind.Bug)
        {
            Section(body, "Steps to reproduce", draft.Steps);
            Section(body, "Expected behavior", draft.Expected);
            Section(body, "Actual behavior", draft.Actual);
        }
        if (draft.IncludeEnvironment && environment is not null)
            body.Append("\n\n").Append(environment.ToMarkdown());
        body.Append("\n\n_Sent from the Workbench app._");
        return new(TitleFor(draft), body.ToString(), LabelsFor(draft.Kind));
    }

    private static void Section(StringBuilder body, string heading, string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            body.Append("\n\n### ").Append(heading).Append('\n').Append(text.Trim());
    }

    /// <summary>The "new issue" page of the repository with the report filled in; the body is shortened until the URL fits.</summary>
    public static string NewIssueUrl(string repository, FeedbackIssue issue)
    {
        string Url(string body) => $"https://github.com/{repository}/issues/new?title={Uri.EscapeDataString(issue.Title)}" +
            $"&body={Uri.EscapeDataString(body)}&labels={Uri.EscapeDataString(string.Join(",", issue.Labels))}";

        var url = Url(issue.Body);
        if (url.Length <= MaxUrlLength) return url;
        const string note = "\n\n_(Shortened to fit a link. Paste the copied details here for the full report.)_";
        var low = 0;
        var high = issue.Body.Length;
        while (low < high) // longest prefix that fits
        {
            var mid = (low + high + 1) / 2;
            if (Url(Cut(issue.Body, mid) + note).Length <= MaxUrlLength) low = mid; else high = mid - 1;
        }
        return Url(Cut(issue.Body, low) + note);
    }

    private static string Cut(string text, int length) =>
        length > 0 && length < text.Length && char.IsHighSurrogate(text[length - 1]) ? text[..(length - 1)] : text[..length];

    /// <summary>Collapses line breaks and runs of white space so a title is one line.</summary>
    public static string OneLine(string text) => Spaces().Replace(text ?? "", " ").Trim();

    /// <summary>Removes what must not leave the machine from automatically gathered text: the user profile path, network paths and e-mail addresses.</summary>
    public static string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = text;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0)
            result = result.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        result = Unc().Replace(result, "[network path]");
        result = UserFolder().Replace(result, "%USERPROFILE%");
        result = Email().Replace(result, "[email]");
        return result;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\\\\[^\s\\/]+(?:\\[^\s]*)?")] private static partial Regex Unc();
    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\\s]+", RegexOptions.IgnoreCase)] private static partial Regex UserFolder();
    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")] private static partial Regex Email();
}
