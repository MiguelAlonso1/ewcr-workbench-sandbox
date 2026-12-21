namespace Workbench;

/// <summary>Lets the same message through once per window, so an auto refresh that fails the same way does not stack identical snackbars.</summary>
public sealed class NotificationThrottle(TimeSpan? window = null)
{
    private readonly TimeSpan window = window ?? TimeSpan.FromSeconds(30);
    private readonly Dictionary<string, DateTime> last = [];

    public bool Allow(string message, DateTime now)
    {
        if (last.TryGetValue(message, out var seen) && now >= seen && now - seen < window) return false;
        last[message] = now;
        if (last.Count > 64)
            foreach (var stale in last.Where(p => now - p.Value >= window).Select(p => p.Key).ToList()) last.Remove(stale);
        return true;
    }

    /// <summary>Forgets earlier messages, e.g. after a success, so the next failure is reported again.</summary>
    public void Reset() => last.Clear();

    /// <summary>"ACRS", "ACRS and ERNIE", "A, B and C".</summary>
    public static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1]
    };

    /// <summary>One source's own problem text, trimmed to <paramref name="max"/> characters; null when it has none (never another source's).</summary>
    public static string? ReasonFor(string source, IReadOnlyDictionary<string, string>? problems, int max = 120)
    {
        if (problems == null || !problems.TryGetValue(source, out var text) || string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        // Cut at max-3 characters plus an ellipsis, same as the snackbar text.
        return text.Length > max ? text[..(max - 3)] + "…" : text;
    }
}
