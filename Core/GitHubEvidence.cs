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

    public static Task<List<string>> ReadAsync(string repository, int id, CancellationToken token) =>
        ReadAsync(Client, CredentialSources.Default, repository, id, token);

    /// <summary>Same as the public entry point, with the API client and the git/gh executables supplied by the caller (tests).</summary>
    internal static async Task<List<string>> ReadAsync(HttpClient client, CredentialSources sources,
        string repository, int id, CancellationToken token)
    {
        if (repository is null || !Regex.IsMatch(repository, @"\A[A-Za-z0-9-]+/(?!\.{1,2}\z)[A-Za-z0-9_.-]+\z"))
            return ["GitHub unavailable · Configure a repository as owner/name."];

        var results = new List<string>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var credential = await ReadCredentialAsync(sources, timeout.Token);
            if (credential.Token is null)
                return [credential.Message];
            return await ReadAuthenticatedAsync(client, credential.Token, repository, id, results, timeout.Token);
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

    /// <summary>
    /// Setup check: finds the developer's sign-in the same way evidence does, then makes one authenticated request, for the
    /// repository when one is configured and for the signed-in account otherwise. The outcome carries the same friendly text and next
    /// step evidence shows; the token is never part of it.
    /// </summary>
    public static Task<SignInCheck> CheckSignInAsync(string? repository, CancellationToken token) =>
        CheckSignInAsync(Client, CredentialSources.Default, repository, token);

    internal static async Task<SignInCheck> CheckSignInAsync(HttpClient client, CredentialSources sources,
        string? repository, CancellationToken token)
    {
        repository = repository?.Trim();
        var useRepository = !string.IsNullOrEmpty(repository);
        if (useRepository && !Regex.IsMatch(repository!, @"\A[A-Za-z0-9-]+/(?!\.{1,2}\z)[A-Za-z0-9_.-]+\z"))
            return SignInCheck.Failed("GitHub unavailable · The configured repository is not in owner/name form. Correct it under Connections.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var credential = await ReadCredentialAsync(sources, timeout.Token);
            if (credential.Token is null)
                return SignInCheck.Failed(credential.Message);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                useRepository ? $"https://api.github.com/repos/{repository}" : "https://api.github.com/user");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.Token);
            request.Headers.UserAgent.ParseAdd("EWCR-Developer-Workbench/1.1");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return SignInCheck.Failed(RequestError(response).Message);
            return SignInCheck.Success(useRepository
                ? $"Signed in, and {repository} can be reached."
                : "Signed in to github.com. No repository is configured yet, so only the account was checked.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return SignInCheck.Failed("GitHub unavailable · The check timed out. Try again in a moment.");
        }
        catch (HttpRequestException error)
        {
            return SignInCheck.Failed($"GitHub unavailable · The API could not be reached ({error.HttpRequestError}). Check your network connection.");
        }
    }

    /// <summary>Result of the sign-in check. Headline is the short state, Detail the explanation and next step. Never contains a token.</summary>
    public sealed record SignInCheck(bool Signed, string Headline, string Detail)
    {
        public static SignInCheck Success(string detail) => new(true, "Signed in", detail);

        /// <summary>Splits the evidence-style "Headline · detail" text.</summary>
        public static SignInCheck Failed(string message)
        {
            var at = message.IndexOf(" · ", StringComparison.Ordinal);
            return at < 0 ? new(false, "GitHub unavailable", message) : new(false, message[..at], message[(at + 3)..]);
        }
    }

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
            var credential = (await ReadCredentialAsync(CredentialSources.Default, timeout.Token)).Token;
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
    /// developer is not signed in, GitHub evidence is reported as unavailable instead. Each helper is bounded by its own timeout
    /// and killed (with any children) when it does not answer.
    /// </summary>
    internal static async Task<CredentialResult> ReadCredentialAsync(CredentialSources sources, CancellationToken token)
    {
        var missing = 0;
        var hung = false;

        try
        {
            var stored = await RunBoundedAsync(sources.Git, ["-c", "credential.interactive=never", "credential", "fill"],
                "protocol=https\nhost=github.com\n\n", sources.HelperTimeout, token);
            var secret = stored?.Split('\n').Select(x => x.TrimEnd('\r')).FirstOrDefault(x => x.StartsWith("password=", StringComparison.Ordinal))?["password=".Length..];
            if (!string.IsNullOrWhiteSpace(secret)) return CredentialResult.Found(secret);
        }
        catch (Win32Exception) { missing++; }
        catch (TimeoutException) { hung = true; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { }

        try
        {
            var cli = (await RunBoundedAsync(sources.Gh, ["auth", "token", "--hostname", "github.com"], null, sources.HelperTimeout, token))?.Trim();
            if (!string.IsNullOrEmpty(cli)) return CredentialResult.Found(cli);
        }
        catch (Win32Exception) { missing++; }
        catch (TimeoutException) { hung = true; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { }

        if (missing == 2)
            return CredentialResult.None("GitHub unavailable · Neither Git for Windows nor the GitHub CLI was found. Install one of them and sign in to github.com to see live evidence.");
        if (hung)
            return CredentialResult.None($"GitHub unavailable · The sign-in helper did not answer within {(int)sources.HelperTimeout.TotalSeconds} seconds and was stopped. Sign in once in a terminal with `git credential-manager github login` or `gh auth login`, then refresh.");
        return CredentialResult.None("GitHub Unauthorized · Not signed in to github.com. Sign in once with `git credential-manager github login` (Git for Windows) or `gh auth login`, then refresh.");
    }

    private static async Task<string?> RunBoundedAsync(string file, IEnumerable<string> arguments, string? input,
        TimeSpan limit, CancellationToken token)
    {
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(token);
        bound.CancelAfter(limit);
        try
        {
            return await RunAsync(file, arguments, input, bound.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The sign-in helper timed out.");
        }
    }

    /// <summary>What reading the developer's sign-in produced. The token is never part of ToString or a message.</summary>
    internal sealed class CredentialResult
    {
        private CredentialResult(string? token, string message) { Token = token; Message = message; }
        public string? Token { get; }
        public string Message { get; }
        public static CredentialResult Found(string token) => new(token, "");
        public static CredentialResult None(string message) => new(null, message);
        public override string ToString() => Token is null ? Message : "[credential redacted]";
    }

    /// <summary>The executables used to find a sign-in and how long each may take. Tests point these at fake scripts.</summary>
    internal sealed record CredentialSources(string Git, string Gh, TimeSpan HelperTimeout)
    {
        public static CredentialSources Default { get; } = new("git", "gh", TimeSpan.FromSeconds(15));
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
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { } // already gone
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

    /// <summary>The friendly "Headline · detail" text for a failed API response (401, SSO 403, rate limit, 404, others). Shared with feedback.</summary>
    internal static string FriendlyError(HttpResponseMessage response) => RequestError(response).Message;

    private static GitHubResponseException RequestError(HttpResponseMessage response)
    {
        var status = response.StatusCode;
        var code = (int)status;
        string? Header(string name) => response.Headers.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;

        // SAML SSO: the token is valid but not authorized for the organization. The header's URL is never shown.
        if (status == HttpStatusCode.Forbidden && Header("X-GitHub-SSO") is { } sso &&
            sso.TrimStart().StartsWith("required", StringComparison.OrdinalIgnoreCase))
            return new("GitHub Unauthorized · The organization requires SAML single sign-on. Authorize your GitHub sign-in for the organization " +
                "(GitHub, Settings, Developer settings, your token, Configure SSO, Authorize), or run `gh auth login` and approve SSO. (HTTP 403)");

        if (status == HttpStatusCode.TooManyRequests ||
            status == HttpStatusCode.Forbidden && (Header("X-RateLimit-Remaining") == "0" || response.Headers.RetryAfter is not null))
        {
            TimeSpan? wait = null;
            if (response.Headers.RetryAfter is { } after)
                wait = after.Delta ?? (after.Date is { } date ? date - DateTimeOffset.UtcNow : null);
            else if (long.TryParse(Header("X-RateLimit-Reset"), NumberStyles.None, CultureInfo.InvariantCulture, out var reset) &&
                     reset is >= 0 and <= 253402300799)
                wait = DateTimeOffset.FromUnixTimeSeconds(reset) - DateTimeOffset.UtcNow;
            return new("GitHub rate limited · " + (wait is { } w ? $"Try again {Wait(w)}." : "Try again in a few minutes.") + $" (HTTP {code})");
        }

        return status switch
        {
            HttpStatusCode.Unauthorized => new("GitHub Unauthorized · GitHub rejected the stored sign-in (expired, revoked or invalid). " +
                "Sign in again with `git credential-manager github login` or `gh auth login`, then refresh. (HTTP 401)"),
            HttpStatusCode.Forbidden => new("GitHub Unauthorized · Access denied. Your sign-in does not have permission for this repository. (HTTP 403)"),
            HttpStatusCode.NotFound => new("GitHub unavailable · Repository or resource not found, or your account has no access to it " +
                "(GitHub reports private repositories you cannot see as not found). Check the owner/name and your access. (HTTP 404)"),
            _ => new($"GitHub unavailable · HTTP {code}.")
        };
    }

    private static string Wait(TimeSpan wait)
    {
        var seconds = (int)Math.Ceiling(Math.Max(wait.TotalSeconds, 1));
        return seconds < 90 ? $"in {seconds} seconds"
            : seconds < 5400 ? $"in about {(seconds + 30) / 60} minutes"
            : $"after {DateTimeOffset.UtcNow.AddSeconds(seconds).ToString("u", CultureInfo.InvariantCulture)}";
    }
}
