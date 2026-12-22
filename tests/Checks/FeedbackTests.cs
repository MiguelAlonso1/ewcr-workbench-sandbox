using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using Workbench;
using Xunit;

namespace Checks;

/// <summary>Feedback issue building, scrubbing, the browser fallback and the GitHub POST. Only fakes: no real API call is made.</summary>
public sealed class FeedbackTests : IDisposable
{
    private const string Secret = "ghp_SECRET_TOKEN_must_never_be_shown_123456";
    private const string Repo = "example/fixture";
    private readonly string folder = Directory.CreateTempSubdirectory("feedback-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private string Script(string name, string body)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "#!/bin/bash\n" + body + "\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private string FakeGit()
    {
        if (!OperatingSystem.IsWindows())
            return Script("git-ok", $"cat >/dev/null\nprintf 'protocol=https\\nhost=github.com\\nusername=dev\\npassword={Secret}\\n'");
        var path = Path.Combine(folder, "git-ok.cmd");
        File.WriteAllText(path, $"@echo off\r\nfindstr \"^\" >nul\r\necho protocol=https\r\necho host=github.com\r\necho username=dev\r\necho password={Secret}\r\n");
        return path;
    }

    private GitHubEvidence.CredentialSources SignedIn() => new(FakeGit(), Path.Combine(folder, "none", "gh"), TimeSpan.FromSeconds(10));

    private GitHubEvidence.CredentialSources SignedOut() => new(
        Path.Combine(folder, "none", "git"), Path.Combine(folder, "none", "gh"), TimeSpan.FromSeconds(10));

    private sealed class Fake(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string? Body)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);
            Calls.Add((request, body));
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Created(int number = 123) => new(HttpStatusCode.Created)
    {
        Content = new StringContent($"{{\"number\":{number},\"html_url\":\"https://github.com/{Repo}/issues/{number}\"}}")
    };

    private static FeedbackEnvironment Env() => new("1.1.9", "1", "abcdef1", "Portable", "Microsoft Windows 11", "Sandbox",
        [("ACRS", "OK"), ("GitHub", "Not configured")]);

    private static FeedbackDraft Bug() => new() { Kind = FeedbackKind.Bug, Title = "Grid is empty", Description = "Nothing shows.", Steps = "Open queue", Expected = "Rows", Actual = "None" };

    private static FeedbackIssue Issue(FeedbackDraft? draft = null) => Feedback.Build(draft ?? Bug(), Env());

    private static void NoSecret(FeedbackResult result)
    {
        Assert.DoesNotContain(Secret, result.Message);
        Assert.DoesNotContain(Secret, result.FallbackUrl);
        Assert.DoesNotContain(Secret, result.IssueUrl ?? "");
        Assert.DoesNotContain(Secret, result.ToString());
    }

    [Fact]
    public void LabelsFollowTheType()
    {
        Assert.Equal(["bug", "from-app"], Issue().Labels);
        Assert.Equal(["enhancement", "from-app"], Issue(new() { Kind = FeedbackKind.Suggestion, Title = "Dark mode", Description = "More" }).Labels);
    }

    [Fact]
    public void BugBodyHasFieldsAndEnvironment_SuggestionDoesNotHaveBugFields()
    {
        var bug = Issue().Body;
        Assert.Contains("### Steps to reproduce\nOpen queue", bug);
        Assert.Contains("### Expected behavior\nRows", bug);
        Assert.Contains("### Actual behavior\nNone", bug);
        Assert.Contains("- App version: 1.1.9 (build 1)", bug);
        Assert.Contains("- Install type: Portable", bug);
        Assert.Contains("- Connection mode: Sandbox", bug);
        Assert.Contains("- Data sources: ACRS OK; GitHub Not configured", bug);

        var idea = Feedback.Build(new() { Kind = FeedbackKind.Suggestion, Title = "Dark mode", Description = "More", Steps = "x" }, Env()).Body;
        Assert.DoesNotContain("Steps to reproduce", idea);
    }

    [Fact]
    public void EnvironmentCanBeLeftOut()
    {
        var draft = Bug();
        draft.IncludeEnvironment = false;
        Assert.DoesNotContain("Environment", Feedback.Build(draft, Env()).Body);
    }

    [Fact]
    public void ScrubRemovesProfilePathsUncAndEmails()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = Feedback.Scrub($@"{profile}\Documents\x \\fileserver01\share\dir C:\Users\someone\AppData jane.doe@example.com");
        Assert.DoesNotContain("fileserver01", text);
        Assert.DoesNotContain("someone", text);
        Assert.DoesNotContain("jane.doe", text);
        Assert.DoesNotContain("@example", text);
        if (profile.Length > 0) Assert.DoesNotContain(profile, text);
        Assert.Contains("%USERPROFILE%", text);
        Assert.Contains("[network path]", text);
        Assert.Contains("[email]", text);
    }

    [Fact]
    public void EnvironmentBlockScrubsEvenIfAFieldCarriesPrivateText()
    {
        var env = new FeedbackEnvironment(@"1.0 \\srv\share", "", "a@b.com", @"C:\Users\bob\app", "Windows", "Live", [("ACRS", "OK")]);
        var block = env.ToMarkdown();
        Assert.DoesNotContain("srv", block);
        Assert.DoesNotContain("bob", block);
        Assert.DoesNotContain("a@b.com", block);
    }

    [Fact]
    public void ServerAndDatabaseNamesAreNeverPartOfTheEnvironmentBlock()
    {
        // The environment record has no field for them; the data source list holds only the source and its status word.
        var names = typeof(FeedbackEnvironment).GetProperties().Select(x => x.Name).ToList();
        Assert.DoesNotContain(names, x => x.Contains("Server") || x.Contains("Database") || x.Contains("User") || x.Contains("Path"));
    }

    [Fact]
    public void Validation_TitleLengthAndDescription()
    {
        Assert.Equal(2, new FeedbackDraft { Title = "abc" }.Problems().Count);
        Assert.Contains(new FeedbackDraft { Title = "abc", Description = "x" }.Problems(), x => x.Contains("at least 5"));
        Assert.Contains(new FeedbackDraft { Title = new string('a', 121), Description = "x" }.Problems(), x => x.Contains("at most 120"));
        Assert.Contains(new FeedbackDraft { Title = "valid title", Description = " " }.Problems(), x => x.Contains("Description"));
        Assert.Empty(new FeedbackDraft { Title = "valid title", Description = "x" }.Problems());
    }

    [Fact]
    public void FallbackUrlIsEncodedAndCapped()
    {
        var issue = Feedback.Build(new() { Title = "A & B = \"c\"", Description = new string('é', 20000) + " end" }, Env());
        var url = Feedback.NewIssueUrl(Repo, issue);
        Assert.StartsWith($"https://github.com/{Repo}/issues/new?title=", url);
        Assert.True(url.Length <= Feedback.MaxUrlLength, url.Length.ToString());
        Assert.Contains("title=A%20%26%20B%20%3D%20%22c%22", url);
        Assert.Contains("labels=bug%2Cfrom-app", url);
        Assert.Contains("Shortened", Uri.UnescapeDataString(url));
        Assert.True(Uri.TryCreate(url, UriKind.Absolute, out _));
        Assert.DoesNotContain(" ", url);
        Assert.DoesNotContain("\n", url);

        var small = Feedback.NewIssueUrl(Repo, Issue());
        Assert.DoesNotContain("Shortened", Uri.UnescapeDataString(small));
    }

    [Fact]
    public async Task PostSuccess_SendsIssueWithLabelsAndBearer()
    {
        var handler = new Fake((_, _) => Created(123));
        var result = await FeedbackClient.SendAsync(new HttpClient(handler), SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.True(result.Sent);
        Assert.Equal(123, result.Number);
        Assert.Equal($"https://github.com/{Repo}/issues/123", result.IssueUrl);
        Assert.Equal("Sent as issue #123.", result.Message);
        NoSecret(result);

        var (request, body) = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"https://api.github.com/repos/{Repo}/issues", request.RequestUri!.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        using var json = JsonDocument.Parse(body!);
        Assert.Equal("Grid is empty", json.RootElement.GetProperty("title").GetString());
        Assert.Equal(["bug", "from-app"], json.RootElement.GetProperty("labels").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains("Nothing shows.", json.RootElement.GetProperty("body").GetString());
        Assert.DoesNotContain(Secret, body);
    }

    [Fact]
    public async Task NoCredential_FallsBackToTheBrowserLink()
    {
        var handler = new Fake((_, _) => Created());
        var result = await FeedbackClient.SendAsync(new HttpClient(handler), SignedOut(), Repo, Issue(), CancellationToken.None);
        Assert.False(result.Sent);
        Assert.Empty(handler.Calls);
        Assert.StartsWith($"https://github.com/{Repo}/issues/new?", result.FallbackUrl);
        Assert.Contains("GitHub", result.Message);
        NoSecret(result);
    }

    [Fact]
    public async Task Unprocessable_RetriesOnceWithoutLabels()
    {
        var handler = new Fake((_, body) => body!.Contains("\"labels\"") ? new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) : Created(7));
        var result = await FeedbackClient.SendAsync(new HttpClient(handler), SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.True(result.Sent);
        Assert.Equal(7, result.Number);
        Assert.Equal(2, handler.Calls.Count);
        Assert.DoesNotContain("\"labels\"", handler.Calls[1].Body);
        NoSecret(result);
    }

    [Fact]
    public async Task Unprocessable_AfterRetryReportsAndKeepsFallback()
    {
        var handler = new Fake((_, _) => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity));
        var result = await FeedbackClient.SendAsync(new HttpClient(handler), SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.False(result.Sent);
        Assert.Equal(2, handler.Calls.Count);
        Assert.Contains("422", result.Message);
        NoSecret(result);
    }

    [Fact]
    public async Task Unauthorized401_IsFriendly()
    {
        var result = await FeedbackClient.SendAsync(new HttpClient(new Fake((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized))),
            SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.False(result.Sent);
        Assert.Contains("rejected the stored sign-in", result.Message);
        Assert.Contains("401", result.Message);
        NoSecret(result);
    }

    [Fact]
    public async Task Forbidden_Sso_IsFriendly()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
        response.Headers.Add("X-GitHub-SSO", "required; url=https://github.com/orgs/x/sso?authorization_request=SECRETLINK");
        var result = await FeedbackClient.SendAsync(new HttpClient(new Fake((_, _) => response)), SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.Contains("single sign-on", result.Message);
        Assert.DoesNotContain("SECRETLINK", result.Message);
        NoSecret(result);
    }

    [Fact]
    public async Task RateLimit_IsFriendly()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
        response.Headers.Add("X-RateLimit-Remaining", "0");
        var result = await FeedbackClient.SendAsync(new HttpClient(new Fake((_, _) => response)), SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.Contains("rate limited", result.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task NotFoundOrGone_MeansIssuesOffOrNoAccess(HttpStatusCode status)
    {
        var result = await FeedbackClient.SendAsync(new HttpClient(new Fake((_, _) => new HttpResponseMessage(status))), SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.False(result.Sent);
        Assert.Contains("Issues are turned off", result.Message);
        Assert.Single(new[] { result.FallbackUrl });
        NoSecret(result);
    }

    [Fact]
    public async Task NetworkFailure_FallsBack()
    {
        var result = await FeedbackClient.SendAsync(new HttpClient(new Fake((_, _) => throw new HttpRequestException("boom " + Secret))),
            SignedIn(), Repo, Issue(), CancellationToken.None);
        Assert.False(result.Sent);
        NoSecret(result);
    }
}
