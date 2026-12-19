using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Workbench;

// Write contracts for EWCR requests. Only the allow-listed fields below can ever be written; everything else in
// tblRequests stays exactly as ACRS left it.

public sealed class AssignmentDraft
{
    public string UserName { get; set; } = "";
    public string Role { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public bool Current { get; set; }
    public AssignmentDraft Clone() => (AssignmentDraft)MemberwiseClone();
}

/// <summary>The editable part of a request (explicit allow-list). Assignments == null means "leave assignments alone".</summary>
public sealed class RequestDraft
{
    public string System { get; set; } = "";
    public string SimpleDesc { get; set; } = "";
    public string Status { get; set; } = "";
    public string Environment { get; set; } = "";
    public string ReqState { get; set; } = "Open";
    public DateTime? TargetDate { get; set; }
    public string Programmer { get; set; } = "";
    public string PgmrPeerReviewer { get; set; } = "";
    public string Lead { get; set; } = "";
    public string AssignedTo { get; set; } = "";
    public List<AssignmentDraft>? Assignments { get; set; } = [];

    public RequestDraft Clone() => new()
    {
        System = System, SimpleDesc = SimpleDesc, Status = Status, Environment = Environment, ReqState = ReqState,
        TargetDate = TargetDate, Programmer = Programmer, PgmrPeerReviewer = PgmrPeerReviewer, Lead = Lead,
        AssignedTo = AssignedTo, Assignments = Assignments?.Select(a => a.Clone()).ToList()
    };

    public static RequestDraft From(Request request)
    {
        if (!RequestKeys.CanWrite(request))
            throw new InvalidOperationException("This request has no ACRS row and cannot be edited.");
        var row = request.Data;
        string Text(string name) => row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        return new RequestDraft
        {
            System = Text("system"), SimpleDesc = Text("simpleDesc"), Status = Text("status"),
            Environment = Text("environment"), ReqState = Text("reqState"), TargetDate = request.Target,
            Programmer = Text("programmer"), PgmrPeerReviewer = Text("pgmrPeerReviewer"), Lead = Text("lead"),
            AssignedTo = Text("assignedTo"),
            Assignments = request.Assignments.Select(a => new AssignmentDraft
                { UserName = a.UserName, Role = a.Role, DueDate = a.Due, Current = a.Current }).ToList()
        };
    }

    /// <summary>Allow-listed scalar columns (never "system": it is fixed once the request exists), normalised for storage.</summary>
    public IReadOnlyDictionary<string, object?> Columns() => new Dictionary<string, object?>(StringComparer.Ordinal)
    {
        ["simpleDesc"] = WriteRules.Clean(SimpleDesc),
        ["status"] = WriteRules.Clean(Status),
        ["environment"] = WriteRules.Clean(Environment),
        ["reqState"] = WriteRules.Clean(ReqState),
        ["targetDate"] = TargetDate?.Date,
        ["programmer"] = WriteRules.Clean(Programmer),
        ["pgmrPeerReviewer"] = WriteRules.Clean(PgmrPeerReviewer),
        ["lead"] = WriteRules.Clean(Lead),
        ["assignedTo"] = WriteRules.Clean(AssignedTo)
    };
}

public static class RequestKeys
{
    public static bool CanWrite(Request request) =>
        request.Data.ValueKind == JsonValueKind.Object && request.Data.TryGetProperty("intSysId", out var id) &&
        id.ValueKind == JsonValueKind.Number;

    public static int InternalId(Request request) => request.Data.GetProperty("intSysId").GetInt32();

    /// <summary>The optimistic-concurrency token: lastUpdGMT of the row as it was loaded.</summary>
    public static DateTime? LastUpdated(Request request) =>
        request.Data.ValueKind == JsonValueKind.Object && request.Data.TryGetProperty("lastUpdGMT", out var v) &&
        v.ValueKind == JsonValueKind.String &&
        DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
            ? d : null;
}

public enum WriteOperation { Create, Update, Delete }

/// <summary>
/// Outcome of a successful write. Before is null on create, After is null on delete (an update carries both, read inside
/// the same transaction). Login/AtUtc say who wrote and when (UTC, database clock for SQL).
/// </summary>
public sealed record WriteResult(int IntSysId, int ReqId, WriteOperation Operation, IReadOnlyList<string> ChangedFields,
    DateTime? LastUpdatedUtc, bool NoChange = false, string? Warning = null)
{
    public RequestDraft? Before { get; init; }
    public RequestDraft? After { get; init; }
    public string Login { get; init; } = "";
    public DateTime AtUtc { get; init; }
}

public sealed record ValidationIssue(string Field, string Message);

public sealed class WriteValidationException(IReadOnlyList<ValidationIssue> issues)
    : Exception(string.Join(" ", issues.Select(i => i.Message)))
{
    public IReadOnlyList<ValidationIssue> Issues { get; } = issues;
}

public sealed class ConcurrencyException()
    : Exception("Someone changed this request in ACRS; refresh and try again.");

public sealed class RequestNotFoundException()
    : Exception("This request no longer exists in the selected data source; refresh and try again.");

public sealed class WriteFailedException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record WriteContext(string Mode, string Server, string Database, string Login, string UserName, string AuditPath)
{
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EWCR");
    public static string DefaultAuditPath => Path.Combine(DefaultFolder, "writes.jsonl");
    public string Actor => string.IsNullOrWhiteSpace(UserName) ? Login : UserName;
}

public interface IRequestWriter
{
    /// <summary>Human description of what is written to, e.g. "ACRS SERVER / ACRS_DB" or "sample overlay".</summary>
    string Target { get; }
    Task<WriteResult> CreateAsync(RequestDraft draft, CancellationToken token = default);
    Task<WriteResult> UpdateAsync(int intSysId, RequestDraft draft, DateTime? expectedLastUpd, CancellationToken token = default);
    Task<WriteResult> DeleteAsync(int intSysId, DateTime? expectedLastUpd, CancellationToken token = default);
    Task<IReadOnlyList<string>> SystemsAsync(CancellationToken token = default);
    Task<IReadOnlyList<string>> StatusesAsync(string system, CancellationToken token = default);
    Task<IReadOnlyList<string>> UserNamesAsync(CancellationToken token = default);
}

public static class WriteRules
{
    public const int SimpleDescMax = 175, SystemMax = 25, StatusMax = 50, EnvironmentMax = 15, ReqStateMax = 25,
        PersonMax = 50, AssignedToMax = 150, RoleMax = 50, MaxAssignments = 50;
    public static readonly DateTime MinDate = new(2000, 1, 1), MaxDate = new(2100, 12, 31);

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static IReadOnlyList<ValidationIssue> Validate(RequestDraft draft, bool create)
    {
        var issues = new List<ValidationIssue>();
        void Text(string field, string label, string? value, int max, bool required = false)
        {
            var text = Clean(value);
            if (text is null) { if (required) issues.Add(new(field, $"{label} is required.")); return; }
            if (text.Length > max) issues.Add(new(field, $"{label} is too long ({text.Length} of {max} characters)."));
            else if (text.Any(c => char.IsControl(c))) issues.Add(new(field, $"{label} contains control characters."));
        }

        if (create) Text(nameof(draft.System), "System", draft.System, SystemMax, true);
        Text(nameof(draft.SimpleDesc), "Description", draft.SimpleDesc, SimpleDescMax, true);
        Text(nameof(draft.Status), "Status", draft.Status, StatusMax, true);
        Text(nameof(draft.Environment), "Environment", draft.Environment, EnvironmentMax);
        Text(nameof(draft.ReqState), "State", draft.ReqState, ReqStateMax);
        Text(nameof(draft.Programmer), "Programmer", draft.Programmer, PersonMax);
        Text(nameof(draft.PgmrPeerReviewer), "Peer reviewer", draft.PgmrPeerReviewer, PersonMax);
        Text(nameof(draft.Lead), "Lead", draft.Lead, PersonMax);
        Text(nameof(draft.AssignedTo), "Assigned to", draft.AssignedTo, AssignedToMax);
        if (draft.TargetDate is { } target && (target < MinDate || target > MaxDate))
            issues.Add(new(nameof(draft.TargetDate), $"Target date must be between {MinDate:yyyy-MM-dd} and {MaxDate:yyyy-MM-dd}."));

        if (draft.Assignments is { } rows)
        {
            if (rows.Count > MaxAssignments)
                issues.Add(new(nameof(draft.Assignments), $"At most {MaxAssignments} assignments are allowed."));
            var seen = new HashSet<(string, string)>();
            for (int i = 0; i < rows.Count; i++)
            {
                var a = rows[i];
                var field = $"{nameof(draft.Assignments)}[{i}]";
                if (Clean(a.UserName) is null) issues.Add(new(field, $"Assignment {i + 1}: user is required."));
                else if (a.UserName.Trim().Length > PersonMax) issues.Add(new(field, $"Assignment {i + 1}: user is too long (max {PersonMax})."));
                if (Clean(a.Role) is null) issues.Add(new(field, $"Assignment {i + 1}: role is required."));
                else if (a.Role.Trim().Length > RoleMax) issues.Add(new(field, $"Assignment {i + 1}: role is too long (max {RoleMax})."));
                if (a.DueDate is { } due && (due < MinDate || due > MaxDate))
                    issues.Add(new(field, $"Assignment {i + 1}: due date is out of range."));
                if (Clean(a.UserName) is { } u && Clean(a.Role) is { } r &&
                    !seen.Add((u.ToUpperInvariant(), r.ToUpperInvariant())))
                    issues.Add(new(field, $"Assignment {i + 1}: {u} already has the role {r}."));
            }
        }
        return issues;
    }

    public static void ThrowIfInvalid(RequestDraft draft, bool create)
    {
        var issues = Validate(draft, create);
        if (issues.Count > 0) throw new WriteValidationException(issues.ToArray());
    }

    /// <summary>Comparable text form of a column value.</summary>
    public static string? Normalize(object? value) => value switch
    {
        null or DBNull => null,
        DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        string s => Clean(s),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    public static List<string> ChangedColumns(IReadOnlyDictionary<string, object?> before, IReadOnlyDictionary<string, object?> after) =>
        after.Keys.Where(k => !string.Equals(Normalize(before.GetValueOrDefault(k)), Normalize(after[k]), StringComparison.Ordinal)).ToList();

    public static bool AssignmentsChanged(IEnumerable<AssignmentDraft> before, IEnumerable<AssignmentDraft> after)
    {
        static string[] Keys(IEnumerable<AssignmentDraft> rows) => rows
            .Select(a => $"{Clean(a.UserName)}|{Clean(a.Role)}|{a.DueDate:yyyy-MM-dd}|{a.Current}").Order(StringComparer.Ordinal).ToArray();
        return !Keys(before).SequenceEqual(Keys(after));
    }

    public static bool NeedsMilestone(IEnumerable<string> changed) => changed.Any(c => c is "status" or "environment");

    /// <summary>History text. Values are included (this is the in-ACRS note, not the local audit file).</summary>
    public static string Note(string operation, IReadOnlyDictionary<string, object?> before,
        IReadOnlyDictionary<string, object?> after, IReadOnlyList<string> changed, bool assignmentsChanged)
    {
        var text = new StringBuilder($"Workbench {operation}.");
        foreach (var column in changed)
            text.Append($" {column}: '{Normalize(before.GetValueOrDefault(column))}' -> '{Normalize(after[column])}';");
        if (assignmentsChanged) text.Append(" assignments updated;");
        return text.ToString().TrimEnd(';');
    }

    /// <summary>Builds a draft from stored column values (strings / DateTime / null).</summary>
    public static RequestDraft ToDraft(string system, IReadOnlyDictionary<string, object?> v, IEnumerable<AssignmentDraft> assignments)
    {
        string T(string n) => Normalize(v.GetValueOrDefault(n)) ?? "";
        return new RequestDraft
        {
            System = system, SimpleDesc = T("simpleDesc"), Status = T("status"), Environment = T("environment"),
            ReqState = T("reqState"), TargetDate = v.GetValueOrDefault("targetDate") as DateTime?, Programmer = T("programmer"),
            PgmrPeerReviewer = T("pgmrPeerReviewer"), Lead = T("lead"), AssignedTo = T("assignedTo"),
            Assignments = assignments.Select(a => a.Clone()).ToList()
        };
    }

    public static RequestDraft Stored(RequestDraft draft) => draft.Clone();

    public static List<string> FieldNames(IEnumerable<string> columns, bool assignmentsChanged)
    {
        var names = columns.ToList();
        if (assignmentsChanged) names.Add("assignments");
        return names;
    }
}
