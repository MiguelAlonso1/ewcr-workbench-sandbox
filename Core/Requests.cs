using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workbench;

public record Assignment(string UserName, string Role, DateTime? Due, bool Current);

public record Request(int Id, string Title, string Status, string Developer, string Role, DateTime? Target,
    string SystemName, string Description, bool Current, bool Associated, bool PeerReview, bool Closed,
    List<string> Timeline)
{
    public string Environment { get; init; } = "";
    public string AssignedTo { get; init; } = "";
    public DateTime? Implemented { get; init; }
    public DateTime? ReviewSinceUtc { get; init; }
    public int? ReviewWaitingDays { get; init; }
    public string? Reviewer { get; init; }
    public bool IsSpecDemo { get; init; }
    public IReadOnlyList<Assignment> Assignments { get; init; } = [];
    public IReadOnlyList<string> Obstacles { get; init; } = [];
    public JsonElement Data { get; init; }
    public JsonElement Dates { get; init; }
}

public record RequestAssignment(Request Request, Assignment Assignment);
public record ViewedRequest(Request Request, DateTime ViewedUtc);
public record WorkbenchProfile(int? UserId, string Login, string Name, bool AmbiguousName,
    bool? AcrsActive, bool? ErnieDisabled, string? DefaultSystem, string? UserType,
    string? Email, string? Phone, string? EmployeeId, string? Notes);

public class Requests
{
    private const string ReviewStatus = "Pending Programming Peer Review";
    private readonly JsonElement[] users;
    private readonly JsonElement[] ernieUsers;

    public List<Request> All { get; }
    public IReadOnlyList<Request> Fixture { get; }
    public IReadOnlyList<RequestAssignment> CurrentAssignments { get; }
    public IReadOnlyList<RequestAssignment> AssociatedAssignments { get; }
    public IReadOnlyList<Request> CurrentWork { get; }
    public IReadOnlyList<Request> ActiveWork { get; }
    public IReadOnlyList<Request> AssociatedWork { get; }
    public IReadOnlyList<Request> PeerReviewQueue { get; }
    public IReadOnlyList<ViewedRequest> RecentlyViewed { get; }
    public string Login { get; }
    public string UserName { get; }
    public string Email { get; }
    public WorkbenchProfile Profile { get; }
    public JsonElement OwnErnie => FindErnie(Login);
    public DateTime Today { get; }
    public DateTime AnchorUtc { get; }
    /// <summary>Counted data-quality notes (skipped rows, coerced values, unavailable files). Empty when the data is clean.</summary>
    public IReadOnlyList<string> Warnings { get; }
    /// <summary>Source files or tables that could not be read at all.</summary>
    public IReadOnlyList<string> UnavailableTables { get; }

    private readonly Func<string, IReadOnlyList<JsonElement>> acrsRows;
    public bool IsFixture { get; }

    public IReadOnlyList<JsonElement> AcrsRows(string table) => acrsRows(table);

    public Requests(string root) : this(ReadFixture(root, false)) { }
    /// <summary>Loads the packaged sample; with <paramref name="sampleEdits"/> the ACRS tables edited in the app (SampleEdits) replace the packaged ones.</summary>
    public Requests(string root, bool sampleEdits) : this(ReadFixture(root, sampleEdits)) { }

    private Requests(Snapshot snapshot)
        : this(snapshot.Acrs, snapshot.Ernie, snapshot.Login, snapshot.Local, snapshot.Utc, snapshot.UserName,
            snapshot.Warnings, snapshot.Unavailable) { }

    internal Requests(Func<string, IReadOnlyList<JsonElement>> acrs, JsonElement[] ernie, string login,
        DateTime local, DateTime utc, string? fixtureName = null,
        IReadOnlyList<string>? loadWarnings = null, IReadOnlyList<string>? unavailable = null)
    {
        var guard = new RowGuard();
        var guarded = guard.CleanAll(acrs);
        acrsRows = table => guarded.GetValueOrDefault(table) ?? [];
        ernie = guard.CleanErnie(ernie);
        login ??= "";
        ILookup<int, JsonElement> ByRequest(string table) => AcrsRows(table).ToLookup(row => Number(row, "intSysId"));

        IsFixture = fixtureName is not null;
        Login = login;
        Today = local;
        AnchorUtc = utc;
        users = AcrsRows("tblUsers").ToArray();
        ernieUsers = ernie;
        if (fixtureName is not null && string.IsNullOrWhiteSpace(fixtureName))
            fixtureName = "Unknown user";
        Profile = ResolveProfile(Login);
        UserName = fixtureName ?? Profile.Name;
        Email = Profile.Email ?? "";

        var assignments = ByRequest("tblRequestAssignments");
        var history = ByRequest("tblHistory");
        var milestones = ByRequest("tblRequestMilestones");
        var dates = ByRequest("tblRequestDateTime");
        var obstacles = ByRequest("tblObstacles");
        var byInternalId = new Dictionary<int, Request>();
        int quarantined = 0;
        Request Build(JsonElement row)
        {
            int internalId = Number(row, "intSysId");
            var roles = assignments[internalId].Select(a => new Assignment(String(a, "usrName"),
                String(a, "role"), Date(a, "dueDate"), Bool(a, "currentRole") == true)).ToArray();
            var myRole = roles.Where(IsMine).OrderByDescending(a => a.Current).FirstOrDefault();
            var implemented = Date(row, "dateImplemented");
            var status = String(row, "status");
            var closed = String(row, "reqState") == "Closed";
            bool peerReview = !closed && status == ReviewStatus;
            var requestMilestones = milestones[internalId].OrderBy(m => Date(m, "enteredDateGMT")).ToArray();
            var reviewSince = peerReview
                ? requestMilestones.Where(m => String(m, "status") == ReviewStatus).Select(m => Date(m, "enteredDateGMT")).LastOrDefault()
                : null;
            var timeline = requestMilestones.Select(m => (At: Date(m, "enteredDateGMT"),
                    Detail: $"Milestone · {String(m, "status")} · {String(m, "environment")}"))
                .Concat(history[internalId].Select(h => (At: Date(h, "dateEnteredGMT"),
                    Detail: $"{String(h, "noteType")} · {String(h, "enteredBy")} · {String(h, "note")}")))
                .OrderByDescending(e => e.At)
                .Select(e => $"{e.At:yyyy-MM-dd HH:mm} UTC · {e.Detail}").ToList();

            return new Request(Number(row, "reqId"), String(row, "simpleDesc"), status,
                Nonempty(String(row, "programmer")) ?? "Unassigned", myRole?.Role ?? roles.FirstOrDefault(a => a.Current)?.Role ?? "",
                Date(row, "targetDate"), String(row, "system"), String(row, "detailDesc"),
                myRole is not null && !implemented.HasValue, myRole is not null, peerReview, closed, timeline)
            {
                Environment = String(row, "environment"),
                AssignedTo = String(row, "assignedTo"),
                Implemented = implemented,
                ReviewSinceUtc = reviewSince,
                ReviewWaitingDays = reviewSince.HasValue ? (int)Math.Floor((AnchorUtc - reviewSince.Value).TotalDays) : null,
                Reviewer = roles.FirstOrDefault(a => a.Role == "Programmer Peer Reviewer")?.UserName,
                Assignments = roles,
                Obstacles = obstacles[internalId].Select(o => $"{String(o, "status")} · {String(o, "obstacleDesc")}").ToArray(),
                Data = row,
                Dates = dates[internalId].FirstOrDefault()
            };
        }

        foreach (var row in AcrsRows("tblRequests"))
        {
            try { byInternalId[Number(row, "intSysId")] = Build(row); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { quarantined++; }
        }
        var knownRequests = byInternalId.Keys.ToHashSet();
        foreach (var table in RowGuard.ChildTables)
        {
            var orphans = AcrsRows(table).Count(row => !knownRequests.Contains(Number(row, "intSysId")));
            if (orphans > 0)
                guard.Note(table, "{0} row(s) reference an unknown request (intSysId) and are not shown", orphans);
        }
        if (quarantined > 0)
            guard.Note("tblRequests", "{0} request(s) could not be built and were quarantined", quarantined);

        Fixture = byInternalId.Values.OrderBy(r => r.Id).ToArray();
        All = [.. Fixture];
        if (IsFixture && All.All(r => r.Id != 20500))
        {
            All.Add(new Request(20500, "Run Phase III review process prompt", "Programming In Progress",
                "Miguel Alonso", "Programmer", new DateTime(2026, 12, 23), "ERNIE Web",
                "Specification example from 2026-12-18.", true, true, false, false,
                ["2026-12-18 · ACRS snapshot · Programming In Progress · Programmer (current)"])
            {
                Environment = "Programming",
                AssignedTo = "Miguel Alonso",
                Assignments = [new("Miguel Alonso", "Programmer", null, true)],
                IsSpecDemo = true
            });
        }

        AssociatedAssignments = Fixture.SelectMany(r => r.Assignments.Where(IsMine)
            .Select(a => new RequestAssignment(r, a))).ToArray();
        CurrentAssignments = AssociatedAssignments.Where(x => !x.Request.Implemented.HasValue)
            .OrderByDescending(x => x.Assignment.Current).ThenBy(x => x.Request.Target).ThenBy(x => x.Request.Id).ToArray();
        CurrentWork = CurrentAssignments.Select(x => x.Request).DistinctBy(r => r.Id).ToArray();
        ActiveWork = CurrentAssignments.Where(pair => pair.Assignment.Current && !pair.Request.Closed)
            .Select(pair => pair.Request).DistinctBy(request => request.Id).ToArray();
        AssociatedWork = AssociatedAssignments.Select(x => x.Request).DistinctBy(r => r.Id).ToArray();
        PeerReviewQueue = Fixture.Where(r => r.PeerReview).OrderByDescending(r => r.ReviewWaitingDays).ThenBy(r => r.Id).ToArray();
        RecentlyViewed = AcrsRows("tblUserMRV").Where(row => Number(row, "usrId") == Profile.UserId)
            .Where(row => byInternalId.ContainsKey(Number(row, "intSysId")))
            .Where(row => Date(row, "lastViewedGMT").HasValue)
            .Select(row => new ViewedRequest(byInternalId[Number(row, "intSysId")], Date(row, "lastViewedGMT")!.Value))
            .OrderByDescending(row => row.ViewedUtc).ThenBy(row => row.Request.Id).ToArray();
        Warnings = [.. (loadWarnings ?? []), .. guard.Summaries()];
        UnavailableTables = unavailable ?? [];
    }

    private sealed record Snapshot(Func<string, IReadOnlyList<JsonElement>> Acrs,
        JsonElement[] Ernie, string Login, string UserName, DateTime Local, DateTime Utc,
        IReadOnlyList<string> Warnings, IReadOnlyList<string> Unavailable);

    private static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static Snapshot ReadFixture(string root, bool sampleEdits)
    {
        var warnings = new List<string>();
        var unavailable = new List<string>();

        JsonElement? Read(string label, params string[] path)
        {
            try
            {
                var file = Path.Combine([root, "json", .. path]);
                if (sampleEdits && path.Length == 2 && path[0] == "acrs")
                {
                    var resolved = SampleEdits.Resolve(Path.GetFileNameWithoutExtension(path[1]), file);
                    if (resolved != file) warnings.Add($"Sample edits · {path[1]} · loaded from the local edited copy");
                    file = resolved;
                }
                using var document = JsonDocument.Parse(File.ReadAllText(file), Lenient);
                return document.RootElement.Clone();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                unavailable.Add(label);
                warnings.Add($"Source unavailable · {label} · {(ex is FileNotFoundException or DirectoryNotFoundException ? "file is missing" : ex is JsonException ? "not valid JSON" : "cannot be read")}");
                return null;
            }
        }

        JsonElement[] Rows(string label, params string[] path)
        {
            if (Read(label, path) is not { } element)
                return [];
            if (element.ValueKind != JsonValueKind.Array)
            {
                unavailable.Add(label);
                warnings.Add($"Source unavailable · {label} · expected a JSON array but found {element.ValueKind}");
                return [];
            }
            return element.EnumerateArray().ToArray();
        }

        var fixtures = new Dictionary<string, JsonElement[]>(StringComparer.Ordinal);
        try
        {
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "json", "acrs"), "*.json"))
            {
                var table = Path.GetFileNameWithoutExtension(path);
                fixtures[table] = Rows($"acrs/{table}.json", "acrs", table + ".json");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            unavailable.Add("acrs");
            warnings.Add("Source unavailable · acrs folder · cannot be read");
        }
        foreach (var required in RowGuard.KnownTables)
            if (!fixtures.ContainsKey(required) && !unavailable.Contains("acrs"))
            {
                unavailable.Add($"acrs/{required}.json");
                warnings.Add($"Source unavailable · acrs/{required}.json · file is missing");
            }

        var ernie = Rows("ernie/tblUserNew.json", "ernie", "tblUserNew.json");
        var manifest = Read("manifest.json", "manifest.json") ?? default;
        if (manifest.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined))
        {
            unavailable.Add("manifest.json");
            warnings.Add($"Source unavailable · manifest.json · expected a JSON object but found {manifest.ValueKind}");
            manifest = default;
        }
        else if (manifest.ValueKind == JsonValueKind.Undefined && !unavailable.Contains("manifest.json"))
            unavailable.Add("manifest.json");
        var identity = Field(manifest, "currentUser");
        var login = String(identity, "login");
        if (login.Length == 0)
        {
            login = "UNKNOWN\\unknown";
            if (!unavailable.Contains("manifest.json")) unavailable.Add("manifest.json");
            warnings.Add("Source unavailable · manifest.json · current user is missing; using a placeholder identity");
        }
        var name = String(identity, "usrName");
        var local = Date(manifest, "anchorLocalTime");
        var utc = Date(manifest, "anchorUtc");
        if (!local.HasValue || !utc.HasValue)
        {
            warnings.Add("Source unavailable · manifest.json · anchor time is missing or invalid; using the current time");
            utc = DateTime.UtcNow;
            local = DateTime.Now;
        }
        return new(table => fixtures.GetValueOrDefault(table) ?? [], ernie, login,
            name.Length == 0 ? "Unknown user" : name, local.Value, utc.Value, warnings, unavailable);
    }

    public WorkbenchProfile ResolveProfile(string login)
    {
        var shortLogin = ShortLogin(login);
        var acrs = users.FirstOrDefault(row => EqualsIgnoreCase(String(row, "loginName"), login));
        if (acrs.ValueKind == JsonValueKind.Undefined)
        {
            var matches = users.Where(row =>
            {
                var candidate = String(row, "loginName");
                return (!login.Contains('\\') || !candidate.Contains('\\')) &&
                    EqualsIgnoreCase(ShortLogin(candidate), shortLogin);
            }).Take(2).ToArray();
            if (matches.Length == 1)
                acrs = matches[0];
        }

        var ernie = FindErnie(login);
        var name = Nonempty(String(acrs, "usrName")) ??
            $"{String(ernie, "UserFirstName")} {String(ernie, "UserLastName")}".Trim();
        var myProfile = EqualsIgnoreCase(login, Login) ||
            (!login.Contains('\\') && EqualsIgnoreCase(shortLogin, ShortLogin(Login)));

        return new WorkbenchProfile(acrs.ValueKind == JsonValueKind.Undefined ? null : Number(acrs, "usrId"),
            Nonempty(String(acrs, "loginName")) ?? login, name,
            users.Count(row => EqualsIgnoreCase(String(row, "usrName"), name)) > 1,
            Bool(acrs, "active"), Bool(ernie, "DisabledUser"), Nonempty(String(acrs, "defaultSystem")),
            Nonempty(String(ernie, "UserType")),
            myProfile ? Nonempty(String(ernie, "Email")) ?? Nonempty(String(acrs, "usrEMail")) : null,
            myProfile ? Nonempty(String(ernie, "Phone")) : null,
            myProfile ? Nonempty(String(ernie, "AetnaID")) : null,
            myProfile ? Nonempty(String(ernie, "Notes")) : null);
    }

    private JsonElement FindErnie(string login) => ernieUsers.FirstOrDefault(row =>
        EqualsIgnoreCase(String(row, "UserName"), login) ||
        EqualsIgnoreCase(String(row, "UserName"), ShortLogin(login)));

    private bool IsMine(Assignment assignment) => Profile.UserId.HasValue && !Profile.AmbiguousName && EqualsIgnoreCase(assignment.UserName, UserName);
    private static bool EqualsIgnoreCase(string left, string right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
    private static string ShortLogin(string login) => login[(login.LastIndexOf('\\') + 1)..];
    private static string? Nonempty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static JsonElement Field(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) ? value : default;
    private static string String(JsonElement row, string name)
    {
        var value = Field(row, name);
        try
        {
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? "",
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                _ => ""
            };
        }
        catch (InvalidOperationException)
        {
            return "";
        }
    }
    private static int Number(JsonElement row, string name) =>
        RowGuard.ToInt(Field(row, name)) ?? 0;
    private static bool? Bool(JsonElement row, string name) => Field(row, name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    private static DateTime? Date(JsonElement row, string name) =>
        DateTime.TryParse(String(row, name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
            && RowGuard.InRange(date) ? date : null;
}



/// <summary>
/// Normalizes raw table rows before the rest of the app sees them: drops rows without usable keys,
/// removes duplicate keys (first row wins), coerces mistyped values, nulls impossible dates and caps
/// absurd lengths. Every intervention is counted and surfaced through <see cref="Requests.Warnings"/>.
/// </summary>
internal sealed class RowGuard
{
    internal const int TextLimit = 2000;
    internal const int LongTextLimit = 20000;
    internal static readonly string[] ChildTables =
        ["tblRequestAssignments", "tblRequestDateTime", "tblRequestMilestones", "tblHistory", "tblObstacles"];
    internal static readonly string[] KnownTables =
    [
        "tblUsers", "tblRequests", "tblRequestDateTime", "tblRequestAssignments", "tblRequestMilestones",
        "tblHistory", "tblObstacles", "tblUserMRV", "tblStatus", "tblReportFields", "tblReportDefs", "tblReleases"
    ];

    private sealed record Schema(string[] RequiredInts, string[] OptionalInts, string[] RequiredText,
        string[] UniqueKeys, string? Source);

    private static readonly string[] None = [];
    private static readonly Dictionary<string, Schema> Schemas = new(StringComparer.Ordinal)
    {
        ["tblUsers"] = new(["usrId"], None, None, ["usrId"], null),
        ["tblRequests"] = new(["intSysId", "reqId"], None, None, ["intSysId", "reqId"], "r"),
        ["tblRequestDateTime"] = new(["intSysId"], None, None, ["intSysId"], "dt"),
        ["tblRequestAssignments"] = new(["intSysId"], None, None, None, null),
        ["tblRequestMilestones"] = new(["intSysId"], None, None, None, null),
        ["tblHistory"] = new(["intSysId"], None, None, None, null),
        ["tblObstacles"] = new(["intSysId"], None, None, None, null),
        ["tblUserMRV"] = new(["usrId", "intSysId"], None, None, None, null),
        ["tblStatus"] = new(None, None, None, None, null),
        ["tblReportFields"] = new(None, None, ["fldName"], ["fldName"], null),
        ["tblReportDefs"] = new(["rptId"], ["usrId", "views"], None, ["rptId"], null),
        ["tblReleases"] = new(None, None, ["releaseDesc"], ["releaseDesc"], "rl"),
    };

    private static readonly HashSet<string> LongText = new(StringComparer.OrdinalIgnoreCase)
        { "detailDesc", "note", "obstacleDesc", "rptDef", "description", "Notes" };
    private static readonly Regex SqlColumn = new(@"^(r|dt|rl)\.\[([A-Za-z][A-Za-z0-9]*)\]$", RegexOptions.CultureInvariant);

    private readonly Dictionary<string, Dictionary<string, int>> notes = new(StringComparer.Ordinal);
    private Dictionary<(string Source, string Column), char> catalog = [];

    /// <summary>Adds <paramref name="count"/> to a counted note; <c>{0}</c> in the template is replaced by the total.</summary>
    internal void Note(string table, string template, int count = 1)
    {
        if (!notes.TryGetValue(table, out var byReason))
            notes[table] = byReason = new(StringComparer.Ordinal);
        byReason[template] = byReason.GetValueOrDefault(template) + count;
    }

    internal IReadOnlyList<string> Summaries() => notes
        .SelectMany(table => table.Value.Select(reason =>
            $"Data quality · {table.Key} · {string.Format(CultureInfo.InvariantCulture, reason.Key, reason.Value)}"))
        .OrderBy(line => line, StringComparer.Ordinal).ToArray();

    internal Dictionary<string, IReadOnlyList<JsonElement>> CleanAll(Func<string, IReadOnlyList<JsonElement>> raw)
    {
        var result = new Dictionary<string, IReadOnlyList<JsonElement>>(StringComparer.Ordinal);
        // The field catalog first: it says which request columns are numbers, flags or dates.
        foreach (var table in new[] { "tblReportFields" }.Concat(KnownTables.Where(t => t != "tblReportFields")))
        {
            IReadOnlyList<JsonElement> rows;
            try { rows = raw(table) ?? []; }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Note(table, "source could not be read");
                rows = [];
            }
            result[table] = Clean(table, rows);
            if (table == "tblReportFields")
            {
                catalog = BuildCatalog(result[table]);
                result[table] = AlignCatalogTypes(result[table]);
            }
        }
        return result;
    }

    internal JsonElement[] CleanErnie(JsonElement[]? rows)
    {
        var clean = new List<JsonElement>();
        int dropped = 0;
        foreach (var row in rows ?? [])
            if (Normalize("tblUserNew", row, new Schema(None, None, ["UserName"], None, null)) is { } fixedRow)
                clean.Add(fixedRow);
            else
                dropped++;
        if (dropped > 0)
            Note("tblUserNew", "{0} row(s) skipped: not an object or missing UserName", dropped);
        return clean.ToArray();
    }

    // Two catalog entries pointing at one column must agree on its type, otherwise one of them reads the value as the wrong type.
    private IReadOnlyList<JsonElement> AlignCatalogTypes(IReadOnlyList<JsonElement> fields)
    {
        var aligned = new List<JsonElement>(fields.Count);
        int changed = 0;
        foreach (var field in fields)
        {
            var match = SqlColumn.Match(Text(field, "sqlFldName"));
            var type = Text(field, "fldType");
            if (match.Success && catalog.TryGetValue((match.Groups[1].Value, match.Groups[2].Value), out var expected)
                && type != expected.ToString())
            {
                changed++;
                var node = System.Text.Json.Nodes.JsonNode.Parse(field.GetRawText())!.AsObject();
                node["fldType"] = expected.ToString();
                aligned.Add(JsonSerializer.SerializeToElement(node));
            }
            else
                aligned.Add(field);
        }
        if (changed > 0)
            Note("tblReportFields", "{0} field(s) disagreed with another field on the same column type; the first definition was used", changed);
        return aligned;
    }

    private static Dictionary<(string, string), char> BuildCatalog(IReadOnlyList<JsonElement> fields)
    {
        // Key columns keep the type the schema gives them whatever the catalog claims.
        var map = new Dictionary<(string, string), char>
        {
            [("r", "reqId")] = 'I', [("r", "intSysId")] = 'I', [("dt", "intSysId")] = 'I', [("rl", "releaseDesc")] = 'S'
        };
        foreach (var field in fields)
        {
            var match = SqlColumn.Match(Text(field, "sqlFldName"));
            var type = Text(field, "fldType");
            if (match.Success && type.Length == 1 && "DBIR".Contains(type[0]))
                map.TryAdd((match.Groups[1].Value, match.Groups[2].Value), type[0]);
        }
        return map;
    }

    private static string Text(JsonElement row, string name)
    {
        try
        {
            return row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        }
        catch (InvalidOperationException)
        {
            return "";
        }
    }

    private IReadOnlyList<JsonElement> Clean(string table, IReadOnlyList<JsonElement> rows)
    {
        var schema = Schemas[table];
        var seen = schema.UniqueKeys.ToDictionary(key => key, _ => new HashSet<string>(StringComparer.Ordinal));
        var clean = new List<JsonElement>(rows.Count);
        int invalid = 0, duplicates = 0;
        foreach (var row in rows)
        {
            if (Normalize(table, row, schema) is not { } normalized)
            {
                invalid++;
                continue;
            }
            var keys = schema.UniqueKeys.Select(key => (key, value: UniqueValue(normalized, key))).ToArray();
            if (keys.Any(k => seen[k.key].Contains(k.value)))
            {
                duplicates++;
                continue;
            }
            foreach (var (key, value) in keys)
                seen[key].Add(value);
            clean.Add(normalized);
        }
        if (invalid > 0)
            Note(table, "{0} row(s) skipped: not an object or missing/invalid " + string.Join("/", schema.RequiredInts.Concat(schema.RequiredText)), invalid);
        if (duplicates > 0)
            Note(table, "{0} row(s) skipped: duplicate " + string.Join("/", schema.UniqueKeys) + " (first row kept)", duplicates);
        return clean;
    }

    private static string UniqueValue(JsonElement row, string key)
    {
        if (row.TryGetProperty(key, out var value))
            return value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText();
        return "";
    }

    private JsonElement? Normalize(string table, JsonElement row, Schema schema)
    {
        if (row.ValueKind != JsonValueKind.Object)
            return null;
        try
        {
            var properties = new List<KeyValuePair<string, JsonElement>>();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var property in row.EnumerateObject())
            {
                var name = property.Name;
                var value = property.Value;
                if (index.TryGetValue(name, out var existing))
                    properties[existing] = new(name, value);
                else
                {
                    index[name] = properties.Count;
                    properties.Add(new(name, value));
                }
            }

            int truncated = 0, coerced = 0, badDate = 0;
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var (name, value) in properties)
                {
                    writer.WritePropertyName(name);
                    if (schema.RequiredInts.Contains(name))
                    {
                        if (ToInt(value) is not { } number || (table == "tblRequests" && name == "reqId" && number <= 0))
                            return null;
                        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _))
                            coerced++;
                        writer.WriteNumberValue(number);
                    }
                    else if (schema.OptionalInts.Contains(name))
                    {
                        var number = ToInt(value);
                        if (number is null && value.ValueKind != JsonValueKind.Null)
                            coerced++;
                        writer.WriteNumberValue(number ?? 0);
                    }
                    else if (schema.RequiredText.Contains(name))
                    {
                        var text = value.ValueKind switch
                        {
                            JsonValueKind.String => value.GetString(),
                            JsonValueKind.Number => value.GetRawText(),
                            _ => null
                        };
                        if (string.IsNullOrWhiteSpace(text))
                            return null;
                        writer.WriteStringValue(Cap(name, text, ref truncated));
                    }
                    else if (schema.Source is not null && catalog.TryGetValue((schema.Source, name), out var type))
                        WriteTyped(writer, type, value, ref coerced, ref badDate);
                    else if (value.ValueKind == JsonValueKind.String)
                    {
                        var text = value.GetString() ?? "";
                        if (LooksLikeDateColumn(name))
                            WriteTyped(writer, 'D', value, ref coerced, ref badDate);
                        else
                            writer.WriteStringValue(Cap(name, text, ref truncated));
                    }
                    else if (value.ValueKind == JsonValueKind.Number && LooksLikeDateColumn(name))
                    {
                        badDate++;
                        writer.WriteNullValue();
                    }
                    else
                        value.WriteTo(writer);
                }
                foreach (var required in schema.RequiredInts.Concat(schema.RequiredText).Concat(schema.OptionalInts))
                {
                    if (index.ContainsKey(required))
                        continue;
                    if (schema.OptionalInts.Contains(required))
                    {
                        writer.WriteNumber(required, 0);
                        coerced++;
                    }
                    else
                        return null;
                }
                writer.WriteEndObject();
            }
            if (truncated > 0) Note(table, "{0} text value(s) longer than the display limit were shortened", truncated);
            if (coerced > 0) Note(table, "{0} value(s) had the wrong type and were converted or blanked", coerced);
            if (badDate > 0) Note(table, "{0} date(s) were invalid or out of range and were blanked", badDate);
            using var parsed = JsonDocument.Parse(stream.ToArray());
            return parsed.RootElement.Clone();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException or NotSupportedException)
        {
            // Includes lone surrogates and other text the JSON writer refuses to emit.
            return null;
        }
    }

    private static bool LooksLikeDateColumn(string name) =>
        name.EndsWith("GMT", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Date", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("date", StringComparison.OrdinalIgnoreCase);

    private static string Cap(string name, string text, ref int truncated)
    {
        var limit = LongText.Contains(name) ? LongTextLimit : TextLimit;
        if (text.Length <= limit)
            return text;
        truncated++;
        var cut = limit - 1;
        if (char.IsHighSurrogate(text[cut - 1]))
            cut--;
        return text[..cut] + "…";
    }

    private static void WriteTyped(Utf8JsonWriter writer, char type, JsonElement value, ref int coerced, ref int badDate)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            writer.WriteNullValue();
            return;
        }
        switch (type)
        {
            case 'B':
                if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    writer.WriteBooleanValue(value.GetBoolean());
                else if (ToBool(value) is { } flag) { coerced++; writer.WriteBooleanValue(flag); }
                else { coerced++; writer.WriteNullValue(); }
                break;
            case 'I':
                if (ToInt(value) is { } number)
                {
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _)) coerced++;
                    writer.WriteNumberValue(number);
                }
                else { coerced++; writer.WriteNullValue(); }
                break;
            case 'R':
                if (ToDouble(value) is { } real)
                {
                    if (value.ValueKind != JsonValueKind.Number) coerced++;
                    writer.WriteNumberValue(real);
                }
                else { coerced++; writer.WriteNullValue(); }
                break;
            default:
                if (value.ValueKind == JsonValueKind.String)
                {
                    var text = value.GetString() ?? "";
                    if (value.TryGetDateTime(out var iso))
                    {
                        if (InRange(iso)) writer.WriteStringValue(text);
                        else { badDate++; writer.WriteNullValue(); }
                    }
                    else if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var loose) && InRange(loose))
                    {
                        coerced++;
                        writer.WriteStringValue(loose.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture));
                    }
                    else { badDate++; writer.WriteNullValue(); }
                }
                else { badDate++; writer.WriteNullValue(); }
                break;
        }
    }

    internal static bool InRange(DateTime date) => date.Year is >= 1900 and <= 2999;

    internal static int? ToInt(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                if (value.TryGetInt32(out var whole)) return whole;
                return value.TryGetDouble(out var real) ? FromDouble(real) : null;
            case JsonValueKind.String:
                var text = value.GetString()?.Trim() ?? "";
                if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) return parsed;
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var loose) ? FromDouble(loose) : null;
            default:
                return null;
        }
    }

    private static int? FromDouble(double number) =>
        double.IsFinite(number) && number == Math.Floor(number) && number is >= int.MinValue and <= int.MaxValue ? (int)number : null;

    internal static double? ToDouble(JsonElement value)
    {
        double number;
        var ok = value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDouble(out number),
            JsonValueKind.String => double.TryParse(value.GetString()?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number),
            _ => (number = 0) != 0
        };
        return ok && double.IsFinite(number) ? number : null;
    }

    internal static bool? ToBool(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number when value.TryGetInt32(out var n) => n == 0 ? false : n == 1 ? true : null,
        JsonValueKind.String => value.GetString()?.Trim().ToLowerInvariant() switch
        {
            "true" or "yes" or "y" or "1" or "t" => true,
            "false" or "no" or "n" or "0" or "f" => false,
            _ => null
        },
        _ => null
    };
}
