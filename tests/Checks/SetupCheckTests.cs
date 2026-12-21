using System.Net;
using Workbench;
using Xunit;

namespace Checks;

/// <summary>Setup check: version parsing, status mapping and the sign-in check, all with fakes (no network, no real credentials).</summary>
public sealed class SetupCheckTests : IDisposable
{
    private const string Secret = "ghp_SETUP_CHECK_SECRET_987654321";
    private readonly string folder = Directory.CreateTempSubdirectory("setup-check-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("git version 2.45.1.windows.1", "2.45.1")]
    [InlineData("git version 2.39.5 (Apple Git-154)", "2.39.5")]
    [InlineData("nonsense", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void GitVersionIsParsed(string? text, string? expected) => Assert.Equal(expected, SetupCheck.ParseGitVersion(text));

    [Theory]
    [InlineData("gh version 2.50.0 (2024-06-20)\nhttps://github.com/cli/cli/releases/tag/v2.50.0", "2.50.0")]
    [InlineData("gh version dev", null)]
    [InlineData(null, null)]
    public void GhVersionIsParsed(string? text, string? expected) => Assert.Equal(expected, SetupCheck.ParseGhVersion(text));

    [Fact]
    public void RequiredToolsAreMissingButOptionalOnesAreOnlyOptional()
    {
        Assert.Equal(SetupState.Missing, SetupCheck.Git(false, null).State);
        Assert.Equal(SetupState.Ok, SetupCheck.Git(true, "2.45.1").State);
        Assert.Contains("2.45.1", SetupCheck.Git(true, "2.45.1").Detail);
        Assert.Equal(SetupState.Optional, SetupCheck.GitHubCli(false, null).State);
        Assert.Equal(SetupState.Ok, SetupCheck.GitHubCli(true, null).State);
        Assert.Equal(SetupState.Optional, SetupCheck.Outlook(false).State);
        Assert.Equal(SetupState.Ok, SetupCheck.Outlook(true).State);
    }

    [Fact]
    public void HostsThatCannotLookReportNotChecked()
    {
        Assert.Equal(SetupState.NotChecked, SetupCheck.LocalDb(false, null).State);
        Assert.Equal(SetupState.NotChecked, SetupCheck.Outlook(null).State);
        Assert.Equal(SetupState.Missing, SetupCheck.LocalDb(true, null).State);
        Assert.Equal(SetupState.Ok, SetupCheck.LocalDb(true, @"C:\Tools\SqlLocalDB.exe").State);
        Assert.Equal(ToolProbe.NotChecked, ((IConnectionHealth)new NoConnectionHealth()).LocalDbTool);
    }

    [Fact]
    public void EveryStateHasATextLabelAndAFixWhenNotOk()
    {
        foreach (var item in new[] { SetupCheck.Git(false, null), SetupCheck.GitHubCli(false, null), SetupCheck.LocalDb(true, null), SetupCheck.Outlook(false),
                     SetupCheck.LinkTemplates("", "x"), SetupCheck.Sandbox("p", false), SetupCheck.DataFolderItem("p", false) })
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Label));
            Assert.False(string.IsNullOrWhiteSpace(item.Fix), item.Name);
        }
    }

    [Theory]
    [InlineData("", "", SetupState.Warning, "ACRS and Workbench")]
    [InlineData("https://a/{id}", " ", SetupState.Warning, "Workbench")]
    [InlineData("", "https://w/{id}", SetupState.Warning, "ACRS")]
    [InlineData("https://a/{id}", "https://w/{id}", SetupState.Ok, "")]
    public void LinkTemplatesStatus(string acrs, string workbench, SetupState state, string mentions)
    {
        var item = SetupCheck.LinkTemplates(acrs, workbench);
        Assert.Equal(state, item.State);
        Assert.Contains(mentions, item.Detail);
    }

    [Fact]
    public void FolderAndSandboxMapExistence()
    {
        Assert.Equal(SetupState.Ok, SetupCheck.DataFolderItem(folder, true).State);
        Assert.Contains(folder, SetupCheck.DataFolderItem(folder, false).Detail);
        Assert.Equal(SetupState.Optional, SetupCheck.Sandbox("x", false).State);
        Assert.Equal(SetupState.Ok, SetupCheck.Sandbox("x", true).State);
    }

    [Fact]
    public async Task MissingToolIsReportedWithoutThrowing()
    {
        var absent = Path.Combine(folder, "no-such", "git");
        Assert.Equal(SetupState.Missing, (await SetupCheck.GitAsync(absent, CancellationToken.None)).State);
        Assert.Equal(SetupState.Optional, (await SetupCheck.GitHubCliAsync(absent, CancellationToken.None)).State);
    }

    // ---- sign-in check ----

    private GitHubEvidence.CredentialSources NoTools() =>
        new(Path.Combine(folder, "none", "git"), Path.Combine(folder, "none", "gh"), TimeSpan.FromSeconds(5));

    private GitHubEvidence.CredentialSources SignedIn()
    {
        string git;
        if (OperatingSystem.IsWindows())
        {
            git = Path.Combine(folder, "git-ok.cmd");
            File.WriteAllText(git, $"@echo off\r\nfindstr \"^\" >nul\r\necho protocol=https\r\necho host=github.com\r\necho password={Secret}\r\n");
        }
        else
        {
            git = Path.Combine(folder, "git-ok");
            File.WriteAllText(git, $"#!/bin/bash\ncat >/dev/null\nprintf 'password={Secret}\\n'\n");
            File.SetUnixFileMode(git, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return new(git, Path.Combine(folder, "none", "gh"), TimeSpan.FromSeconds(10));
    }

    private static async Task<GitHubEvidence.SignInCheck> Check(GitHubEvidence.CredentialSources sources, HttpMessageHandler handler, string? repository)
    {
        using var client = new HttpClient(handler);
        return await GitHubEvidence.CheckSignInAsync(client, sources, repository, CancellationToken.None);
    }

    [Fact]
    public async Task NoToolsExplainsWhatToInstallAndNeverCallsTheApi()
    {
        var api = new Api(HttpStatusCode.OK);
        var result = await Check(NoTools(), api, "owner/name");
        Assert.False(result.Signed);
        Assert.Contains("Neither Git for Windows nor the GitHub CLI", result.Detail);
        Assert.Equal(0, api.Calls);
    }

    [Fact]
    public async Task BadRepositoryNameIsRejectedBeforeAnythingRuns()
    {
        var api = new Api(HttpStatusCode.OK);
        var result = await Check(NoTools(), api, "not a repo");
        Assert.False(result.Signed);
        Assert.Contains("owner/name", result.Detail);
        Assert.Equal(0, api.Calls);
    }

    [Theory]
    [InlineData("owner/name", "https://api.github.com/repos/owner/name")]
    [InlineData("", "https://api.github.com/user")]
    [InlineData(null, "https://api.github.com/user")]
    public async Task SignedInMakesOneRequestForTheRepositoryOrTheAccount(string? repository, string url)
    {
        var api = new Api(HttpStatusCode.OK);
        var result = await Check(SignedIn(), api, repository);
        Assert.True(result.Signed);
        Assert.Equal(1, api.Calls);
        Assert.Equal(url, api.Url);
        Assert.DoesNotContain(Secret, result.Headline + result.Detail);
        Assert.DoesNotContain(Secret, result.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "rejected the stored sign-in")]
    [InlineData(HttpStatusCode.NotFound, "not found")]
    [InlineData(HttpStatusCode.Forbidden, "Access denied")]
    public async Task ApiFailuresUseTheEvidenceMessagesWithoutTheToken(HttpStatusCode status, string expected)
    {
        var result = await Check(SignedIn(), new Api(status), "owner/name");
        Assert.False(result.Signed);
        Assert.Contains(expected, result.Detail);
        Assert.DoesNotContain(Secret, result.Headline + result.Detail);
    }

    [Fact]
    public async Task SsoAndRateLimitAreRecognised()
    {
        var sso = new Api(HttpStatusCode.Forbidden);
        sso.Headers["X-GitHub-SSO"] = "required; url=https://github.com/orgs/x/sso";
        Assert.Contains("single sign-on", (await Check(SignedIn(), sso, "owner/name")).Detail);
        var limit = new Api(HttpStatusCode.Forbidden);
        limit.Headers["X-RateLimit-Remaining"] = "0";
        Assert.Contains("Try again", (await Check(SignedIn(), limit, "owner/name")).Detail);
    }

    [Fact]
    public async Task NetworkFailureIsFriendly()
    {
        var api = new Api(HttpStatusCode.OK) { Throw = new HttpRequestException("boom", null, null) };
        var result = await Check(SignedIn(), api, "owner/name");
        Assert.False(result.Signed);
        Assert.Contains("could not be reached", result.Detail);
    }

    private sealed class Api(HttpStatusCode status) : HttpMessageHandler
    {
        public Dictionary<string, string> Headers { get; } = [];
        public Exception? Throw { get; init; }
        public int Calls { get; private set; }
        public string? Url { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Url = request.RequestUri?.ToString();
            if (Throw is not null) throw Throw;
            var response = new HttpResponseMessage(status) { Content = new StringContent("{}") };
            foreach (var (name, value) in Headers) response.Headers.Add(name, value);
            return Task.FromResult(response);
        }
    }
}
