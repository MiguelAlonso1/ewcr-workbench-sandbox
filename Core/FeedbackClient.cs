using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workbench;

/// <summary>Outcome of sending feedback. Message never contains a token. FallbackUrl is always the pre-filled browser page.</summary>
public sealed record FeedbackResult(bool Sent, int? Number, string? IssueUrl, string Message, string FallbackUrl);

/// <summary>
/// Files the feedback as an issue in the project's repository with the developer's own GitHub sign-in (found exactly as GitHub
/// evidence does). Without a sign-in, or when GitHub refuses, the result carries a pre-filled "new issue" link instead.
/// </summary>
public static class FeedbackClient
{
    /// <summary>Where feedback goes. One place; the same repository the sample evidence lives in.</summary>
    public const string Repository = Evidence.SampleRepository;

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });

    public static Task<FeedbackResult> SendAsync(FeedbackIssue issue, CancellationToken token) =>
        SendAsync(Client, GitHubEvidence.CredentialSources.Default, Repository, issue, token);

    internal static async Task<FeedbackResult> SendAsync(HttpClient client, GitHubEvidence.CredentialSources sources,
        string repository, FeedbackIssue issue, CancellationToken token)
    {
        var fallback = Feedback.NewIssueUrl(repository, issue);
        if (!Regex.IsMatch(repository, @"\A[A-Za-z0-9-]+/(?!\.{1,2}\z)[A-Za-z0-9_.-]+\z"))
            return Fail("GitHub unavailable · The feedback repository is not in owner/name form.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var credential = await GitHubEvidence.ReadCredentialAsync(sources, timeout.Token);
            if (credential.Token is null)
                return Fail(credential.Message);

            var response = await PostAsync(client, credential.Token, repository, issue, issue.Labels, timeout.Token);
            if (response.Status == HttpStatusCode.UnprocessableEntity && issue.Labels.Count > 0)
                response = await PostAsync(client, credential.Token, repository, issue, [], timeout.Token); // labels GitHub would not accept
            if (response.Status == HttpStatusCode.Created && response.Number is { } number)
                return new(true, number, response.Url, $"Sent as issue #{number}.", fallback);
            return Fail(response.Message);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Fail("GitHub unavailable · The request timed out.");
        }
        catch (HttpRequestException error)
        {
            return Fail($"GitHub unavailable · The API could not be reached ({error.HttpRequestError}).");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or Win32Exception or IOException)
        {
            return Fail("GitHub unavailable · The API returned an invalid response.");
        }

        FeedbackResult Fail(string message) => new(false, null, null, message, fallback);
    }

    private sealed record Posted(HttpStatusCode Status, int? Number, string? Url, string Message);

    private static async Task<Posted> PostAsync(HttpClient client, string credential, string repository, FeedbackIssue issue,
        IReadOnlyList<string> labels, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.github.com/repos/{repository}/issues");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        request.Headers.UserAgent.ParseAdd("EWCR-Developer-Workbench/1.1");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        var payload = new Dictionary<string, object> { ["title"] = issue.Title, ["body"] = issue.Body };
        if (labels.Count > 0) payload["labels"] = labels;
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request, token);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var root = document.RootElement;
            var number = root.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var value) ? value : (int?)null;
            var url = root.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            if (url is null || !url.StartsWith($"https://github.com/{repository}/", StringComparison.OrdinalIgnoreCase))
                url = number is { } id ? $"https://github.com/{repository}/issues/{id}" : null;
            return new(HttpStatusCode.Created, number, url, "");
        }
        return new(response.StatusCode, null, null, response.StatusCode switch
        {
            HttpStatusCode.NotFound or HttpStatusCode.Gone =>
                $"GitHub unavailable · Issues are turned off for this repository, or your account has no access to it. (HTTP {(int)response.StatusCode})",
            HttpStatusCode.UnprocessableEntity =>
                "GitHub unavailable · GitHub rejected the report (HTTP 422). Open it in the browser instead.",
            _ => GitHubEvidence.FriendlyError(response)
        });
    }
}
