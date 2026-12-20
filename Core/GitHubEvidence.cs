using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

[assembly: InternalsVisibleTo("Checks")]

namespace Workbench;

public static class GitHubEvidence
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });
    private sealed record Page(string Body, string? Next, EntityTagHeaderValue? ETag);
    private static readonly Dictionary<(string Account, string Url), Page> Cache = [];

    public static async Task<List<string>> ReadAsync(string repository, int id, CancellationToken token)
    {
        if (repository is null || !Regex.IsMatch(repository, @"\A[A-Za-z0-9-]+/(?!\.{1,2}\z)[A-Za-z0-9_.-]+\z"))
            return ["GitHub unavailable · Configure a repository as owner/name."];

        var results = new List<string>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var credential = await ReadCredentialAsync(timeout.Token);
            if (credential is null)
                return ["GitHub Unauthorized · Sign in once with `git credential-manager github login` (Git for Windows) or `gh auth login`."];
            return await ReadAuthenticatedAsync(Client, credential, repository, id, results, timeout.Token);
        }
        catch (Win32Exception)
        {
            return ["GitHub unavailable · Install Git for Windows or GitHub CLI to use live evidence."];
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            results.Add("GitHub unavailable · The evidence request timed out.");
        }
        catch (GitHubResponseException error)
        {
            results.Add(error.Message);
        }
        catch (HttpRequestException error)
        {
            results.Add($"GitHub unavailable · The API could not be reached ({error.HttpRequestError}).");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            results.Add("GitHub unavailable · The API returned an invalid response.");
        }
        return results;
    }

    internal static async Task<List<string>> ReadAsyncForTest(HttpClient client, string repository, int id)
    {
        var results = new List<string>();
        try
        {
            return await ReadAuthenticatedAsync(client, "test-credential", repository, id, results, CancellationToken.None);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or HttpRequestException)
        {
            results.Add("GitHub unavailable · The API returned an invalid response.");
            return results;
        }
    }

    internal static async Task<List<string>> ReadAuthenticatedAsync(HttpClient client, string credential,
        string repository, int id, List<string> results, CancellationToken token)
    {
        var root = $"https://api.github.com/repos/{repository}";
        var prefix = "EWCR/" + id.ToString(CultureInfo.InvariantCulture) + "-";
        await foreach (var pull in Pages(client, credential, root + "/pulls?state=all&per_page=100", null, token))
        {
            var head = Field(pull, "head");
            var branch = Text(head, "ref");
            if (!branch.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || branch.Length == prefix.Length)
                continue;

            if (Field(pull, "number") is not { ValueKind: JsonValueKind.Number } numberField ||
                !numberField.TryGetInt32(out var number))
                continue; // a malformed pull request entry is skipped, not fatal
            var state = Text(pull, "merged_at").Length > 0 ? "merged" : Text(pull, "state");
            var sha = Text(head, "sha");
            results.Add($"PR #{number} · {state} · {branch} · {Text(pull, "title")} · {Text(pull, "html_url")}");

            var pullUrl = $"{root}/pulls/{number}";
            await foreach (var review in Pages(client, credential, pullUrl + "/reviews?per_page=100", null, token))
                results.Add($"PR #{number} review · {Author(review)} · {Text(review, "state")} · {Text(review, "html_url")}");

            foreach (var path in new[] { $"{root}/issues/{number}/comments", pullUrl + "/comments" })
                await foreach (var comment in Pages(client, credential, path + "?per_page=100", null, token))
                    results.Add($"PR #{number} comment · {Author(comment)} · {Text(comment, "html_url")}");

            if (!Regex.IsMatch(sha, @"\A[0-9a-fA-F]{40}\z"))
                continue;
            await foreach (var check in Pages(client, credential, $"{root}/commits/{sha}/check-runs?per_page=100", "check_runs", token))
                results.Add($"PR #{number} check · {Text(check, "name")} · {Outcome(check)} · {Text(check, "details_url")}");
            await foreach (var run in Pages(client, credential, $"{root}/actions/runs?head_sha={sha}&per_page=100", "workflow_runs", token))
                results.Add($"PR #{number} workflow · {Text(run, "name")} · {Outcome(run)} · {Text(run, "html_url")}");
        }
        if (results.Count == 0)
            results.Add("No matching GitHub pull request.");
        return results;
    }

    private static JsonElement Field(JsonElement row, string field) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(field, out var value) ? value : default;

    private static string Text(JsonElement row, string field)
    {
        if (Field(row, field) is not { ValueKind: JsonValueKind.String } value)
            return "";
        try
        {
            return LocalGit.Display(value.GetString() ?? "", 500);
        }
        catch (InvalidOperationException)
        {
            return "";
        }
    }

    private static string Author(JsonElement row) => Text(Field(row, "user"), "login");

    private static string Outcome(JsonElement row) =>
        Text(row, "conclusion") is { Length: > 0 } conclusion ? conclusion : Text(row, "status");

    public static async Task<Dictionary<string,string>> ResolveCommitsAsync(string repository,
        IEnumerable<string> prefixes, CancellationToken token)
    {
        var resolved = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if (repository is null || !Regex.IsMatch(repository, @"\A[A-Za-z0-9-]+/(?!\.{1,2}\z)[A-Za-z0-9_.-]+\z"))
            return resolved;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var credential = await ReadCredentialAsync(timeout.Token);
            if (credential is null) return resolved;
            foreach (var prefix in prefixes.Distinct())
            {
                if (!Regex.IsMatch(prefix, @"\A[0-9a-f]{8,40}\z")) continue;
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"https://api.github.com/repos/{repository}/commits/{prefix}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",credential);
                request.Headers.UserAgent.ParseAdd("EWCR-Developer-Workbench/1.1");
                request.Headers.Accept.ParseAdd("application/vnd.github.sha");
                using var response = await Client.SendAsync(request,timeout.Token);
                if (response.StatusCode == HttpStatusCode.NotFound) continue;
                if (!response.IsSuccessStatusCode) break;
                var sha = (await response.Content.ReadAsStringAsync(timeout.Token)).Trim();
                if (sha.StartsWith(prefix,StringComparison.Ordinal) && Regex.IsMatch(sha,@"\A[0-9a-f]{40}\z"))
                    resolved[prefix] = $"https://github.com/{repository}/commit/{sha}";
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is Win32Exception or HttpRequestException or IOException or InvalidOperationException) { }
        return resolved;
    }

    /// <summary>
    /// The developer's own GitHub sign-in, never a shared token. First Git Credential Manager (part of Git for Windows), which keeps
    /// the token in Windows Credential Manager, the same one <c>git push</c> uses; then the GitHub CLI. Neither may prompt: when the
    /// developer is not signed in, GitHub evidence is reported as unavailable instead.
    /// </summary>
    private static async Task<string?> ReadCredentialAsync(CancellationToken token)
    {
        var gitFound = false;
        try
        {
            var stored = await RunAsync("git", ["-c", "credential.interactive=never", "credential", "fill"], "protocol=https\nhost=github.com\n\n", token);
            var secret = stored?.Split('\n').Select(x => x.TrimEnd('\r')).FirstOrDefault(x => x.StartsWith("password=", StringComparison.Ordinal))?["password=".Length..];
            gitFound = true;
            if (!string.IsNullOrWhiteSpace(secret)) return secret;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { }
        try
        {
            return (await RunAsync("gh", ["auth", "token", "--hostname", "github.com"], null, token))?.Trim() is { Length: > 0 } cli ? cli : null;
        }
        catch (Win32Exception) when (gitFound) { return null; } // Git is installed, the developer is just not signed in
    }

    internal static async Task<string?> RunAsync(string file, IEnumerable<string> arguments, string? input, CancellationToken token)
    {
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "never";
        start.Environment["GIT_ASKPASS"] = "";
        using var process = Process.Start(start) ?? throw new Win32Exception($"{file} could not be started.");
        try
        {
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), token);
                process.StandardInput.Close();
            }
            var output = process.StandardOutput.ReadToEndAsync(token);
            var errors = process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            await errors;
            var text = await output;
            return process.ExitCode == 0 && text.Length > 0 ? text : null;
        }
        finally
        {
            if (!process.HasExited)
                process.Kill();
        }
    }

    private static async IAsyncEnumerable<JsonElement> Pages(HttpClient client, string credential,
        string first, string? collection, [EnumeratorCancellation] CancellationToken token)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var account = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(credential)));
        for (string? url = first; url is not null; )
        {
            if (!visited.Add(url) || !Uri.TryCreate(url, UriKind.Absolute, out var target) ||
                target.Scheme != "https" || target.Host != "api.github.com" || !target.IsDefaultPort)
                throw new GitHubResponseException("GitHub unavailable · Invalid pagination link.");

            var key = (account, url);
            Page? cached;
            lock (Cache)
                Cache.TryGetValue(key, out cached);

            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
            request.Headers.UserAgent.ParseAdd("EWCR-Developer-Workbench/1.1");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            if (cached?.ETag is { } etag)
                request.Headers.IfNoneMatch.Add(etag);

            using var response = await client.SendAsync(request, token);
            Page page;
            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
                page = cached;
            else
            {
                if (!response.IsSuccessStatusCode)
                    throw RequestError(response);
                var next = response.Headers.TryGetValues("Link", out var links)
                    ? links.Select(value => Regex.Match(value, @"<([^>]+)>;\s*rel=""next"""))
                        .FirstOrDefault(match => match.Success)?.Groups[1].Value
                    : null;
                page = new(await response.Content.ReadAsStringAsync(token), next, response.Headers.ETag);
                lock (Cache)
                {
                    if (Cache.Count >= 32)
                        Cache.Remove(Cache.Keys.First());
                    if (page.ETag is not null)
                        Cache[key] = page;
                }
            }

            using var document = JsonDocument.Parse(page.Body);
            var items = collection is null ? document.RootElement : Field(document.RootElement, collection);
            if (items.ValueKind != JsonValueKind.Array)
                throw new JsonException("Expected a collection from GitHub.");
            foreach (var item in items.EnumerateArray())
                yield return item;
            url = page.Next;
        }
    }

    private sealed class GitHubResponseException(string message) : HttpRequestException(message);

    private static GitHubResponseException RequestError(HttpResponseMessage response)
    {
        var remaining = response.Headers.TryGetValues("X-RateLimit-Remaining", out var values)
            ? values.FirstOrDefault()
            : null;
        if (response.StatusCode == HttpStatusCode.TooManyRequests ||
            response.StatusCode == HttpStatusCode.Forbidden &&
            (remaining == "0" || response.Headers.RetryAfter is not null))
        {
            var retry = response.Headers.RetryAfter?.ToString();
            if (retry is null && response.Headers.TryGetValues("X-RateLimit-Reset", out var reset) &&
                long.TryParse(reset.FirstOrDefault(), out var seconds) && seconds is >= 0 and <= 253402300799)
                retry = DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("u", CultureInfo.InvariantCulture);
            return new("GitHub rate limited." + (retry is null ? "" : $" Retry after {retry}."));
        }
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return new($"GitHub Unauthorized · Check account access, repository name, and organization SSO (HTTP {(int)response.StatusCode}).");
        return new($"GitHub unavailable · HTTP {(int)response.StatusCode}.");
    }
}
