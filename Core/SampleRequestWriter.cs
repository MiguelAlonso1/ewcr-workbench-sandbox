using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Workbench;

/// <summary>
/// Where Sample mode keeps its edits. The shipped fixtures are never touched: the first write copies a table into
/// %LOCALAPPDATA%/EWCR/sample-edits/ and edits the copy. Requests loading the fixtures must call <see cref="Resolve"/>
/// for each table file so an edited table replaces the original one.
/// </summary>
public static class SampleEdits
{
    public static string Folder => Path.Combine(WriteContext.DefaultFolder, "sample-edits");
    public static string Override { get; set; } = "";
    private static string Dir => Override.Length > 0 ? Override : Folder;

    /// <summary>Serialises every sample write and recovery in this process.</summary>
    internal static readonly object Gate = new();
    private const string Journal = "commit.journal";
    private const string Staged = ".staged";

    /// <summary>Overlay path of an ACRS table (e.g. "tblRequests") when it has been edited; otherwise the given fixture path.</summary>
    public static string Resolve(string table, string fixturePath)
    {
        Recover();
        var overlay = Path.Combine(Dir, table + ".json");
        return File.Exists(overlay) ? overlay : fixturePath;
    }

    /// <summary>
    /// Writes every table one operation changed as a single unit. Each table is first written next to its overlay as
    /// "&lt;table&gt;.json.staged"; then a journal naming them is written atomically (temp file + rename). That rename is the
    /// commit point. The staged files are then moved over the overlays and the journal removed. If the process stops
    /// before the journal exists, nothing changed; if it stops after, <see cref="Recover"/> finishes the moves.
    /// </summary>
    internal static void Commit(IReadOnlyDictionary<string, JsonArray> tables)
    {
        if (tables.Count == 0) return;
        Directory.CreateDirectory(Dir);
        foreach (var (table, rows) in tables)
            File.WriteAllText(OverlayPath(table) + Staged, rows.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var journal = Path.Combine(Dir, Journal);
        var temp = journal + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(temp, JsonSerializer.Serialize(tables.Keys.ToArray()));
        File.Move(temp, journal, true);
        Finish(journal);
    }

    /// <summary>Completes a committed operation that was interrupted, or discards staged files of one that never committed.</summary>
    public static void Recover()
    {
        if (!Directory.Exists(Dir)) return;
        lock (Gate)
        {
            var journal = Path.Combine(Dir, Journal);
            if (File.Exists(journal)) { Finish(journal); return; }
            foreach (var stray in Directory.EnumerateFiles(Dir, "*" + Staged)) File.Delete(stray);
        }
    }

    private static void Finish(string journal)
    {
        string[] tables;
        try { tables = JsonSerializer.Deserialize<string[]>(File.ReadAllText(journal)) ?? []; }
        catch (JsonException) { tables = []; }
        foreach (var table in tables)
        {
            if (table.Length == 0 || table.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || table.Contains("..")) continue;
            var staged = OverlayPath(table) + Staged;
            if (File.Exists(staged)) File.Move(staged, OverlayPath(table), true);
        }
        File.Delete(journal);
    }

    public static string OverlayPath(string table) => Path.Combine(Dir, table + ".json");
    public static bool HasEdits => Directory.Exists(Dir) && Directory.EnumerateFiles(Dir, "*.json").Any();

    /// <summary>Removes every sample edit; the next load reads the shipped fixtures again.</summary>
    public static void Reset()
    {
        lock (Gate) { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
    }
}

public sealed class SampleRequestWriter(string fixtureRoot, WriteContext context) : IRequestWriter
{
    private static object Gate => SampleEdits.Gate;
    private static readonly string[] ChildTables =
        ["tblRequestAssignments", "tblRequestDateTime", "tblRequestMilestones", "tblHistory", "tblObstacles", "tblUserMRV"];

    public string Target => "Sample data (local copy, shipped files stay untouched)";

    /// <summary>Tables changed by the operation in progress; written together by <see cref="SampleEdits.Commit"/>.</summary>
    private Dictionary<string, JsonArray>? pending;

    /// <summary>Starts an all-or-nothing operation. Call inside lock (Gate); commit before returning a result.</summary>
    private Unit Begin()
    {
        SampleEdits.Recover();
        pending = [];
        return new Unit(this);
    }

    private sealed class Unit(SampleRequestWriter owner) : IDisposable
    {
        public void Commit() => SampleEdits.Commit(owner.pending ?? []);
        public void Dispose() => owner.pending = null;
    }

    private JsonArray Load(string table)
    {
        if (pending?.TryGetValue(table, out var staged) == true) return staged;
        var path = SampleEdits.Resolve(table, Path.Combine(fixtureRoot, "json", "acrs", table + ".json"));
        return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsArray() : [];
    }

    private void Save(string table, JsonArray rows) =>
        (pending ?? throw new InvalidOperationException("Sample writes must run inside Begin()."))[table] = rows;

    private static string Utc(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd'T'00:00:00", CultureInfo.InvariantCulture);
    private static int Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static JsonNode? Json(object? value) => value switch
    {
        null => null,
        DateTime d => Day(d),
        _ => JsonValue.Create((string)value)
    };

    private static DateTime? Stamp(JsonNode? n) =>
        Str(n) is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    private static Dictionary<string, object?> Current(JsonObject row, IEnumerable<string> names) =>
        names.ToDictionary(n => n, n => n == "targetDate" ? (object?)Stamp(row[n]) : Str(row[n]));

    private static DateTime Now() => DateTime.UtcNow.AddTicks(-(DateTime.UtcNow.Ticks % TimeSpan.TicksPerSecond));

    private void EnsureStatus(string system, string? status)
    {
        if (status is null) return;
        var rows = Load("tblStatus");
        if (rows.Count > 0 && !rows.Any(r => Str(r?["system"]) == system && Str(r?["status"]) == status))
            throw new WriteValidationException([new(nameof(RequestDraft.Status), $"'{status}' is not a status of system {system}.")]);
    }

    private static JsonObject AssignmentRow(int id, AssignmentDraft a) => new()
    {
        ["intSysId"] = id, ["usrName"] = WriteRules.Clean(a.UserName), ["role"] = WriteRules.Clean(a.Role),
        ["dueDate"] = a.DueDate is { } d ? Day(d) : null, ["currentRole"] = a.Current
    };

    private void MilestoneAndHistory(int id, string? status, string? environment, bool milestone, string note, DateTime now)
    {
        if (milestone)
        {
            var milestones = Load("tblRequestMilestones");
            int seq = milestones.Where(m => Int(m?["intSysId"]) == id).Select(m => Int(m?["seq"])).DefaultIfEmpty(0).Max() + 1;
            milestones.Add(new JsonObject { ["intSysId"] = id, ["seq"] = seq, ["status"] = status, ["environment"] = environment,
                ["enteredDateGMT"] = Utc(now), ["enteredBy"] = context.Actor });
            Save("tblRequestMilestones", milestones);
        }
        var history = Load("tblHistory");
        history.Add(new JsonObject { ["intSysId"] = id, ["histId"] = history.Select(h => Int(h?["histId"])).DefaultIfEmpty(0).Max() + 1,
            ["noteType"] = "Workbench", ["dateEnteredGMT"] = Utc(now), ["enteredBy"] = context.Actor, ["role"] = null, ["note"] = note });
        Save("tblHistory", history);
    }

    public Task<WriteResult> CreateAsync(RequestDraft draft, CancellationToken token = default)
    {
        WriteRules.ThrowIfInvalid(draft, create: true);
        var columns = draft.Columns();
        var system = WriteRules.Clean(draft.System)!;
        lock (Gate)
        {
            using var unit = Begin();
            EnsureStatus(system, columns["status"] as string);
            var requests = Load("tblRequests");
            int id = requests.Select(r => Int(r?["intSysId"])).DefaultIfEmpty(700000).Max() + 1;
            int reqId = requests.Select(r => Int(r?["reqId"])).DefaultIfEmpty(90000).Max() + 1;
            var now = Now();
            var row = new JsonObject { ["intSysId"] = id, ["system"] = system, ["reqId"] = reqId, ["version"] = 0 };
            foreach (var (name, value) in columns) row[name] = Json(value);
            row["enteredDateGMT"] = Utc(now); row["enteredBy"] = context.Actor;
            row["lastUpdGMT"] = Utc(now); row["lastUpdBy"] = context.Actor;
            requests.Add(row);
            Save("tblRequests", requests);

            var assignments = Load("tblRequestAssignments");
            foreach (var a in draft.Assignments ?? []) assignments.Add(AssignmentRow(id, a));
            Save("tblRequestAssignments", assignments);
            MilestoneAndHistory(id, columns["status"] as string, columns["environment"] as string, true,
                $"Workbench created the request ({system}, status '{columns["status"]}').", now);
            unit.Commit();
            return Task.FromResult(Audited(new WriteResult(id, reqId, WriteOperation.Create,
                WriteRules.FieldNames(columns.Keys, draft.Assignments is { Count: > 0 }), now)
                { After = draft.Clone() }));
        }
    }

    public Task<WriteResult> UpdateAsync(int intSysId, RequestDraft draft, DateTime? expectedLastUpd, CancellationToken token = default)
    {
        WriteRules.ThrowIfInvalid(draft, create: false);
        var after = draft.Columns();
        lock (Gate)
        {
            using var unit = Begin();
            var requests = Load("tblRequests");
            var row = Find(requests, intSysId);
            var last = Stamp(row["lastUpdGMT"]);
            if (!Same(last, expectedLastUpd)) throw new ConcurrencyException();
            var before = Current(row, after.Keys);
            var changed = WriteRules.ChangedColumns(before, after);
            var assignments = Load("tblRequestAssignments");
            var existing = Existing(assignments, intSysId);
            bool assignmentsChanged = draft.Assignments is not null && WriteRules.AssignmentsChanged(existing, draft.Assignments);
            int reqId = Int(row["reqId"]);
            if (changed.Count == 0 && !assignmentsChanged)
                return Task.FromResult(new WriteResult(intSysId, reqId, WriteOperation.Update, [], last, NoChange: true));
            if (changed.Contains("status")) EnsureStatus(Str(row["system"]) ?? "", after["status"] as string);

            var now = SqlRequestWriter.NextStamp(Now(), last);
            foreach (var name in changed) row[name] = Json(after[name]);
            row["lastUpdGMT"] = Utc(now); row["lastUpdBy"] = context.Actor;
            Save("tblRequests", requests);
            if (assignmentsChanged)
            {
                for (int i = assignments.Count - 1; i >= 0; i--)
                    if (Int(assignments[i]?["intSysId"]) == intSysId) assignments.RemoveAt(i);
                foreach (var a in draft.Assignments!) assignments.Add(AssignmentRow(intSysId, a));
                Save("tblRequestAssignments", assignments);
            }
            MilestoneAndHistory(intSysId, after["status"] as string, after["environment"] as string,
                WriteRules.NeedsMilestone(changed), WriteRules.Note("updated the request", before, after, changed, assignmentsChanged), now);
            unit.Commit();
            return Task.FromResult(Audited(new WriteResult(intSysId, reqId, WriteOperation.Update,
                WriteRules.FieldNames(changed, assignmentsChanged), now)
            {
                Before = WriteRules.ToDraft(Str(row["system"]) ?? "", before, existing),
                After = AfterDraft(draft, Str(row["system"]) ?? "", existing)
            }));
        }
    }

    public Task<WriteResult> DeleteAsync(int intSysId, DateTime? expectedLastUpd, CancellationToken token = default)
    {
        lock (Gate)
        {
            using var unit = Begin();
            var requests = Load("tblRequests");
            var row = Find(requests, intSysId);
            if (!Same(Stamp(row["lastUpdGMT"]), expectedLastUpd)) throw new ConcurrencyException();
            int reqId = Int(row["reqId"]);
            var names = new[] { "simpleDesc", "status", "environment", "reqState", "targetDate", "programmer", "pgmrPeerReviewer", "lead", "assignedTo" };
            var beforeDraft = WriteRules.ToDraft(Str(row["system"]) ?? "", Current(row, names), Existing(Load("tblRequestAssignments"), intSysId));
            requests.Remove(row);
            Save("tblRequests", requests);
            foreach (var table in ChildTables)
            {
                var rows = Load(table);
                for (int i = rows.Count - 1; i >= 0; i--)
                    if (Int(rows[i]?["intSysId"]) == intSysId) rows.RemoveAt(i);
                Save(table, rows);
            }
            unit.Commit();
            return Task.FromResult(Audited(new WriteResult(intSysId, reqId, WriteOperation.Delete,
                ["request", "assignments", "dates", "milestones", "history", "obstacles", "views"], null) { Before = beforeDraft }));
        }
    }

    private static List<AssignmentDraft> Existing(JsonArray assignments, int id) =>
        assignments.Where(a => Int(a?["intSysId"]) == id).Select(a => new AssignmentDraft
            { UserName = Str(a!["usrName"]) ?? "", Role = Str(a["role"]) ?? "", DueDate = Stamp(a["dueDate"]),
              Current = a["currentRole"]?.GetValue<bool>() ?? false }).ToList();

    private static RequestDraft AfterDraft(RequestDraft draft, string system, List<AssignmentDraft> existing)
    {
        var after = draft.Clone();
        after.System = system;
        after.Assignments ??= existing.Select(a => a.Clone()).ToList();
        return after;
    }

    private static JsonObject Find(JsonArray rows, int id) =>
        rows.OfType<JsonObject>().FirstOrDefault(r => Int(r["intSysId"]) == id) ?? throw new RequestNotFoundException();

    private static bool Same(DateTime? a, DateTime? b) => SqlRequestWriter.SameInstant(a, b);

    private WriteResult Audited(WriteResult result)
    {
        var warning = WriteAudit.Append(context, result.Operation.ToString().ToLowerInvariant(), result.ReqId, result.ChangedFields);
        return result with { Warning = warning, Login = context.Login, AtUtc = result.LastUpdatedUtc ?? DateTime.UtcNow };
    }

    public Task<IReadOnlyList<string>> SystemsAsync(CancellationToken token = default) =>
        Task.FromResult<IReadOnlyList<string>>(Load("tblStatus").Select(r => Str(r?["system"]) ?? "").Where(s => s != "").Distinct().Order().ToArray());

    public Task<IReadOnlyList<string>> StatusesAsync(string system, CancellationToken token = default) =>
        Task.FromResult<IReadOnlyList<string>>(Load("tblStatus").Where(r => Str(r?["system"]) == system)
            .OrderBy(r => Int(r?["orderBy"])).Select(r => Str(r?["status"]) ?? "").ToArray());

    public Task<IReadOnlyList<string>> UserNamesAsync(CancellationToken token = default) =>
        Task.FromResult<IReadOnlyList<string>>(Load("tblUsers").Where(r => r?["active"]?.GetValue<bool>() ?? false)
            .Select(r => Str(r?["usrName"]) ?? "").Where(s => s != "").Distinct().Order().ToArray());
}
