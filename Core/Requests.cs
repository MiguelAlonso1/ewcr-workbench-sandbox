using System.Globalization;
using System.Text.Json;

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

    private readonly Func<string, IReadOnlyList<JsonElement>> acrsRows;
    public bool IsFixture { get; }

    public IReadOnlyList<JsonElement> AcrsRows(string table) => acrsRows(table);

    public Requests(string root) : this(ReadFixture(root)) { }

    private Requests(Snapshot snapshot)
        : this(snapshot.Acrs, snapshot.Ernie, snapshot.Login, snapshot.Local, snapshot.Utc, snapshot.UserName) { }

    internal Requests(Func<string, IReadOnlyList<JsonElement>> acrs, JsonElement[] ernie, string login,
        DateTime local, DateTime utc, string? fixtureName = null)
    {
        acrsRows = acrs;
        ILookup<int, JsonElement> ByRequest(string table) => AcrsRows(table).ToLookup(row => Number(row, "intSysId"));

        IsFixture = fixtureName is not null;
        Login = login;
        Today = local;
        AnchorUtc = utc;
        users = AcrsRows("tblUsers").ToArray();
        ernieUsers = ernie;
        Profile = ResolveProfile(Login);
        UserName = fixtureName ?? Profile.Name;
        Email = Profile.Email ?? "";

        var assignments = ByRequest("tblRequestAssignments");
        var history = ByRequest("tblHistory");
        var milestones = ByRequest("tblRequestMilestones");
        var dates = ByRequest("tblRequestDateTime");
        var obstacles = ByRequest("tblObstacles");
        var byInternalId = AcrsRows("tblRequests").ToDictionary(row => Number(row, "intSysId"), row =>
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
        });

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
            .Select(row => new ViewedRequest(byInternalId[Number(row, "intSysId")], Date(row, "lastViewedGMT")!.Value))
            .OrderByDescending(row => row.ViewedUtc).ToArray();
    }

    private sealed record Snapshot(Func<string, IReadOnlyList<JsonElement>> Acrs,
        JsonElement[] Ernie, string Login, string UserName, DateTime Local, DateTime Utc);

    private static Snapshot ReadFixture(string root)
    {
        JsonElement Read(params string[] path)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine([root, "json", .. path])));
            return document.RootElement.Clone();
        }

        var fixtures = new Dictionary<string, JsonElement[]>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "json", "acrs"), "*.json"))
        {
            var table = Path.GetFileNameWithoutExtension(path);
            fixtures.Add(table, Read("acrs", table + ".json").EnumerateArray().ToArray());
        }

        var manifest = Read("manifest.json");
        var identity = manifest.GetProperty("currentUser");
        return new(table => fixtures.GetValueOrDefault(table) ?? [],
            Read("ernie", "tblUserNew.json").EnumerateArray().ToArray(),
            String(identity, "login"), String(identity, "usrName"),
            Date(manifest, "anchorLocalTime")!.Value, Date(manifest, "anchorUtc")!.Value);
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
    private static string String(JsonElement row, string name) =>
        Field(row, name).ValueKind == JsonValueKind.String ? Field(row, name).GetString()! : "";
    private static int Number(JsonElement row, string name) => Field(row, name).GetInt32();
    private static bool? Bool(JsonElement row, string name) => Field(row, name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    private static DateTime? Date(JsonElement row, string name) =>
        DateTime.TryParse(String(row, name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
            ? date
            : null;
}

