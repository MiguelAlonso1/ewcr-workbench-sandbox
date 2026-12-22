using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Workbench;

/// <summary>One bullet. Inline markup (code, bold, links) is read with <see cref="ReleaseNotes.Inline"/>.</summary>
public sealed record ReleaseItem(string Text);

/// <summary>A Keep a Changelog section: Added, Changed, Fixed, Deprecated, Removed or Security (or any other heading).</summary>
public sealed record ReleaseSection(string Name, IReadOnlyList<ReleaseItem> Items);

public sealed record ReleaseVersion(string Version, string? Date, bool Unreleased, IReadOnlyList<ReleaseSection> Sections)
{
    /// <summary>Null when the heading is not a number, for example "Unreleased".</summary>
    public Version? Parsed => ReleaseNotes.TryVersion(Version, out var parsed) ? parsed : null;
}

public enum InlineKind { Text, Code, Bold, Link }

public sealed record InlineSpan(InlineKind Kind, string Text, string? Href = null);

/// <summary>Reads CHANGELOG.md (Keep a Changelog), which is embedded in Core.dll so every host carries it.</summary>
public static class ReleaseNotes
{
    public const string ResourceName = "CHANGELOG.md";

    private static readonly Regex VersionHeading = new(@"^##\s+\[?(?<v>[^\]\s]+)\]?(?:\s+-\s+(?<d>\d{4}-\d{2}-\d{2}))?(?<rest>.*)$", RegexOptions.Compiled);
    private static readonly Regex InlineToken = new(@"`(?<code>[^`]+)`|\*\*(?<bold>.+?)\*\*|\[(?<lt>[^\]]+)\]\((?<href>[^)\s]+)\)", RegexOptions.Compiled);
    private static IReadOnlyList<ReleaseVersion>? embedded;

    /// <summary>Every version in the embedded changelog, newest first as written. Empty if the resource is missing.</summary>
    public static IReadOnlyList<ReleaseVersion> All => embedded ??= LoadEmbedded();

    private static IReadOnlyList<ReleaseVersion> LoadEmbedded()
    {
        using var stream = typeof(ReleaseNotes).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static bool TryVersion(string? text, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim().TrimStart('v', 'V');
        return Version.TryParse(trimmed, out var parsed) && (version = parsed) is not null;
    }

    public static IReadOnlyList<ReleaseVersion> Parse(string markdown)
    {
        var versions = new List<ReleaseVersion>();
        string? name = null, date = null;
        var unreleased = false;
        List<(string Name, List<string> Items)>? sections = null;
        List<string>? items = null;

        void Flush()
        {
            if (name is null || sections is null) return;
            versions.Add(new(name, date, unreleased,
                sections.Where(s => s.Items.Count > 0).Select(s => new ReleaseSection(s.Name, s.Items.Select(i => new ReleaseItem(i)).ToList())).ToList()));
            name = null;
        }

        foreach (var raw in (markdown ?? "").Split('\n'))
        {
            var line = raw.TrimEnd('\r', ' ', '\t');
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Flush();
                var match = VersionHeading.Match(line);
                if (!match.Success) continue;
                name = match.Groups["v"].Value;
                date = match.Groups["d"].Success ? match.Groups["d"].Value : null;
                unreleased = name.Equals("Unreleased", StringComparison.OrdinalIgnoreCase) || match.Groups["rest"].Value.Contains("unreleased", StringComparison.OrdinalIgnoreCase);
                sections = [];
                items = null;
            }
            else if (name is null) continue;
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                items = [];
                sections!.Add((line[4..].Trim(), items));
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                if (items is null) { items = []; sections!.Add(("Notes", items)); }
                items.Add(line[2..].Trim());
            }
            else if (line.Length > 0 && char.IsWhiteSpace(line[0]) && items is { Count: > 0 })
                items[^1] += " " + line.Trim();
        }
        Flush();
        return versions;
    }

    /// <summary>Versions after <paramref name="lastSeen"/> up to and including <paramref name="current"/>, newest first.
    /// First run (no last seen), a downgrade, an unreadable version or an unlisted version give an empty list.</summary>
    public static IReadOnlyList<ReleaseVersion> Between(IReadOnlyList<ReleaseVersion> all, string? lastSeen, string? current)
    {
        if (!TryVersion(lastSeen, out var from) || !TryVersion(current, out var to) || from >= to) return [];
        return all.Where(v => v.Parsed is { } p && Normalize(p) > Normalize(from) && Normalize(p) <= Normalize(to)).ToList();
    }

    public static IReadOnlyList<ReleaseVersion> Between(string? lastSeen, string? current) => Between(All, lastSeen, current);

    public static ReleaseVersion? Find(IReadOnlyList<ReleaseVersion> all, string? version) =>
        TryVersion(version, out var wanted) ? all.FirstOrDefault(v => v.Parsed is { } p && Normalize(p) == Normalize(wanted)) : null;

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>Splits one bullet into plain text, `code`, **bold** and [links](url). Only http(s) links keep their address.</summary>
    public static IReadOnlyList<InlineSpan> Inline(string text)
    {
        var spans = new List<InlineSpan>();
        var at = 0;
        foreach (Match m in InlineToken.Matches(text))
        {
            if (m.Index > at) spans.Add(new(InlineKind.Text, text[at..m.Index]));
            if (m.Groups["code"].Success) spans.Add(new(InlineKind.Code, m.Groups["code"].Value));
            else if (m.Groups["bold"].Success) spans.Add(new(InlineKind.Bold, m.Groups["bold"].Value));
            else
            {
                var href = m.Groups["href"].Value;
                spans.Add(href.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    ? new(InlineKind.Link, m.Groups["lt"].Value, href)
                    : new(InlineKind.Text, m.Groups["lt"].Value));
            }
            at = m.Index + m.Length;
        }
        if (at < text.Length) spans.Add(new(InlineKind.Text, text[at..]));
        return spans;
    }
}
