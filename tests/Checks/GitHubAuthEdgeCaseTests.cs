using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using Workbench;
using Xunit;

namespace Checks;

/// <summary>
/// Sign-in edge cases for the GitHub evidence panel. Fake git and gh are small shell scripts in a temp folder passed as explicit
/// executable paths, so the real PATH and the developer's real sign-in are never touched. The API is a canned handler.
/// </summary>
public sealed class GitHubAuthEdgeCaseTests : IDisposable
{
    private const string Secret = "ghp_SECRET_TOKEN_must_never_be_shown_123456";
    private readonly string folder = Directory.CreateTempSubdirectory("gh-auth-").FullName;
    private string Missing(string name) => Path.Combine(folder, "not-installed", name);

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

    private string SignedInGit() => Script("git-ok",
        $"cat >/dev/null\nprintf 'protocol=https\\nhost=github.com\\nusername=dev\\npassword={Secret}\\n'");

    private static GitHubEvidence.CredentialSources Sources(string git, string gh, int seconds = 10) =>
        new(git, gh, TimeSpan.FromSeconds(seconds));

    private static async Task<List<string>> Read(GitHubEvidence.CredentialSources sources, HttpMessageHandler handler)
    {
        using var client = new HttpClient(handler);
        return await GitHubEvidence.ReadAsync(client, sources, "example/fixture", 90012, CancellationToken.None);
    }

    private static string One(List<string> lines)
    {
        var line = Assert.Single(lines);
        Assert.DoesNotContain(Secret, line);
        return line;
    }

    [BashFact]
    public async Task NeitherGitNorGhInstalledSaysToInstallOne()
    {
        var handler = new Api(HttpStatusCode.OK, "[]");
        var line = One(await Read(Sources(Missing("git"), Missing("gh")), handler));
        Assert.Contains("Neither Git for Windows nor the GitHub CLI was found", line);
        Assert.Equal(0, handler.Calls);
    }

    [BashFact]
    public async Task GitInstalledButSignedOutSaysToSignIn()
    {
        var git = Script("git-out", "cat >/dev/null\necho 'fatal: could not read Password: terminal prompts disabled' >&2\nexit 128");
        var line = One(await Read(Sources(git, Missing("gh")), new Api(HttpStatusCode.OK, "[]")));
        Assert.StartsWith("GitHub Unauthorized · Not signed in", line);
        Assert.Contains("git credential-manager github login", line);
    }

    [BashFact]
    public async Task GitAndGhBothSignedOutSaysToSignIn()
    {
        var git = Script("git-out", "cat >/dev/null\nexit 128");
        var gh = Script("gh-out", "echo 'You are not logged into any GitHub hosts' >&2\nexit 1");
        Assert.StartsWith("GitHub Unauthorized · Not signed in", One(await Read(Sources(git, gh), new Api(HttpStatusCode.OK, "[]"))));
    }

    [BashFact]
    public async Task GhOnlyIsUsedWhenGitIsNotInstalled()
    {
        var gh = Script("gh-ok", $"echo {Secret}");
        var api = new Api(HttpStatusCode.OK, "[]");
        var result = await Read(Sources(Missing("git"), gh), api);
        Assert.Equal(["No matching GitHub pull request."], result);
        Assert.Equal($"Bearer {Secret}", api.Authorization);
    }

    [BashFact]
    public async Task GhIsUsedWhenGitHasNoStoredCredential()
    {
        var git = Script("git-out", "cat >/dev/null\nexit 128");
        var gh = Script("gh-ok", $"echo {Secret}");
        var api = new Api(HttpStatusCode.OK, "[]");
        Assert.Equal(["No matching GitHub pull request."], await Read(Sources(git, gh), api));
        Assert.Equal($"Bearer {Secret}", api.Authorization);
    }

    [BashFact]
    public async Task HelpersAreAskedNotToPromptAndGhIsNotCalledWhenGitHasAToken()
    {
        var record = Path.Combine(folder, "git-record");
        var marker = Path.Combine(folder, "gh-called");
        var git = Script("git-rec",
            $"echo \"$@\" > '{record}'\necho \"$GIT_TERMINAL_PROMPT|$GCM_INTERACTIVE|[$GIT_ASKPASS]\" >> '{record}'\ncat >> '{record}'\n" +
            $"printf 'password={Secret}\\n'");
        var gh = Script("gh-rec", $"touch '{marker}'\necho other");
        var api = new Api(HttpStatusCode.OK, "[]");
        await Read(Sources(git, gh), api);
        var text = await File.ReadAllTextAsync(record);
        Assert.Contains("-c credential.interactive=never credential fill", text);
        Assert.Contains("0|never|[]", text);
        Assert.Contains("host=github.com", text);
        Assert.False(File.Exists(marker));
        Assert.Equal($"Bearer {Secret}", api.Authorization);
    }

    [BashFact]
    public async Task RejectedTokenSaysSignInAgainAndDoesNotRetry()
    {
        var api = new Api(HttpStatusCode.Unauthorized, """{"message":"Bad credentials"}""");
        var line = One(await Read(Sources(SignedInGit(), Missing("gh")), api));
        Assert.Contains("rejected the stored sign-in", line);
        Assert.Contains("Sign in again", line);
        Assert.Contains("HTTP 401", line);
        Assert.Equal(1, api.Calls);
    }

    [BashTheory]
    [InlineData("required; url=https://github.com/orgs/acme/sso?authorization_request=AAA_TOKEN_IN_URL")]
    [InlineData("Required")]
    public async Task SamlSsoTellsTheDeveloperToAuthorizeTheTokenWithoutShowingTheUrl(string header)
    {
        var api = new Api(HttpStatusCode.Forbidden, """{"message":"Resource protected by organization SAML enforcement."}""")
            { Headers = { ["X-GitHub-SSO"] = header } };
        var line = One(await Read(Sources(SignedInGit(), Missing("gh")), api));
        Assert.Contains("SAML single sign-on", line);
        Assert.Contains("Authorize", line);
        Assert.DoesNotContain("://", line);
        Assert.DoesNotContain("AAA_TOKEN_IN_URL", line);
    }

    [BashFact]
    public async Task ForbiddenWithoutSsoOrRateLimitIsAPermissionMessage()
    {
        var line = One(await Read(Sources(SignedInGit(), Missing("gh")), new Api(HttpStatusCode.Forbidden, "{}")));
        Assert.Contains("does not have permission", line);
    }

    [BashTheory]
    [InlineData(429, "Retry-After", "120", "in about 2 minutes")]
    [InlineData(403, "Retry-After", "30", "in 30 seconds")]
    [InlineData(429, "", "", "in a few minutes")]
    public async Task RateLimitSaysWhenToRetry(int status, string header, string value, string expected)
    {
        var api = new Api((HttpStatusCode)status, "{}");
        if (header.Length > 0) api.Headers[header] = value;
        var line = One(await Read(Sources(SignedInGit(), Missing("gh")), api));
        Assert.StartsWith("GitHub rate limited", line);
        Assert.Contains(expected, line);
    }

    [BashFact]
    public async Task PrimaryRateLimitUsesTheResetTime()
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds().ToString();
        var api = new Api(HttpStatusCode.Forbidden, "{}")
            { Headers = { ["X-RateLimit-Remaining"] = "0", ["X-RateLimit-Reset"] = reset } };
        var line = One(await Read(Sources(SignedInGit(), Missing("gh")), api));
        Assert.StartsWith("GitHub rate limited", line);
        Assert.Matches(@"Try again in about (9|10) minutes", line);
    }

    [BashFact]
    public async Task ForbiddenWithRemainingQuotaIsNotCalledRateLimited()
    {
        var api = new Api(HttpStatusCode.Forbidden, "{}") { Headers = { ["X-RateLimit-Remaining"] = "4999" } };
        Assert.DoesNotContain("rate limited", One(await Read(Sources(SignedInGit(), Missing("gh")), api)));
    }

    [BashFact]
    public async Task PrivateRepositoryWithoutAccessIsNotFoundOrNoAccess()
    {
        var line = One(await Read(Sources(SignedInGit(), Missing("gh")), new Api(HttpStatusCode.NotFound, """{"message":"Not Found"}""")));
        Assert.Contains("not found, or your account has no access", line);
        Assert.Contains("HTTP 404", line);
    }

    [BashFact]
    public async Task HangingCredentialHelperIsStoppedAndItsProcessKilled()
    {
        var pidFile = Path.Combine(folder, "git.pid");
        var childFile = Path.Combine(folder, "child.pid");
        var git = Script("git-hang", $"echo $$ > '{pidFile}'\nsleep 60 &\necho $! > '{childFile}'\nwait");
        var started = DateTime.UtcNow;
        var line = One(await Read(Sources(git, Missing("gh"), seconds: 1), new Api(HttpStatusCode.OK, "[]")));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(20));
        Assert.Contains("did not answer within 1 seconds and was stopped", line);
        await AssertGone(int.Parse((await File.ReadAllTextAsync(pidFile)).Trim()));
        await AssertGone(int.Parse((await File.ReadAllTextAsync(childFile)).Trim()));
    }

    [BashFact]
    public async Task HangingGitFallsBackToGh()
    {
        var git = Script("git-hang", "sleep 60");
        var gh = Script("gh-ok", $"echo {Secret}");
        var api = new Api(HttpStatusCode.OK, "[]");
        Assert.Equal(["No matching GitHub pull request."], await Read(Sources(git, gh, seconds: 1), api));
        Assert.Equal($"Bearer {Secret}", api.Authorization);
    }

    [BashFact]
    public async Task CallerCancellationStillCancels()
    {
        var git = Script("git-hang", "sleep 60");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        using var client = new HttpClient(new Api(HttpStatusCode.OK, "[]"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GitHubEvidence.ReadAsync(client, Sources(git, Missing("gh")), "example/fixture", 1, cancel.Token));
    }

    [BashFact]
    public async Task TokenNeverAppearsInMessagesFromHelpersOrFailures()
    {
        // The helper echoes the token on stderr and exits with an error; the API client throws an exception carrying the token.
        var noisy = Script("git-noisy", $"cat >/dev/null\necho 'password={Secret}' >&2\nexit 1");
        Assert.DoesNotContain(Secret, One(await Read(Sources(noisy, Missing("gh")), new Api(HttpStatusCode.OK, "[]"))));

        var throwing = new Api(HttpStatusCode.OK, "[]") { Throw = new HttpRequestException($"failed with {Secret}") };
        Assert.DoesNotContain(Secret, One(await Read(Sources(SignedInGit(), Missing("gh")), throwing)));

        foreach (var status in new[] { 400, 401, 403, 404, 422, 429, 500, 503 })
            Assert.DoesNotContain(Secret, One(await Read(Sources(SignedInGit(), Missing("gh")),
                new Api((HttpStatusCode)status, $"{{\"message\":\"{Secret}\"}}"))));
    }

    [Fact]
    public void CredentialResultNeverPrintsTheToken()
    {
        Assert.DoesNotContain(Secret, GitHubEvidence.CredentialResult.Found(Secret).ToString());
    }

    private static async Task AssertGone(int pid)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var stat = $"/proc/{pid}/stat";
            if (!File.Exists(stat)) return;
            try
            {
                var text = await File.ReadAllTextAsync(stat);
                if (text[(text.LastIndexOf(')') + 2)..].StartsWith('Z')) return; // dead, waiting to be reaped
            }
            catch (IOException) { return; }
            await Task.Delay(100);
        }
        Assert.Fail($"Process {pid} is still running.");
    }

    private sealed class Api(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Dictionary<string, string> Headers { get; } = [];
        public Exception? Throw { get; init; }
        public int Calls { get; private set; }
        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Authorization = request.Headers.Authorization?.ToString();
            if (Throw is not null) throw Throw;
            var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            foreach (var (name, value) in Headers)
                if (name == "Retry-After") response.Headers.RetryAfter = RetryConditionHeaderValue.Parse(value);
                else response.Headers.Add(name, value);
            return Task.FromResult(response);
        }
    }
}

/// <summary>Fake git and gh are bash scripts: skipped on Windows, where the real Git Credential Manager is verified by hand.</summary>
public sealed class BashFactAttribute : FactAttribute
{
    public BashFactAttribute()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            Skip = "Uses fake git/gh bash scripts; Windows verification of the real helpers is manual.";
    }
}

public sealed class BashTheoryAttribute : TheoryAttribute
{
    public BashTheoryAttribute()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            Skip = "Uses fake git/gh bash scripts; Windows verification of the real helpers is manual.";
    }
}
