using Microsoft.Data.SqlClient;
using Xunit;

namespace Workbench.Checks;

/// <summary>
/// Needs a SQL Server with the EwcrMockAcrs scripts loaded. Run with WORKBENCH_SQL_TEST=1, WORKBENCH_SQL_SERVER (e.g. 127.0.0.1,14333),
/// WORKBENCH_SQL_DATABASE (default EwcrMockAcrs), WORKBENCH_SQL_PASSWORD (SA). Without them the tests pass without running.
/// Writes data, so use a throwaway database only.
/// </summary>
public sealed class SqlWriteTests : IDisposable
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("WORKBENCH_SQL_SERVER");
    private static readonly string Database = Environment.GetEnvironmentVariable("WORKBENCH_SQL_DATABASE") ?? "EwcrMockAcrs";
    private static readonly string? Password = Environment.GetEnvironmentVariable("WORKBENCH_SQL_PASSWORD");

    private readonly string folder = Directory.CreateTempSubdirectory("ewcr-sql-").FullName;
    private string AuditPath => Path.Combine(folder, "writes.jsonl");
    private SqlRequestWriter Writer() => new(new("" + Server, Database, "Sandbox", true, "sa", Password),
        new("Sandbox", Server!, Database, @"AETH\N900001", "Test Developer", AuditPath));

    public void Dispose() => Directory.Delete(folder, true);

    private static RequestDraft Draft(string desc = "SQL test request") => new()
    {
        System = "ERNIE Web", SimpleDesc = desc, Status = "Pending Programming", Environment = "Programming",
        Programmer = "Test Developer", TargetDate = new DateTime(2027, 1, 15),
        Assignments = [new() { UserName = "Test Developer", Role = "Programmer", Current = true, DueDate = new DateTime(2027, 1, 10) }]
    };

    private static async Task<List<object?[]>> Query(string sql, params (string, object)[] args)
    {
        await using var c = new SqlConnection(new SqlConnectionStringBuilder { DataSource = Server, InitialCatalog = Database,
            UserID = "sa", Password = Password, TrustServerCertificate = true, Encrypt = SqlConnectionEncryptOption.Mandatory }.ConnectionString);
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
    public async Task UnreachableServerGivesFriendlyError()
    {
        var writer = new SqlRequestWriter(new("127.0.0.1,1", "x", "Sandbox", true, "sa", "x"),
            new("Sandbox", "127.0.0.1,1", "x", "l", "u", AuditPath));
        var ex = await Assert.ThrowsAsync<WriteFailedException>(() => writer.CreateAsync(Draft()));
        Assert.Contains("Nothing was saved", ex.Message);
    }
}

/// <summary>
/// A SQL integration test: reported as Skipped (with the reason) unless WORKBENCH_SQL_TEST=1 and the server and password
/// variables are set, so a run without a database never counts these as passed.
/// </summary>
public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WORKBENCH_SQL_TEST") != "1"
            || Environment.GetEnvironmentVariable("WORKBENCH_SQL_SERVER") is null
            || Environment.GetEnvironmentVariable("WORKBENCH_SQL_PASSWORD") is null)
            Skip = "SQL integration test: set WORKBENCH_SQL_TEST=1, WORKBENCH_SQL_SERVER and WORKBENCH_SQL_PASSWORD to run it.";
    }
}
