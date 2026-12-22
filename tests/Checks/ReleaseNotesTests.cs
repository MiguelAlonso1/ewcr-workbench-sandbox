using System.Net;
using Workbench;
using Xunit;

namespace Checks;

public class ReleaseNotesTests
{
    private const string Sample = """
        # Changelog

        ## [1.2.0] - 2027-01-02

        ### Added
        - New **thing** with `code` and [docs](https://example.com/x).
          Continued line.

        ### Removed
        - Old thing

        ## [1.1.0] - 2026-12-01 (unreleased)

        ### Fixed
        - A fix

        ## [1.0.0] - 2026-11-01

        ### Security
        - Patched
        """;

    [Fact]
    public void EmbeddedChangelogParses()
    {
        var all = ReleaseNotes.All;
        Assert.NotEmpty(all);
        // Every heading is a version number, except an optional [Unreleased] section for work in progress.
        Assert.All(all.Where(v => !v.Unreleased), v => Assert.NotNull(v.Parsed));
        Assert.All(all.Where(v => v.Parsed is null), v => Assert.Equal("Unreleased", v.Version));
        Assert.Contains(all, v => v.Version == "1.1.8" && v.Sections.Any(s => s.Name == "Fixed" && s.Items.Count > 0));
        Assert.Contains(all, v => v.Sections.Any(s => s.Name == "Added"));
    }

    [Fact]
    public void ParsesSectionsItemsAndFlags()
    {
        var all = ReleaseNotes.Parse(Sample);
        Assert.Equal(["1.2.0", "1.1.0", "1.0.0"], all.Select(v => v.Version));
        Assert.Equal("2027-01-02", all[0].Date);
        Assert.True(all[1].Unreleased);
        Assert.False(all[0].Unreleased);
        Assert.Equal(["Added", "Removed"], all[0].Sections.Select(s => s.Name));
        Assert.EndsWith("Continued line.", all[0].Sections[0].Items[0].Text);
    }

    [Fact]
    public void InlineSplitsCodeBoldAndLinks()
    {
        var spans = ReleaseNotes.Inline("New **thing** with `code` and [docs](https://example.com/x) [bad](javascript:alert(1))");
        Assert.Contains(spans, s => s.Kind == InlineKind.Bold && s.Text == "thing");
        Assert.Contains(spans, s => s.Kind == InlineKind.Code && s.Text == "code");
        Assert.Contains(spans, s => s.Kind == InlineKind.Link && s.Href == "https://example.com/x");
        Assert.DoesNotContain(spans, s => s.Href is not null && s.Href.StartsWith("javascript"));
    }

    [Theory]
    [InlineData("1.0.0", "1.2.0", new[] { "1.2.0", "1.1.0" })]
    [InlineData("1.1.0", "1.2.0", new[] { "1.2.0" })]
    [InlineData("1.0.0", "1.1.0", new[] { "1.1.0" })]
    [InlineData("1.2.0", "1.2.0", new string[0])]
    [InlineData("1.2.0", "1.0.0", new string[0])]   // downgrade
    [InlineData(null, "1.2.0", new string[0])]      // first run
    [InlineData("1.0.0", "garbage", new string[0])]
    [InlineData("0.5.0", "1.0.0", new[] { "1.0.0" })] // last seen is not in the file
    [InlineData("1.2.0", "1.3.0", new string[0])]     // current is not in the file
    public void BetweenReturnsVersionsAfterLastSeenUpToCurrent(string? last, string current, string[] expected)
    {
        var got = ReleaseNotes.Between(ReleaseNotes.Parse(Sample), last, current);
        Assert.Equal(expected, got.Select(v => v.Version));
    }

    [Fact]
    public void StoreRoundTripsAndTakeUnseenRecordsVersion()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ewcr-whatsnew-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WhatsNewStore(folder);
            var all = ReleaseNotes.Parse(Sample);
            Assert.Null(store.LastSeen());
            Assert.Empty(store.TakeUnseen("1.0.0", all));           // first run: record only
            Assert.Equal("1.0.0", store.LastSeen());
            Assert.Equal(["1.2.0", "1.1.0"], store.TakeUnseen("1.2.0", all).Select(v => v.Version));
            Assert.Equal("1.2.0", new WhatsNewStore(folder).LastSeen());
            Assert.Empty(store.TakeUnseen("1.2.0", all));           // already seen
            Assert.Empty(store.TakeUnseen("1.1.0", all));           // downgrade
            Assert.Equal("1.1.0", store.LastSeen());
            Assert.False(File.Exists(Path.Combine(folder, "whatsnew.json.tmp")));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void StoreToleratesACorruptFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ewcr-whatsnew-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "whatsnew.json"), "{not json");
            Assert.Null(new WhatsNewStore(folder).LastSeen());
        }
        finally { Directory.Delete(folder, true); }
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Seen;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) { Seen = request; return respond(request, token); }
    }

    [Fact]
    public async Task FetchParsesTheReleaseBody()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent("""{"body":"### Added\r\n- Something new\r\n### Fixed\r\n- A bug"}""") }));
        var notes = await new GitHubReleaseBodyFetcher(new HttpClient(handler)).FetchAsync("1.3.0");
        Assert.NotNull(notes);
        Assert.Equal(["Added", "Fixed"], notes!.Sections.Select(s => s.Name));
        Assert.EndsWith("/releases/tags/v1.3.0", handler.Seen!.RequestUri!.AbsoluteUri);
        Assert.False(handler.Seen.Headers.UserAgent.Count == 0);
    }

    [Fact]
    public async Task FetchKeepsFreeTextAsNotes()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent("""{"body":"Just some words"}""") }));
        var notes = await new GitHubReleaseBodyFetcher(new HttpClient(handler)).FetchAsync("v1.3.0");
        Assert.Equal("Notes", notes!.Sections.Single().Name);
    }

    [Fact]
    public async Task FetchReturnsNullOn404()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Null(await new GitHubReleaseBodyFetcher(new HttpClient(handler)).FetchAsync("9.9.9"));
    }

    [Fact]
    public async Task FetchReturnsNullOnNetworkFailureAndTimeout()
    {
        var failing = new FakeHandler((_, _) => throw new HttpRequestException("offline"));
        Assert.Null(await new GitHubReleaseBodyFetcher(new HttpClient(failing)).FetchAsync("1.3.0"));
        // A handler that never answers stops at the caller's token (the 10 s limit uses the same linked token).
        var hanging = new FakeHandler(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return new HttpResponseMessage(); });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        Assert.Null(await new GitHubReleaseBodyFetcher(new HttpClient(hanging)).FetchAsync("1.3.0", cts.Token));
    }
}
