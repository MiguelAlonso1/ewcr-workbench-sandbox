using System.Text.Json;
using Xunit;

namespace Workbench.Checks;

[CollectionDefinition("sample-edits", DisableParallelization = true)]
public sealed class SampleEditsCollection;

public sealed class WriteValidationTests
{
    private static RequestDraft Valid() => new() { System = "ERNIE Web", SimpleDesc = "Fix the thing", Status = "Pending Programming" };

    [Fact] public void AcceptsMinimalDraft() => Assert.Empty(WriteRules.Validate(Valid(), true));

    [Fact]
    public void RejectsOverlongAndMissingText()
    {
        var d = Valid(); d.SimpleDesc = new string('x', 176); d.Status = " "; d.Environment = new string('e', 16);
        var fields = WriteRules.Validate(d, true).Select(i => i.Field).ToArray();
        Assert.Contains("SimpleDesc", fields); Assert.Contains("Status", fields); Assert.Contains("Environment", fields);
    }

    [Fact]
    public void RejectsControlCharactersAndBadDates()
    {
        var d = Valid(); d.Lead = "a\u0000b"; d.TargetDate = new DateTime(1850, 1, 1);
        var fields = WriteRules.Validate(d, false).Select(i => i.Field).ToArray();
        Assert.Contains("Lead", fields); Assert.Contains("TargetDate", fields);
    }

    [Fact]
    public void RejectsDuplicateAndIncompleteAssignments()
    {
        var d = Valid();
        d.Assignments = [new() { UserName = "A", Role = "Lead" }, new() { UserName = "a", Role = "lead" }, new() { UserName = "", Role = "x" }];
        Assert.Equal(2, WriteRules.Validate(d, true).Count);
    }

    [Fact]
    public void SystemIsOnlyRequiredOnCreate()
    {
        var d = Valid(); d.System = "";
        Assert.NotEmpty(WriteRules.Validate(d, true));
        Assert.Empty(WriteRules.Validate(d, false));
    }

    [Fact]
    public void ColumnsAreTheAllowList() =>
        Assert.Equal(["simpleDesc", "status", "environment", "reqState", "targetDate", "programmer", "pgmrPeerReviewer", "lead", "assignedTo"],
            Valid().Columns().Keys.ToArray());

    [Fact]
    public void InjectionTextIsJustData()
    {
        var d = Valid(); d.SimpleDesc = "x'; DROP TABLE tblRequests;--";
        Assert.Empty(WriteRules.Validate(d, true));
    }
}

[Collection("sample-edits")]
public sealed class SampleWriterTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ewcr-sample-").FullName;
    private readonly string audit;
    private readonly SampleRequestWriter writer;

    public SampleWriterTests()
    {
        SampleEdits.Override = Path.Combine(folder, "sample-edits");
        audit = Path.Combine(folder, "writes.jsonl");
        writer = new(Fixtures.Root, new("Sample", "", "", @"AETH\N900001", "Test Developer", audit));
    }

    public void Dispose() { SampleEdits.Override = ""; Directory.Delete(folder, true); }

    private static RequestDraft Draft(string desc = "New request") => new()
    {
        System = "ERNIE Web", SimpleDesc = desc, Status = "Pending Programming", Environment = "Programming",
        Programmer = "Test Developer", Assignments = [new() { UserName = "Test Developer", Role = "Programmer", Current = true }]
    };

    private static JsonElement Row(int id)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(SampleEdits.OverlayPath("tblRequests")));
        return doc.RootElement.EnumerateArray().First(r => r.GetProperty("intSysId").GetInt32() == id).Clone();
    }

    [Fact]
    public async Task CreateUpdateDeleteLeaveShippedFixturesUntouched()
    {
        var shipped = File.ReadAllBytes(Path.Combine(Fixtures.Root, "json", "acrs", "tblRequests.json"));
        var created = await writer.CreateAsync(Draft());
        Assert.Equal(90161, created.ReqId);
        Assert.Equal("New request", Row(created.IntSysId).GetProperty("simpleDesc").GetString());

        var edit = Draft("Renamed"); edit.Status = "Pending Test";
        var updated = await writer.UpdateAsync(created.IntSysId, edit, created.LastUpdatedUtc);
        Assert.Contains("status", updated.ChangedFields);
        Assert.Equal("Pending Test", Row(created.IntSysId).GetProperty("status").GetString());

        var deleted = await writer.DeleteAsync(created.IntSysId, updated.LastUpdatedUtc);
        Assert.Equal(WriteOperation.Delete, deleted.Operation);
        Assert.Null(deleted.After);
        Assert.Equal("Renamed", deleted.Before!.SimpleDesc);
        Assert.Equal(@"AETH\N900001", deleted.Login);
        Assert.Null(created.Before);
        Assert.Equal("New request", created.After!.SimpleDesc);
        Assert.Equal("New request", updated.Before!.SimpleDesc);
        Assert.Equal("Renamed", updated.After!.SimpleDesc);
        Assert.Single(updated.After.Assignments!);
        using var doc = JsonDocument.Parse(File.ReadAllText(SampleEdits.OverlayPath("tblRequests")));
        Assert.DoesNotContain(doc.RootElement.EnumerateArray(), r => r.GetProperty("intSysId").GetInt32() == created.IntSysId);
        Assert.Equal(shipped, File.ReadAllBytes(Path.Combine(Fixtures.Root, "json", "acrs", "tblRequests.json")));
    }

    [Fact]
    public async Task StaleTokenIsAConflict()
    {
        var created = await writer.CreateAsync(Draft());
        var next = Draft("Second"); 
        await Assert.ThrowsAsync<ConcurrencyException>(() => writer.UpdateAsync(created.IntSysId, next, created.LastUpdatedUtc!.Value.AddMinutes(-5)));
        await Assert.ThrowsAsync<ConcurrencyException>(() => writer.DeleteAsync(created.IntSysId, null));
    }

    [Fact]
    public async Task UnchangedUpdateWritesNothing()
    {
        var created = await writer.CreateAsync(Draft());
        var result = await writer.UpdateAsync(created.IntSysId, Draft(), created.LastUpdatedUtc);
        Assert.True(result.NoChange);
        Assert.Single(File.ReadAllLines(audit));
    }

    [Fact]
    public async Task UnknownStatusAndMissingRequestAreRejected()
    {
        var bad = Draft(); bad.Status = "Not A Status";
        await Assert.ThrowsAsync<WriteValidationException>(() => writer.CreateAsync(bad));
        await Assert.ThrowsAsync<RequestNotFoundException>(() => writer.DeleteAsync(1, null));
    }

    [Fact]
    public async Task StatusChangeAddsMilestoneAndHistory()
    {
        var created = await writer.CreateAsync(Draft());
        var edit = Draft(); edit.Status = "Pending Test"; edit.Environment = "Test";
        await writer.UpdateAsync(created.IntSysId, edit, created.LastUpdatedUtc);
        using var ms = JsonDocument.Parse(File.ReadAllText(SampleEdits.OverlayPath("tblRequestMilestones")));
        Assert.Equal(2, ms.RootElement.EnumerateArray().Count(m => m.GetProperty("intSysId").GetInt32() == created.IntSysId));
        using var hs = JsonDocument.Parse(File.ReadAllText(SampleEdits.OverlayPath("tblHistory")));
        Assert.Contains(hs.RootElement.EnumerateArray(), h => h.GetProperty("noteType").GetString() == "Workbench" &&
            h.GetProperty("note").GetString()!.Contains("'Pending Programming' -> 'Pending Test'"));
    }

    [Fact]
    public async Task AuditHoldsFieldNamesNeverValues()
    {
        var created = await writer.CreateAsync(Draft("secret description text"));
        await writer.DeleteAsync(created.IntSysId, created.LastUpdatedUtc);
        var text = File.ReadAllText(audit);
        Assert.DoesNotContain("secret description text", text);
        var lines = File.ReadAllLines(audit).Select(l => JsonDocument.Parse(l).RootElement).ToArray();
        Assert.Equal(new[] { "create", "delete" }, lines.Select(l => l.GetProperty("op").GetString()!).ToArray());
        Assert.Equal(created.ReqId, lines[0].GetProperty("reqId").GetInt32());
        Assert.Contains("simpleDesc", lines[0].GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
    }

    [Fact]
    public async Task ResetRemovesEdits()
    {
        await writer.CreateAsync(Draft());
        Assert.True(SampleEdits.HasEdits);
        SampleEdits.Reset();
        Assert.False(SampleEdits.HasEdits);
        Assert.Equal("fixtures", Path.GetFileName(Fixtures.Root));
        Assert.Equal(Path.Combine(Fixtures.Root, "x.json"), SampleEdits.Resolve("tblRequests", Path.Combine(Fixtures.Root, "x.json")));
    }

    [Fact]
    public async Task WritesInTheSameSecondStillChangeTheToken()
    {
        var created = await writer.CreateAsync(Draft());
        var first = await writer.UpdateAsync(created.IntSysId, Draft("One"), created.LastUpdatedUtc);
        var second = await writer.UpdateAsync(created.IntSysId, Draft("Two"), first.LastUpdatedUtc);
        Assert.True(first.LastUpdatedUtc > created.LastUpdatedUtc);
        Assert.True(second.LastUpdatedUtc > first.LastUpdatedUtc);
        // A writer still holding the token from before "Two" must be refused, not silently overwrite it.
        await Assert.ThrowsAsync<ConcurrencyException>(() => writer.UpdateAsync(created.IntSysId, Draft("Stale"), first.LastUpdatedUtc));
    }

    [Theory]
    [InlineData("2026-12-19T10:00:00.400Z", "2026-12-19T10:00:00Z", "2026-12-19T10:00:01Z")]
    [InlineData("2026-12-19T10:00:05.900Z", "2026-12-19T10:00:00Z", "2026-12-19T10:00:05Z")]
    [InlineData("2026-12-19T09:59:00Z", "2026-12-19T10:00:00Z", "2026-12-19T10:00:01Z")]
    public void StampAlwaysMovesForwardAtWholeSeconds(string now, string previous, string expected)
    {
        DateTime U(string v) => DateTime.Parse(v, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        Assert.Equal(U(expected), SqlRequestWriter.NextStamp(U(now), U(previous)));
        Assert.False(SqlRequestWriter.SameInstant(U("2026-12-19T10:00:00Z"), U("2026-12-19T10:00:01Z")));
        Assert.True(SqlRequestWriter.SameInstant(U("2026-12-19T10:00:00.700Z"), U("2026-12-19T10:00:00Z")));
    }

    [Fact]
    public async Task InterruptedSampleWriteIsAllOrNothing()
    {
        var created = await writer.CreateAsync(Draft());
        var requestsBefore = File.ReadAllText(SampleEdits.OverlayPath("tblRequests"));
        var assignmentsBefore = File.ReadAllText(SampleEdits.OverlayPath("tblRequestAssignments"));

        // Stopped before the commit point: staged files exist, no journal. Recovery discards them.
        File.WriteAllText(SampleEdits.OverlayPath("tblRequests") + ".staged", "[]");
        File.WriteAllText(SampleEdits.OverlayPath("tblRequestAssignments") + ".staged", "[]");
        SampleEdits.Recover();
        Assert.Equal(requestsBefore, File.ReadAllText(SampleEdits.OverlayPath("tblRequests")));
        Assert.Equal(assignmentsBefore, File.ReadAllText(SampleEdits.OverlayPath("tblRequestAssignments")));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(SampleEdits.OverlayPath("x"))!, "*.staged"));

        // Stopped after the commit point: journal written, only one table moved. Recovery finishes the other.
        File.WriteAllText(SampleEdits.OverlayPath("tblRequestAssignments") + ".staged", "[]");
        File.WriteAllText(SampleEdits.OverlayPath("tblRequests"), "[]");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(SampleEdits.OverlayPath("x"))!, "commit.journal"),
            """["tblRequests","tblRequestAssignments"]""");
        var loaded = new Requests(Fixtures.Root, sampleEdits: true);
        Assert.Equal("[]", File.ReadAllText(SampleEdits.OverlayPath("tblRequestAssignments")));
        Assert.DoesNotContain(loaded.All, r => r.Id == created.ReqId);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(SampleEdits.OverlayPath("x"))!, "commit.journal")));
    }

    [Fact]
    public async Task FailedSampleWriteLeavesNoPartialChanges()
    {
        var created = await writer.CreateAsync(Draft());
        var snapshot = Directory.EnumerateFiles(Path.GetDirectoryName(SampleEdits.OverlayPath("x"))!)
            .ToDictionary(f => f, File.ReadAllText);
        var bad = Draft("Changed"); bad.Status = "No Such Status";
        await Assert.ThrowsAnyAsync<Exception>(() => writer.UpdateAsync(created.IntSysId, bad, created.LastUpdatedUtc));
        foreach (var (file, text) in snapshot) Assert.Equal(text, File.ReadAllText(file));
    }

    [Fact]
    public async Task ReloadedRequestCarriesTheFreshTokenAfterEachWrite()
    {
        var created = await writer.CreateAsync(Draft());
        Request Loaded() => new Requests(Fixtures.Root, sampleEdits: true).All.Single(r => r.Id == created.ReqId);
        var first = Loaded();
        var edit = RequestDraft.From(first);
        edit.Assignments!.Add(new() { UserName = "Priya Raman", Role = "Programmer", Current = true });
        await writer.UpdateAsync(RequestKeys.InternalId(first), edit, RequestKeys.LastUpdated(first));
        var second = Loaded();
        Assert.Equal(2, RequestDraft.From(second).Assignments!.Count);
        var deleted = await writer.DeleteAsync(RequestKeys.InternalId(second), RequestKeys.LastUpdated(second));
        Assert.Equal(WriteOperation.Delete, deleted.Operation);
        Assert.DoesNotContain(new Requests(Fixtures.Root, sampleEdits: true).All, r => r.Id == created.ReqId);
    }

    [Fact]
    public async Task EditsFromDraftRoundTripTheLoadedRequest()
    {
        await writer.CreateAsync(Draft());
        var requests = new Requests(Fixtures.Root);
        var draft = RequestDraft.From(requests.Fixture.First());
        Assert.Empty(WriteRules.Validate(draft, false));
        Assert.Equal("ERNIE Web", draft.System);
    }
}
