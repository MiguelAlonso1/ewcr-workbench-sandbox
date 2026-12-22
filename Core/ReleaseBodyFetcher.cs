using System.Net;
using System.Text.Json;

namespace Workbench;

/// <summary>Notes for a version the embedded changelog does not have yet (an available update).</summary>
public interface IReleaseBodyFetcher
{
    /// <summary>Null on any failure: not published, offline, timeout.</summary>
    Task<ReleaseVersion?> FetchAsync(string version, CancellationToken token = default);
}

public sealed class GitHubReleaseBodyFetcher : IReleaseBodyFetcher
{
    public const string Repository = "MiguelAlonso1/ewcr-workbench-sandbox";
    public const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly HttpClient Shared = new();
    private readonly HttpClient http;

    public GitHubReleaseBodyFetcher(HttpClient? client = null) => http = client ?? Shared;

    public static string PageUrl(string version) => $"{ReleasesUrl}/tag/v{version.TrimStart('v', 'V')}";

    public async Task<ReleaseVersion?> FetchAsync(string version, CancellationToken token = default)
    {
        var tag = "v" + version.Trim().TrimStart('v', 'V');
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(Timeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/tags/{Uri.EscapeDataString(tag)}");
            request.Headers.UserAgent.ParseAdd("EWCR-Workbench");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var body = doc.RootElement.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
            if (string.IsNullOrWhiteSpace(body)) return null;
            return Body(version, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException) { return null; }
    }

    /// <summary>Release bodies use the same ### headings and bullets; anything else is kept as one "Notes" list.</summary>
    public static ReleaseVersion Body(string version, string body)
    {
        var parsed = ReleaseNotes.Parse("## [" + version.TrimStart('v', 'V') + "]\n" + body);
        if (parsed.Count > 0 && parsed[0].Sections.Count > 0) return parsed[0];
        var lines = body.Split('\n').Select(l => l.Trim().TrimStart('-', '*', ' ')).Where(l => l.Length > 0).Select(l => new ReleaseItem(l)).ToList();
        return new(version.TrimStart('v', 'V'), null, false, [new("Notes", lines)]);
    }
}
