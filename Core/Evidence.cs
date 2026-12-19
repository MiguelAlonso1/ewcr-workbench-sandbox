using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workbench;

public sealed record EvidenceResult(string Finding, string Explanation, string Tracker,
    List<string> Links, List<string> Commits, List<string> Reviews, List<CommitInfo>? Details = null)
{
    /// <summary>Structured commits: the recorded ones carry full SHAs, live ones are parsed from the display lines.</summary>
    public IReadOnlyList<CommitInfo> CommitRows =>
        Details ?? Commits.Select(CommitInfo.Parse).OfType<CommitInfo>().ToList();
}

/// <summary>One commit shown in the Git section. <see cref="Raw"/> is the display line it came from.</summary>
public sealed record CommitInfo(string Raw, string Sha, string Subject, string Author, string Date,
    bool? OnMaster, IReadOnlyList<string> Branches, bool IsMerge, string Note)
{
    public string Url(string repository) => $"https://github.com/{repository}/commit/{Sha}";

    public static string BranchUrl(string repository, string branch)
    {
        // The sandbox repository publishes the mock master history as synthetic-master (its default branch is main).
        if (string.Equals(repository, Evidence.SampleRepository, StringComparison.OrdinalIgnoreCase) && branch is "master" or "origin/master")
            branch = "synthetic-master";
        if (branch.StartsWith("origin/", StringComparison.Ordinal)) branch = branch["origin/".Length..];
        return $"https://github.com/{repository}/tree/{string.Join('/', branch.Split('/').Select(Uri.EscapeDataString))}";
    }

    public string ShortSha => Sha.Length > 8 ? Sha[..8] : Sha;

    public static CommitInfo? Parse(string line)
    {
        var master = (bool?)null;
        var text = line;
        foreach (var (prefix, state) in new (string, bool?)[]
            { ("On origin/master · ", true), ("Branch only · ", false), ("Ancestry unknown · ", null) })
            if (text.StartsWith(prefix, StringComparison.Ordinal)) { text = text[prefix.Length..]; master = state; break; }
        var parts = text.Split(" · ");
        if (parts.Length < 4 || !Regex.IsMatch(parts[0], "^[0-9a-f]{8,40}$")) return null;
        var branches = new List<string>();
        var notes = new List<string>();
        var merge = false;
        foreach (var part in parts.Skip(4))
        {
            if (part == "on origin/master") master = true;
            else if (part == "branch only") master = false;
            else if (part == "Merge commit") merge = true;
            else if (part.StartsWith("Branches ", StringComparison.Ordinal))
                branches.AddRange(part[9..].Split(", ", StringSplitOptions.RemoveEmptyEntries));
            else if (part.StartsWith("Submodule ", StringComparison.Ordinal)) notes.Add(part);
            else if (!part.Contains(' ') || part.Contains(", ")) branches.AddRange(part.Split(", ", StringSplitOptions.RemoveEmptyEntries));
            else notes.Add(part);
        }
        return new(line, parts[0], parts[1], parts[2], parts[3], master, branches, merge, string.Join(" · ", notes));
    }
}

public sealed class Evidence(string root)
{
    /// <summary>Repository that holds the real commits behind the recorded sample evidence.</summary>
    public const string SampleRepository = "MiguelAlonso1/ewcr-workbench-sandbox";

    /// <summary>Pull requests that really exist in <see cref="SampleRepository"/>, by EWCR number.</summary>
    public static readonly IReadOnlyDictionary<int, int> SamplePullRequests = new Dictionary<int, int> { [90012] = 1 };

    private static readonly Regex Reference = new(@"(?<![\p{L}\p{N}])EWCR\s*[:#-]?\s*(\d{5})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly JsonElement scenarios = Read(root, "scenarios/reconciliation-scenarios.json");
    private readonly JsonElement tracker = Read(root, "json/status-pages/data.json");
    private readonly JsonElement git = Read(root, "git/expected-commits.json");

    public EvidenceResult Get(int id, bool closed)
    {
        if (id == 20500)
            return new("MERGED_ACRS_ACTIVE",
                "Spec illustration dated 2026-12-18. The commits were on origin/master while ACRS showed Programming In Progress.",
                "Spec illustration · waiting · fully tested", [],
                ["fb882d69 · Phase III review process", "fdbed206 · origin/master merge",
                 "bf50fbdf · follow-up", "9ab274b2 · follow-up"], []);

        var scenario = Items(Field(scenarios, "scenarios"))
            .Where(row => Text(row, "ewcr") == id.ToString())
            .OrderByDescending(row => Text(row, "workflow") == "direct-to-master")
            .FirstOrDefault();
        var observations = Field(scenario, "observations");
        var codes = Evaluate(scenario);
        var rules = Field(scenarios, "rules");
        var descriptions = codes.Select(code => Text(Field(rules, code), "message"));
        var findings = codes.Length > 0 ? string.Join(", ", codes)
            : scenario.ValueKind == JsonValueKind.Object ? "No findings" : "No reconciliation scenario";
        var explanation = codes.Length > 0 ? "Mock observations · " + string.Join(" ", descriptions)
            : scenario.ValueKind == JsonValueKind.Object ? "The mock observations triggered no reconciliation rules."
            : "No reconciliation fixture is available for this request.";

        var cards = Items(Field(tracker, "items")).Where(item => Items(Field(item, "refs"))
            .Any(reference => Reference.Matches(reference.GetString() ?? "").Any(match =>
                match.Groups[1].Value == id.ToString()))).ToList();
        var trackerSummary = cards.Count == 0 ? "No mock tracker item"
            : string.Join("\n\n", cards.Select(item => string.Join(" · ", new[] {
                Text(item, "title"), Text(item, "kind"), Text(item, "status"),
                Label(item, "lastUpdate", "Updated"), Label(item, "waitingOn", "Waiting on"),
                Label(item, "due", "Due"), Label(item, "done", "Done"), Label(item, "next", "Next"),
                Label(item, "notes", "Notes")
            }.Where(value => value.Length > 0))));

        var links = cards.SelectMany(item => Items(Field(item, "links")))
            .Select(link => $"{Text(link, "label")} · {Text(link, "href")}").ToList();
        var commits = Items(Field(git, "commits")).Where(commit => Items(Field(commit, "ewcrs"))
            .Any(number => number.ToString() == id.ToString()))
            .OrderByDescending(commit => Text(commit, "authorDate"), StringComparer.Ordinal)
            .ToList();
        var details = commits.Select(Describe).ToList();
        var lines = commits.Select(FormatCommit).ToList();
        var reviews = Items(Field(Field(observations, "github"), "pullRequests")).Select(pr =>
            $"Scenario observation · pull request {Text(pr, "state")} · {ReviewState(pr)}"
            + (Flag(pr, "hasFailedCheck") ? " · check failed" : "")).ToList();
        return new(findings, explanation, trackerSummary, links, lines, reviews, details);
    }

    public static string[] Evaluate(JsonElement scenario)
    {
        var observations = Field(scenario, "observations");
        var acrs = Field(observations, "acrs");
        var git = Field(observations, "git");
        var github = Field(observations, "github");
        var tracker = Field(observations, "tracker");
        var commits = Items(Field(git, "commits")).ToArray();
        var pulls = Items(Field(github, "pullRequests")).ToArray();
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var acrsUsable = Usable(acrs);
        var gitUsable = Usable(git);
        var githubUsable = Usable(github);
        var prMode = Text(scenario, "workflow") == "pull-request";
        var openPulls = pulls.Where(pr => Text(pr, "state") == "open").ToArray();
        var status = Text(acrs, "status");
        var onMaster = commits.Any(commit => Flag(commit, "onMaster"));
        var implementedDate = Text(acrs, "dateImplemented");
        var deploymentStatus = status is "Pending Test" or "In UAT" or "Implemented";
        if (acrsUsable && gitUsable)
        {
            if (onMaster && Text(acrs, "reqState") == "Open"
                && status is "Pending Programming" or "Programming In Progress")
                findings.Add("MERGED_ACRS_ACTIVE");
            if (commits.Length == 0 && (deploymentStatus || status == "Programming Complete Ready To Deploy"
                || implementedDate.Length > 0))
                findings.Add("ACRS_DONE_NO_COMMIT");
            if (onMaster && deploymentStatus && implementedDate.Length == 0
                && Text(acrs, "dateForCurrentEnvironment").Length == 0)
                findings.Add("DEPLOYMENT_UNVERIFIED");
        }
        if (acrsUsable && (Flag(acrs, "peerReviewerHoldsCurrentRole")
            || status == "Pending Programming Peer Review"))
            findings.Add("PEER_REVIEW_PENDING");
        if (gitUsable)
        {
            if (commits.Length > 0 && !onMaster && !(prMode && githubUsable && openPulls.Length > 0))
                findings.Add("COMMIT_NOT_ON_MASTER");
            var dates = commits.Where(commit => !Flag(commit, "isMerge"))
                .Select(commit => Text(commit, "date")).Where(date => DateOnly.TryParse(date, out _))
                .Select(date => DateOnly.Parse(date)).Order().ToArray();
            if (dates.Zip(dates.Skip(1)).Any(pair => pair.Second.DayNumber - pair.First.DayNumber > 2))
                findings.Add("MULTIPLE_EWCR_COMMIT_SETS");
            if (Flag(tracker, "present") && DateOnly.TryParse(Text(tracker, "lastUpdate"), out var update)
                && commits.Any(commit => DateOnly.TryParse(Text(commit, "date"), out var date) && date > update))
                findings.Add("TRACKER_BEHIND");
        }
        if (githubUsable)
        {
            if (prMode && pulls.Length == 0)
                findings.Add("NO_MATCHING_PR");
            if (prMode && openPulls.Any(pr => !Flag(pr, "hasApprovedReview")))
                findings.Add("PR_REVIEW_PENDING");
            if (pulls.Any(pr => Flag(pr, "hasFailedCheck")))
                findings.Add("CHECKS_FAILED");
        }
        foreach (var source in new[] { acrs, git, github, tracker })
        {
            var state = Text(source, "state");
            if (state is "Unavailable" or "Unauthorized" or "Stale")
                findings.Add("SOURCE_" + state.ToUpperInvariant());
        }
        return [.. findings];
    }

    private static CommitInfo Describe(JsonElement commit)
    {
        var submodule = Field(commit, "submoduleChange");
        var note = submodule.ValueKind == JsonValueKind.Object
            ? $"Submodule {Text(submodule, "path")} {Text(submodule, "change")}" : "";
        return new(FormatCommit(commit), Text(commit, "sha"), Text(commit, "subject"), Text(commit, "authorName"),
            Text(commit, "authorDate"), Flag(commit, "onMaster"),
            Items(Field(commit, "branches")).Select(branch => branch.GetString() ?? "").ToList(),
            Flag(commit, "isMerge"), note);
    }

    private static string FormatCommit(JsonElement commit)
    {
        var master = Flag(commit, "onMaster") ? "on origin/master" : "branch only";
        var submodule = Field(commit, "submoduleChange");
        var change = submodule.ValueKind == JsonValueKind.Object
            ? $" · Submodule {Text(submodule, "path")} {Text(submodule, "change")}" : "";
        var branches = string.Join(", ", Items(Field(commit, "branches")).Select(branch => branch.GetString()));
        var subject = Text(commit, "subject");
        return $"{Text(commit, "sha")[..8]} · {subject} · {Text(commit, "authorName")} · " +
            $"{Text(commit, "authorDate")} · {master} · {branches}{change}";
    }

    private static string ReviewState(JsonElement pr) => Flag(pr, "changesRequested") ? "changes requested"
        : Flag(pr, "hasApprovedReview") ? "approved" : "awaiting approval";

    private static bool Usable(JsonElement source) => Text(source, "state") is "Ok" or "Stale";

    private static string Label(JsonElement item, string name, string label) =>
        Text(item, name) is { Length: > 0 } value ? $"{label} {value}" : "";

    private static JsonElement Field(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static string Text(JsonElement item, string name)
    {
        var value = Field(item, name);
        return value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? "" : value.ToString();
    }

    private static bool Flag(JsonElement item, string name) => Field(item, name).ValueKind == JsonValueKind.True;

    private static IEnumerable<JsonElement> Items(JsonElement item) =>
        item.ValueKind == JsonValueKind.Array ? item.EnumerateArray().ToArray() : [];

    private static JsonElement Read(string root, string file)
    {
        var path = Path.Combine(root, file);
        if (!File.Exists(path))
            return default;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }
}

