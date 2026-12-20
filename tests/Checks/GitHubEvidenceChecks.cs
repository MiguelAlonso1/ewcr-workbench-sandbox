using System.Net;
using System.Net.Http.Headers;
using Workbench;
using Xunit;

namespace Checks;

public sealed class GitHubEvidenceChecks
{
    [Fact]
    public async Task ReadsPaginatedMatchesAndRevalidatesCachedEvidence()
    {
        using var handler = new RecordedGitHub();
        using var client = new HttpClient(handler);

        var first = await GitHubEvidence.ReadAuthenticatedAsync(client, "recorded-account",
            "example/fixture", 90012, [], CancellationToken.None);
        var second = await GitHubEvidence.ReadAuthenticatedAsync(client, "recorded-account",
            "example/fixture", 90012, [], CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Collection(first,
            row => Assert.Contains("PR #7 · merged · EWCR/90012-widget-review", row),
            row => Assert.Contains("review · developer · APPROVED", row),
            row => Assert.Contains("comment · developer", row),
            row => Assert.Contains("check · build · success", row),
            row => Assert.Contains("workflow · integration · in_progress", row));
        Assert.Equal(7, handler.Revalidations);
    }

    [LiveSmokeFact]
    public async Task PersonalRepositoryLiveSmoke()
    {
        var result = await GitHubEvidence.ReadAsync("MiguelAlonso1/status-pages", 90012, CancellationToken.None);
        Assert.Equal(["No matching GitHub pull request."], result);
        var sandbox = await GitHubEvidence.ReadAsync("MiguelAlonso1/ewcr-workbench-sandbox", 90012, CancellationToken.None);
        Assert.Contains(sandbox, line => line.StartsWith("PR #1 · ") && line.Contains("EWCR/90012-review"));
    }

    private sealed class RecordedGitHub : HttpMessageHandler
    {
        public int Revalidations { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(new AuthenticationHeaderValue("Bearer", "recorded-account"), request.Headers.Authorization);
            var url = request.RequestUri!;
            var firstPage = url.AbsolutePath.EndsWith("/pulls", StringComparison.Ordinal) &&
                !url.Query.Contains("page=2&", StringComparison.Ordinal);
            if (request.Headers.IfNoneMatch.Count != 0)
            {
                Revalidations++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }

            var payload = url.AbsolutePath switch
            {
                "/repos/example/fixture/pulls" when firstPage =>
                    """[{"number":6,"head":{"ref":"EWCR/900123-widget-review"}}]""",
                "/repos/example/fixture/pulls" =>
                    """[{"number":7,"head":{"ref":"EWCR/90012-widget-review","sha":"1111111111111111111111111111111111111111"},"state":"closed","merged_at":"2026-12-18T12:00:00Z"}]""",
                "/repos/example/fixture/pulls/7/reviews" =>
                    """[{"user":{"login":"developer"},"state":"APPROVED"}]""",
                "/repos/example/fixture/issues/7/comments" =>
                    """[{"user":{"login":"developer"}}]""",
                "/repos/example/fixture/pulls/7/comments" => "[]",
                "/repos/example/fixture/commits/1111111111111111111111111111111111111111/check-runs" =>
                    """{"check_runs":[{"name":"build","conclusion":"success"}]}""",
                "/repos/example/fixture/actions/runs" =>
                    """{"workflow_runs":[{"name":"integration","status":"in_progress"}]}""",
                _ => throw new InvalidOperationException(url.AbsolutePath)
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
            response.Headers.ETag = new EntityTagHeaderValue("\"recorded\"");
            if (firstPage)
                response.Headers.Add("Link", "<https://api.github.com/repos/example/fixture/pulls?page=2&per_page=100>; rel=\"next\"");
            return Task.FromResult(response);
        }
    }
}

/// <summary>Reported as Skipped unless WORKBENCH_GITHUB_LIVE_SMOKE=1, so runs without GitHub access never count it as passed.</summary>
public sealed class LiveSmokeFactAttribute : FactAttribute
{
    public LiveSmokeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WORKBENCH_GITHUB_LIVE_SMOKE") != "1")
            Skip = "GitHub live smoke test: set WORKBENCH_GITHUB_LIVE_SMOKE=1 to run it against the personal repositories.";
    }
}
