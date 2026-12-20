using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

namespace Workbench;

/// <param name="Mode">"Live" or "Sandbox".</param>
/// <param name="SqlLogin">Only for the integration tests (Docker has no Windows login). The app uses Integrated Security.</param>
public sealed record SqlWriteOptions(string Server, string Database, string Mode, bool TrustServerCertificate = false,
    string? SqlLogin = null, string? SqlPassword = null);

/// <summary>
/// Writes to ACRS over a separate read-write connection (no ApplicationIntent=ReadOnly). Every operation is ONE transaction,
/// every statement is parameterised, and column names come only from fixed lists in this file, never from user text.
/// Delete is a hard delete of the request and its child rows; the removed rows are first saved to
/// %LOCALAPPDATA%/EWCR/deleted/ so a delete can be reconstructed. Permanent delete is the owner's decision (2026-12-19);
/// a soft delete is not wanted, and the schema has no "deleted" marker anyway.
/// New ids: intSysId and reqId are MAX()+1 over the whole tblRequests table under UPDLOCK,HOLDLOCK, which is how ACRS numbers
/// them (confirmed by the owner, 2026-12-20); a global MAX also keeps the (system, reqId) unique index safe.
/// PENDING: the tblRequestMilestones and tblHistory columns below are guesses; see tests/fixtures/contracts/assumptions.md, section 8.
/// </summary>
public sealed class SqlRequestWriter(SqlWriteOptions options, WriteContext context) : IRequestWriter
{
    private static readonly string[] ChildTables =
        ["tblRequestAssignments", "tblRequestDateTime", "tblRequestMilestones", "tblHistory", "tblObstacles", "tblUserMRV"];
    private const string DraftColumns = "simpleDesc, status, environment, reqState, targetDate, programmer, pgmrPeerReviewer, lead, assignedTo";

    public string Target => $"{options.Server} / {options.Database}";

    private async Task<SqlConnection> ConnectAsync(CancellationToken token)
    {
        if (options.Mode is not ("Live" or "Sandbox")) throw new InvalidOperationException("SQL writes need Live or Sandbox mode.");
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Server);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Database);
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = options.Server,
            InitialCatalog = options.Database,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = options.TrustServerCertificate,
            ApplicationName = "EWCR Workbench (write)",
            ConnectTimeout = 6,
            ConnectRetryCount = 0
        };
        if (options.SqlLogin is null) builder.IntegratedSecurity = true;
        else { builder.UserID = options.SqlLogin; builder.Password = options.SqlPassword ?? ""; }
        try { return await SqlConnector.OpenAsync(builder, options.Server, token); }
        catch (LocalDbUnavailableException ex) { throw new WriteFailedException($"{ex.Status.Problem} Nothing was saved. {ex.Status.Guidance}", ex); }
    }

    private static SqlCommand Cmd(SqlConnection c, SqlTransaction? t, string sql) => new(sql, c, t) { CommandTimeout = 30 };

    private static SqlParameter P(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        if (type == SqlDbType.DateTime2) p.Scale = 0;
        p.Value = value ?? DBNull.Value;
        return p;
    }

    private async Task<T> Run<T>(Func<SqlConnection, SqlTransaction, Task<T>> work, CancellationToken token, int attempts = 1)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await using var connection = await ConnectAsync(token);
                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
                try
                {
                    var result = await work(connection, transaction);
                    await transaction.CommitAsync(token);
                    return result;
                }
                catch
                {
                    if (transaction.Connection is not null) await transaction.RollbackAsync(CancellationToken.None);
                    throw;
                }
            }
            catch (SqlException ex) when (attempt < attempts && ex.Number is 1205 or 2601 or 2627)
            {
                await Task.Delay(150 * attempt, token);
            }
            catch (SqlException ex)
            {
                throw Friendly(ex);
            }
        }
    }

    private static WriteFailedException Friendly(SqlException ex) => ex.Number switch
    {
        229 or 262 or 297 or 300 => new("Your login is not allowed to change this ACRS table. Nothing was saved.", ex),
        1205 => new("ACRS was busy with another change. Nothing was saved; try again.", ex),
        2601 or 2627 => new("That request number was taken by someone else at the same moment. Nothing was saved; try again.", ex),
        -2 => new("ACRS did not answer within 30 seconds. Nothing was saved; try again.", ex),
        2 or 53 or 18456 or 4060 => new("Could not reach ACRS. Nothing was saved.", ex),
        _ => new($"ACRS rejected the change (SQL error {ex.Number}). Nothing was saved.", ex)
    };

    private static async Task<DateTime> NowAsync(SqlConnection c, SqlTransaction t, CancellationToken token)
    {
        using var cmd = Cmd(c, t, "SELECT CAST(SYSUTCDATETIME() AS datetime2(0))");
        return DateTime.SpecifyKind((DateTime)(await cmd.ExecuteScalarAsync(token))!, DateTimeKind.Utc);
    }

    private async Task EnsureStatus(SqlConnection c, SqlTransaction t, string system, string? status, CancellationToken token)
    {
        if (status is null) return;
        using var cmd = Cmd(c, t, "SELECT COUNT(*) FROM dbo.tblStatus WHERE system = @system AND status = @status");
        P(cmd, "@system", SqlDbType.NVarChar, system, 25);
        P(cmd, "@status", SqlDbType.NVarChar, status, 50);
        if ((int)(await cmd.ExecuteScalarAsync(token))! == 0)
            throw new WriteValidationException([new(nameof(RequestDraft.Status), $"'{status}' is not a status of system {system}.")]);
    }

    private static void AddColumnParams(SqlCommand cmd, IReadOnlyDictionary<string, object?> columns)
    {
        foreach (var (name, value) in columns)
        {
            var (type, size) = name switch
            {
                "simpleDesc" => (SqlDbType.NVarChar, 175),
                "status" => (SqlDbType.NVarChar, 50),
                "environment" => (SqlDbType.NVarChar, 15),
                "reqState" => (SqlDbType.NVarChar, 25),
                "targetDate" => (SqlDbType.DateTime2, 0),
                "assignedTo" => (SqlDbType.NVarChar, 150),
                "programmer" or "pgmrPeerReviewer" or "lead" => (SqlDbType.NVarChar, 50),
                _ => throw new InvalidOperationException("Column is not on the write allow-list.")
            };
            P(cmd, "@" + name, type, value, size);
        }
    }

    private static async Task InsertAssignments(SqlConnection c, SqlTransaction t, int id, IEnumerable<AssignmentDraft> rows, CancellationToken token)
    {
        foreach (var a in rows)
        {
            using var cmd = Cmd(c, t, "INSERT INTO dbo.tblRequestAssignments (intSysId, usrName, role, dueDate, currentRole) VALUES (@id, @user, @role, @due, @current)");
            P(cmd, "@id", SqlDbType.Int, id);
            P(cmd, "@user", SqlDbType.NVarChar, WriteRules.Clean(a.UserName), 50);
            P(cmd, "@role", SqlDbType.NVarChar, WriteRules.Clean(a.Role), 50);
            P(cmd, "@due", SqlDbType.DateTime2, a.DueDate?.Date);
            P(cmd, "@current", SqlDbType.Bit, a.Current);
            await cmd.ExecuteNonQueryAsync(token);
        }
    }

    private async Task AddMilestoneAndHistory(SqlConnection c, SqlTransaction t, int id, string? status, string? environment,
        bool milestone, string note, DateTime now, CancellationToken token)
    {
        if (milestone)
        {
            using var m = Cmd(c, t, """
                INSERT INTO dbo.tblRequestMilestones (intSysId, seq, status, environment, enteredDateGMT, enteredBy)
                SELECT @id, ISNULL(MAX(seq), 0) + 1, @status, @environment, @now, @by
                FROM dbo.tblRequestMilestones WITH (UPDLOCK, HOLDLOCK) WHERE intSysId = @id
                """);
            P(m, "@id", SqlDbType.Int, id);
            P(m, "@status", SqlDbType.NVarChar, status, 50);
            P(m, "@environment", SqlDbType.NVarChar, environment, 15);
            P(m, "@now", SqlDbType.DateTime2, now);
            P(m, "@by", SqlDbType.NVarChar, context.Actor, 50);
            await m.ExecuteNonQueryAsync(token);
        }
        using var h = Cmd(c, t, """
            INSERT INTO dbo.tblHistory (intSysId, histId, noteType, dateEnteredGMT, enteredBy, role, note)
            SELECT @id, ISNULL(MAX(histId), 0) + 1, N'Workbench', @now, @by, NULL, @note
            FROM dbo.tblHistory WITH (UPDLOCK, HOLDLOCK)
            """);
        P(h, "@id", SqlDbType.Int, id);
        P(h, "@now", SqlDbType.DateTime2, now);
        P(h, "@by", SqlDbType.NVarChar, context.Actor, 50);
        P(h, "@note", SqlDbType.NVarChar, note);
        await h.ExecuteNonQueryAsync(token);
    }

    public async Task<WriteResult> CreateAsync(RequestDraft draft, CancellationToken token = default)
    {
        WriteRules.ThrowIfInvalid(draft, create: true);
        var columns = draft.Columns();
        var system = WriteRules.Clean(draft.System)!;
        var result = await Run(async (c, t) =>
        {
            var now = await NowAsync(c, t, token);
            await EnsureStatus(c, t, system, columns["status"] as string, token);
            int id, reqId;
            using (var ids = Cmd(c, t, "SELECT ISNULL(MAX(intSysId), 0) + 1, ISNULL(MAX(reqId), 0) + 1 FROM dbo.tblRequests WITH (UPDLOCK, HOLDLOCK)"))
            await using (var r = await ids.ExecuteReaderAsync(token))
            {
                await r.ReadAsync(token);
                id = r.GetInt32(0);
                reqId = r.GetInt32(1);
            }
            using (var insert = Cmd(c, t, $"""
                INSERT INTO dbo.tblRequests (intSysId, system, reqId, version, {DraftColumns}, enteredDateGMT, enteredBy, lastUpdGMT, lastUpdBy)
                VALUES (@id, @system, @reqId, 0, @simpleDesc, @status, @environment, @reqState, @targetDate, @programmer,
                        @pgmrPeerReviewer, @lead, @assignedTo, @now, @by, @now, @by)
                """))
            {
                P(insert, "@id", SqlDbType.Int, id);
                P(insert, "@system", SqlDbType.NVarChar, system, 25);
                P(insert, "@reqId", SqlDbType.Int, reqId);
                AddColumnParams(insert, columns);
                P(insert, "@now", SqlDbType.DateTime2, now);
                P(insert, "@by", SqlDbType.NVarChar, context.Actor, 50);
                await insert.ExecuteNonQueryAsync(token);
            }
            using (var dt = Cmd(c, t, "INSERT INTO dbo.tblRequestDateTime (intSysId) VALUES (@id)"))
            {
                P(dt, "@id", SqlDbType.Int, id);
                await dt.ExecuteNonQueryAsync(token);
            }
            await InsertAssignments(c, t, id, draft.Assignments ?? [], token);
            await AddMilestoneAndHistory(c, t, id, columns["status"] as string, columns["environment"] as string, true,
                $"Workbench created the request ({system}, status '{columns["status"]}').", now, token);
            return new WriteResult(id, reqId, WriteOperation.Create, WriteRules.FieldNames(columns.Keys, draft.Assignments is { Count: > 0 }), now)
                { After = draft.Clone() };
        }, token, attempts: 3);
        return Audited(result);
    }

    public async Task<WriteResult> UpdateAsync(int intSysId, RequestDraft draft, DateTime? expectedLastUpd, CancellationToken token = default)
    {
        WriteRules.ThrowIfInvalid(draft, create: false);
        var after = draft.Columns();
        var result = await Run(async (c, t) =>
        {
            var (system, reqId, before, last, current) = await ReadCurrent(c, t, intSysId, token);
            if (!SameInstant(last, expectedLastUpd)) throw new ConcurrencyException();
            var changed = WriteRules.ChangedColumns(before, after);
            bool assignmentsChanged = draft.Assignments is not null &&
                WriteRules.AssignmentsChanged(current, draft.Assignments);
            if (changed.Count == 0 && !assignmentsChanged)
                return new WriteResult(intSysId, reqId, WriteOperation.Update, [], last, NoChange: true);
            var now = NextStamp(await NowAsync(c, t, token), last);
            if (changed.Contains("status")) await EnsureStatus(c, t, system, after["status"] as string, token);

            var sets = string.Join(", ", changed.Select(name => $"{name} = @{name}")
                .Concat(["lastUpdGMT = @now", "lastUpdBy = @by"]));
            using (var update = Cmd(c, t, $"""
                UPDATE dbo.tblRequests SET {sets}
                WHERE intSysId = @id AND ((lastUpdGMT = @expected) OR (lastUpdGMT IS NULL AND @expected IS NULL))
                """))
            {
                AddColumnParams(update, changed.ToDictionary(n => n, n => after[n]));
                P(update, "@now", SqlDbType.DateTime2, now);
                P(update, "@by", SqlDbType.NVarChar, context.Actor, 50);
                P(update, "@id", SqlDbType.Int, intSysId);
                P(update, "@expected", SqlDbType.DateTime2, last);
                if (await update.ExecuteNonQueryAsync(token) == 0) throw new ConcurrencyException();
            }
            if (assignmentsChanged)
            {
                using var delete = Cmd(c, t, "DELETE FROM dbo.tblRequestAssignments WHERE intSysId = @id");
                P(delete, "@id", SqlDbType.Int, intSysId);
                await delete.ExecuteNonQueryAsync(token);
                await InsertAssignments(c, t, intSysId, draft.Assignments!, token);
            }
            await AddMilestoneAndHistory(c, t, intSysId, after["status"] as string, after["environment"] as string,
                WriteRules.NeedsMilestone(changed), WriteRules.Note("updated the request", before, after, changed, assignmentsChanged), now, token);
            var beforeDraft = WriteRules.ToDraft(system, before, current);
            var afterDraft = draft.Clone();
            afterDraft.System = system;
            afterDraft.Assignments ??= current.Select(a => a.Clone()).ToList();
            return new WriteResult(intSysId, reqId, WriteOperation.Update, WriteRules.FieldNames(changed, assignmentsChanged), now)
                { Before = beforeDraft, After = afterDraft };
        }, token);
        return result.NoChange ? result : Audited(result);
    }

    public async Task<WriteResult> DeleteAsync(int intSysId, DateTime? expectedLastUpd, CancellationToken token = default)
    {
        var result = await Run(async (c, t) =>
        {
            var (system, reqId, values, last, current) = await ReadCurrent(c, t, intSysId, token);
            if (!SameInstant(last, expectedLastUpd)) throw new ConcurrencyException();
            var backup = new JsonObject { ["deletedUtc"] = DateTime.UtcNow, ["deletedBy"] = context.Login, ["intSysId"] = intSysId };
            foreach (var table in new[] { "tblRequests" }.Concat(ChildTables))
                backup[table] = await ReadTable(c, t, table, intSysId, token);
            WriteBackup(reqId, backup);
            foreach (var table in ChildTables)
            {
                using var child = Cmd(c, t, $"DELETE FROM dbo.{table} WHERE intSysId = @id");
                P(child, "@id", SqlDbType.Int, intSysId);
                await child.ExecuteNonQueryAsync(token);
            }
            using var parent = Cmd(c, t, "DELETE FROM dbo.tblRequests WHERE intSysId = @id");
            P(parent, "@id", SqlDbType.Int, intSysId);
            if (await parent.ExecuteNonQueryAsync(token) != 1) throw new ConcurrencyException();
            return new WriteResult(intSysId, reqId, WriteOperation.Delete, ["request", "assignments", "dates", "milestones", "history", "obstacles", "views"], null)
                { Before = WriteRules.ToDraft(system, values, current) };
        }, token);
        return Audited(result);
    }

    private WriteResult Audited(WriteResult result)
    {
        var warning = WriteAudit.Append(context, result.Operation.ToString().ToLowerInvariant(), result.ReqId, result.ChangedFields);
        return result with { Warning = warning, Login = context.Login, AtUtc = result.LastUpdatedUtc ?? DateTime.UtcNow };
    }

    /// <summary>
    /// lastUpdGMT is datetime2(0): whole seconds. The concurrency token must change on every write, so a second write in the
    /// same second (or a server clock behind the stored stamp) moves it one second past the previous value.
    /// </summary>
    internal static DateTime NextStamp(DateTime now, DateTime? previous) =>
        previous is { } p && Seconds(now) <= Seconds(p) ? Seconds(p).AddSeconds(1) : Seconds(now);

    /// <summary>Exact token match at the column's precision (whole seconds); no tolerance, so distinct stamps never collide.</summary>
    internal static bool SameInstant(DateTime? a, DateTime? b) =>
        a is null && b is null || a is { } x && b is { } y && Seconds(x) == Seconds(y);

    private static DateTime Seconds(DateTime d) => new(d.Ticks - d.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);

    private static async Task<(string System, int ReqId, Dictionary<string, object?> Values, DateTime? Last, List<AssignmentDraft> Assignments)>
        ReadCurrent(SqlConnection c, SqlTransaction t, int id, CancellationToken token)
    {
        string system; int reqId; DateTime? last;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        using (var cmd = Cmd(c, t, $"SELECT system, reqId, lastUpdGMT, {DraftColumns} FROM dbo.tblRequests WITH (UPDLOCK, HOLDLOCK) WHERE intSysId = @id"))
        {
            P(cmd, "@id", SqlDbType.Int, id);
            await using var r = await cmd.ExecuteReaderAsync(token);
            if (!await r.ReadAsync(token)) throw new RequestNotFoundException();
            system = r.GetString(0);
            reqId = r.GetInt32(1);
            last = r.IsDBNull(2) ? null : DateTime.SpecifyKind(r.GetDateTime(2), DateTimeKind.Utc);
            for (int i = 3; i < r.FieldCount; i++)
                values[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
        }
        var rows = new List<AssignmentDraft>();
        using (var cmd = Cmd(c, t, "SELECT usrName, role, dueDate, currentRole FROM dbo.tblRequestAssignments WHERE intSysId = @id"))
        {
            P(cmd, "@id", SqlDbType.Int, id);
            await using var r = await cmd.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token))
                rows.Add(new() { UserName = r.GetString(0), Role = r.GetString(1),
                    DueDate = r.IsDBNull(2) ? null : r.GetDateTime(2), Current = !r.IsDBNull(3) && r.GetBoolean(3) });
        }
        return (system, reqId, values, last, rows);
    }

    private static async Task<JsonArray> ReadTable(SqlConnection c, SqlTransaction t, string table, int id, CancellationToken token)
    {
        using var cmd = Cmd(c, t, $"SELECT * FROM dbo.{table} WHERE intSysId = @id");
        P(cmd, "@id", SqlDbType.Int, id);
        await using var r = await cmd.ExecuteReaderAsync(token);
        var rows = new JsonArray();
        while (await r.ReadAsync(token))
        {
            var row = new JsonObject();
            for (int i = 0; i < r.FieldCount; i++)
                row[r.GetName(i)] = r.IsDBNull(i) ? null : JsonSerializer.SerializeToNode(r.GetValue(i));
            rows.Add(row);
        }
        return rows;
    }

    private void WriteBackup(int reqId, JsonObject backup)
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(context.AuditPath)!, "deleted");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, $"{reqId}-{DateTime.UtcNow:yyyyMMddHHmmss}.json"),
                backup.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WriteFailedException("Could not save the safety copy of the request, so nothing was deleted.", ex);
        }
    }

    public Task<IReadOnlyList<string>> SystemsAsync(CancellationToken token = default) =>
        ReadList("SELECT DISTINCT system FROM dbo.tblStatus ORDER BY system", null, token);

    public Task<IReadOnlyList<string>> StatusesAsync(string system, CancellationToken token = default) =>
        ReadList("SELECT status FROM dbo.tblStatus WHERE system = @system ORDER BY orderBy, status", system, token);

    public Task<IReadOnlyList<string>> UserNamesAsync(CancellationToken token = default) =>
        ReadList("SELECT DISTINCT usrName FROM dbo.tblUsers WHERE active = 1 AND usrName IS NOT NULL ORDER BY usrName", null, token);

    private async Task<IReadOnlyList<string>> ReadList(string sql, string? system, CancellationToken token)
    {
        try
        {
            await using var connection = await ConnectAsync(token);
            using var cmd = Cmd(connection, null, sql);
            if (system is not null) P(cmd, "@system", SqlDbType.NVarChar, system, 25);
            await using var r = await cmd.ExecuteReaderAsync(token);
            var list = new List<string>();
            while (await r.ReadAsync(token)) list.Add(r.GetString(0));
            return list;
        }
        catch (SqlException ex) { throw Friendly(ex); }
    }
}
