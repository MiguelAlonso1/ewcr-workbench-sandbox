using Microsoft.Data.SqlClient;
using Workbench.TestSupport;
using Xunit;

namespace Workbench.Checks;

/// <summary>
/// Isolated mode (preferred): WORKBENCH_SQL_TEST=1 and WORKBENCH_SQL_ISOLATED=1. The run creates its own EwcrTest_Acrs_* and
/// EwcrTest_Ernie_* databases from tests/fixtures/sql on WORKBENCH_SQL_SERVER (default (localdb)\MSSQLLocalDB on Windows), using
/// integrated authentication or WORKBENCH_SQL_USER/WORKBENCH_SQL_PASSWORD, and drops only those databases afterwards.
/// Legacy mode: WORKBENCH_SQL_TEST=1, WORKBENCH_SQL_SERVER (e.g. 127.0.0.1,14333), WORKBENCH_SQL_PASSWORD (SA) and optionally
/// WORKBENCH_SQL_DATABASE (default EwcrMockAcrs) against a database you loaded yourself; it writes data, so use a throwaway database.
/// Without these variables the SQL tests are reported as Skipped.
/// </summary>
public sealed class SqlWriteTests : IClassFixture<SqlTestTarget>, IDisposable
{
    private readonly SqlTestTarget target;
    private readonly string folder = Directory.CreateTempSubdirectory("ewcr-sql-").FullName;
    private string AuditPath => Path.Combine(folder, "writes.jsonl");

    public SqlWriteTests(SqlTestTarget target) => this.target = target;

    private SqlRequestWriter Writer() => new(new("" + target.Server, target.Database, "Sandbox", true, target.User, target.Password),
        new("Sandbox", target.Server!, target.Database, @"AETH\N900001", "Test Developer", AuditPath));

    public void Dispose() => Directory.Delete(folder, true);

    private static RequestDraft Draft(string desc = "SQL test request") => new()
    {
        System = "ERNIE Web", SimpleDesc = desc, Status = "Pending Programming", Environment = "Programming",
        Programmer = "Test Developer", TargetDate = new DateTime(2027, 1, 15),
        Assignments = [new() { UserName = "Test Developer", Role = "Programmer", Current = true, DueDate = new DateTime(2027, 1, 10) }]
    };

    private async Task<List<object?[]>> Query(string sql, params (string, object)[] args)
    {
        await using var c = new SqlConnection(target.ConnectionString);
        await c.OpenAsync();
        using var cmd = new SqlCommand(sql, c);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        await using var r = await cmd.ExecuteReaderAsync();
        var rows = new List<object?[]>();
        while (await r.ReadAsync()) { var row = new object?[r.FieldCount]; r.GetValues(row!); rows.Add(row.Select(v => v is DBNull ? null : v).ToArray()); }
        return rows;
    }

    [SqlFact]
    public async Task CreateUpdateDeleteWithHistoryMilestonesAndConcurrency()
    {
        var writer = Writer();
        int before = (int)(await Query("SELECT COUNT(*) FROM dbo.tblRequests"))[0][0]!;

        var created = await writer.CreateAsync(Draft("x'; DROP TABLE tblRequests;--"));
        Assert.Equal(before + 1, (int)(await Query("SELECT COUNT(*) FROM dbo.tblRequests"))[0][0]!);
        var row = (await Query("SELECT simpleDesc, status, reqState, enteredBy, lastUpdGMT FROM dbo.tblRequests WHERE intSysId=@i", ("@i", created.IntSysId)))[0];
        Assert.Equal("x'; DROP TABLE tblRequests;--", row[0]);
        Assert.Equal("Open", row[2]);
        Assert.Equal("Test Developer", row[3]);
        Assert.Single(await Query("SELECT 1 FROM dbo.tblRequestDateTime WHERE intSysId=@i", ("@i", created.IntSysId)));
        Assert.Single(await Query("SELECT 1 FROM dbo.tblRequestAssignments WHERE intSysId=@i", ("@i", created.IntSysId)));
        Assert.Single(await Query("SELECT 1 FROM dbo.tblRequestMilestones WHERE intSysId=@i", ("@i", created.IntSysId)));

        // second create gets the next number
        var second = await writer.CreateAsync(Draft("second"));
        Assert.Equal(created.ReqId + 1, second.ReqId);

        // update: status change -> milestone + history, lastUpd moves
        var edit = Draft("renamed"); edit.Status = "Pending Test"; edit.Environment = "Test";
        edit.Assignments!.Add(new() { UserName = "José Muñoz", Role = "Lead" });
        var updated = await writer.UpdateAsync(created.IntSysId, edit, created.LastUpdatedUtc);
        Assert.Equal(["simpleDesc", "status", "environment", "assignments"], updated.ChangedFields);
        Assert.Equal(2, (await Query("SELECT 1 FROM dbo.tblRequestMilestones WHERE intSysId=@i", ("@i", created.IntSysId))).Count);
        Assert.Equal(2, (await Query("SELECT 1 FROM dbo.tblRequestAssignments WHERE intSysId=@i", ("@i", created.IntSysId))).Count);
        var notes = await Query("SELECT noteType, note, enteredBy FROM dbo.tblHistory WHERE intSysId=@i ORDER BY histId", ("@i", created.IntSysId));
        Assert.Equal("Workbench", notes.Last()[0]);
        Assert.Contains("'Pending Programming' -> 'Pending Test'", (string)notes.Last()[1]!);

        Assert.Equal("x'; DROP TABLE tblRequests;--", updated.Before!.SimpleDesc);
        Assert.Equal("Pending Programming", updated.Before.Status);
        Assert.Equal("Pending Test", updated.After!.Status);
        Assert.Single(updated.Before.Assignments!); Assert.Equal(2, updated.After.Assignments!.Count);
        Assert.Equal(@"AETH\N900001", updated.Login);

        // conflict: stale token must not write
        await Assert.ThrowsAsync<ConcurrencyException>(() => writer.UpdateAsync(created.IntSysId, Draft("stale"), created.LastUpdatedUtc!.Value.AddHours(-1)));
        await Assert.ThrowsAsync<ConcurrencyException>(() => writer.DeleteAsync(created.IntSysId, created.LastUpdatedUtc!.Value.AddHours(-1)));
        Assert.Equal("renamed", (await Query("SELECT simpleDesc FROM dbo.tblRequests WHERE intSysId=@i", ("@i", created.IntSysId)))[0][0]);

        // someone else changes the row between load and save
        await Query("UPDATE dbo.tblRequests SET lastUpdGMT = DATEADD(second, 5, lastUpdGMT) WHERE intSysId=@i", ("@i", created.IntSysId));
        await Assert.ThrowsAsync<ConcurrencyException>(() => writer.UpdateAsync(created.IntSysId, Draft("lost"), updated.LastUpdatedUtc));

        // validation and unknown status
        var bad = Draft(); bad.Status = "Nope";
        await Assert.ThrowsAsync<WriteValidationException>(() => writer.CreateAsync(bad));
        await Assert.ThrowsAsync<RequestNotFoundException>(() => writer.DeleteAsync(-5, null));

        // delete removes the request and children, keeps a safety copy
        var latest = (DateTime)(await Query("SELECT lastUpdGMT FROM dbo.tblRequests WHERE intSysId=@i", ("@i", created.IntSysId)))[0][0]!;
        await writer.DeleteAsync(created.IntSysId, DateTime.SpecifyKind(latest, DateTimeKind.Utc));
        await writer.DeleteAsync(second.IntSysId, second.LastUpdatedUtc);
        Assert.Equal(before, (int)(await Query("SELECT COUNT(*) FROM dbo.tblRequests"))[0][0]!);
        foreach (var t in new[] { "tblRequestAssignments", "tblRequestDateTime", "tblRequestMilestones", "tblHistory" })
            Assert.Empty(await Query($"SELECT 1 FROM dbo.{t} WHERE intSysId=@i", ("@i", created.IntSysId)));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(folder, "deleted")).Length);
        Assert.Equal(new[] { "create", "create", "update", "delete", "delete" },
            File.ReadAllLines(AuditPath).Select(l => System.Text.Json.JsonDocument.Parse(l).RootElement.GetProperty("op").GetString()!).ToArray());
    }

    [SqlFact]
    public async Task ParallelCreatesGetDistinctNumbers()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Writer().CreateAsync(Draft("parallel " + i))));
        Assert.Equal(8, results.Select(r => r.ReqId).Distinct().Count());
        foreach (var r in results) await Writer().DeleteAsync(r.IntSysId, r.LastUpdatedUtc);
    }

    [Fact]
    public void TestDatabaseGuardOnlyAcceptsThrowawayTargets()
    {
        var local = @"(localdb)\MSSQLLocalDB";
        Assert.True(SqlSources.IsSandbox(new(local, "EwcrTest_Acrs_0123abcd", true), "Acrs"));
        Assert.True(SqlSources.IsSandbox(new(local, "EwcrSqlErnie_" + new string('a', 32), true), "Ernie"));
        Assert.False(SqlSources.IsSandbox(new(local, "EwcrTest_Ernie_0123abcd", true), "Acrs"));
        Assert.False(SqlSources.IsSandbox(new(local, "EwcrTest_Acrs_0123ABCD", true), "Acrs"));
        // a SQL login is only honoured for a test database on a loopback server
        Assert.True(SqlSources.IsSandbox(new("127.0.0.1,14333", "EwcrTest_Acrs_0123abcd", true, "sa", "x"), "Acrs"));
        Assert.False(SqlSources.IsSandbox(new("127.0.0.1,14333", "EwcrTest_Acrs_0123abcd", true), "Acrs"));
        Assert.False(SqlSources.IsSandbox(new("prod-sql.example.com", "EwcrTest_Acrs_0123abcd", true, "sa", "x"), "Acrs"));
        Assert.False(SqlSources.IsSandbox(new("127.0.0.1", "EwcrMockAcrs", true, "sa", "x"), "Acrs"));
        Assert.False(SqlSources.IsSandbox(new("127.0.0.1.evil.example", "EwcrTest_Acrs_0123abcd", true, "sa", "x"), "Acrs"));
    }

    [Fact]
    public async Task UnreachableServerGivesFriendlyError()
    {
        var writer = new SqlRequestWriter(new("127.0.0.1,1", "x", "Sandbox", true, "sa", "x"),
            new("Sandbox", "127.0.0.1,1", "x", "l", "u", AuditPath));
        var ex = await Assert.ThrowsAsync<WriteFailedException>(() => writer.CreateAsync(Draft()));
        Assert.Contains("Nothing was saved", ex.Message);
    }
}

/// <summary>
/// The database the SQL tests run against: freshly created isolated databases (dropped afterwards) or, in legacy mode, the
/// database named by the environment. Does nothing when the SQL tests are not enabled.
/// </summary>
public sealed class SqlTestTarget : IAsyncLifetime
{
    private IsolatedSqlFixture? isolated;
    public string? Server { get; private set; }
    public string Database { get; private set; } = "EwcrMockAcrs";
    public string? User { get; private set; }
    public string? Password { get; private set; }
    public string ConnectionString => isolated is not null ? isolated.ConnectionString(Database)
        : new SqlConnectionStringBuilder { DataSource = Server, InitialCatalog = Database, UserID = User, Password = Password,
            TrustServerCertificate = true, Encrypt = SqlConnectionEncryptOption.Mandatory }.ConnectionString;

    public async Task InitializeAsync()
    {
        if (SqlFactAttribute.SkipReason() is not null) return;
        if (IsolatedSqlFixture.Requested)
        {
            isolated = await IsolatedSqlFixture.CreateAsync();
            (Server, Database, User, Password) = (isolated.Server, isolated.AcrsDatabase, isolated.User, isolated.Password);
        }
        else
        {
            Server = Environment.GetEnvironmentVariable("WORKBENCH_SQL_SERVER");
            Database = Environment.GetEnvironmentVariable("WORKBENCH_SQL_DATABASE") ?? "EwcrMockAcrs";
            User = Environment.GetEnvironmentVariable("WORKBENCH_SQL_USER") ?? "sa";
            Password = Environment.GetEnvironmentVariable("WORKBENCH_SQL_PASSWORD");
        }
    }

    public async Task DisposeAsync()
    {
        if (isolated is not null) await isolated.DisposeAsync();
    }
}

/// <summary>
/// A SQL integration test: reported as Skipped (with the reason) unless WORKBENCH_SQL_TEST=1 and a target is configured
/// (isolated: WORKBENCH_SQL_ISOLATED=1 plus a reachable server setting; legacy: server and password), so a run without a
/// database never counts these as passed.
/// </summary>
public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute() => Skip = SkipReason();

    internal static string? SkipReason()
    {
        if (Environment.GetEnvironmentVariable("WORKBENCH_SQL_TEST") != "1")
            return "SQL integration test: set WORKBENCH_SQL_TEST=1 and WORKBENCH_SQL_ISOLATED=1 (or the legacy server and password variables) to run it.";
        if (IsolatedSqlFixture.Requested)
            return IsolatedSqlFixture.ReadSettings() is null
                ? "Isolated SQL test: set WORKBENCH_SQL_SERVER (default (localdb)\\MSSQLLocalDB on Windows) and, for a SQL login, WORKBENCH_SQL_USER with WORKBENCH_SQL_PASSWORD."
                : null;
        return Environment.GetEnvironmentVariable("WORKBENCH_SQL_SERVER") is null || Environment.GetEnvironmentVariable("WORKBENCH_SQL_PASSWORD") is null
            ? "SQL integration test: set WORKBENCH_SQL_SERVER and WORKBENCH_SQL_PASSWORD, or use WORKBENCH_SQL_ISOLATED=1."
            : null;
    }
}
