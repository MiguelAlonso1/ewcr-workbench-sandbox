using System.Net;
using System.Text.Json;
using Workbench;
using Workbench.Checks;
using Xunit;

namespace Checks;

/// <summary>Bad-data resilience of the data layer: every case feeds malformed input and expects a counted warning, never an exception.</summary>
public sealed class BreakDataTests
{
    private static readonly DateTime Anchor = new(2026, 12, 18, 8, 0, 0);

    private static JsonElement[] Rows(string json) => JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();

    private static Requests Build(Dictionary<string, string> tables, string ernie = "[]", string login = "AETH\\N1", string name = "Dev One")
    {
        var parsed = tables.ToDictionary(pair => pair.Key, pair => Rows(pair.Value));
        return new Requests(table => parsed.GetValueOrDefault(table) ?? [], Rows(ernie), login, Anchor, Anchor.ToUniversalTime(), name);
    }

    private static string Req(int sys, int id, string extra = "") =>
        $$"""{"intSysId":{{sys}},"reqId":{{id}},"simpleDesc":"t{{id}}","status":"Programming In Progress","reqState":"Open","programmer":"Dev One"{{extra}}}""";

    private const string Users = """[{"usrId":1,"loginName":"AETH\\N1","usrName":"Dev One"}]""";

    private static string Copy(Action<string> mutate)
    {
        var target = Path.Combine(Path.GetTempPath(), "break-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(Fixtures.Root, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(Fixtures.Root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
        mutate(target);
        return target;
    }

    [Fact]
    public void CleanFixturesProduceNoWarnings()
    {
        var data = new Requests(Fixtures.Root);
        Assert.Empty(data.Warnings);
        Assert.Empty(data.UnavailableTables);
        Assert.Equal(160, data.Fixture.Count);
    }

    public static TheoryData<string, string, int, string> RequestRows => new()
    {
        { "not objects", "[1,\"x\",null,[1],true," + "{}]", 0, "row(s) skipped" },
        { "null key", "[" + "{\"intSysId\":null,\"reqId\":1},{\"intSysId\":5,\"reqId\":2}]", 1, "missing/invalid intSysId/reqId" },
        { "string key", "[{\"intSysId\":\"700\",\"reqId\":\"90001\"}]", 1, "wrong type" },
        { "float key", "[{\"intSysId\":700.5,\"reqId\":1},{\"intSysId\":1e20,\"reqId\":2}]", 0, "missing/invalid" },
        { "zero or negative reqId", "[{\"intSysId\":1,\"reqId\":0},{\"intSysId\":2,\"reqId\":-4}]", 0, "missing/invalid" },
        { "missing reqId", "[{\"intSysId\":1}]", 0, "missing/invalid" },
        { "duplicate intSysId", "[{\"intSysId\":1,\"reqId\":1},{\"intSysId\":1,\"reqId\":2}]", 1, "duplicate intSysId/reqId (first row kept)" },
        { "duplicate reqId", "[{\"intSysId\":1,\"reqId\":9},{\"intSysId\":2,\"reqId\":9}]", 1, "duplicate intSysId/reqId (first row kept)" },
    };

    [Theory]
    [MemberData(nameof(RequestRows))]
    public void BadRequestRowsAreSkippedAndCounted(string _, string json, int expectedRows, string warning)
    {
        var data = Build(new() { ["tblRequests"] = json, ["tblUsers"] = Users });
        Assert.Equal(expectedRows, data.Fixture.Count);
        Assert.Contains(data.Warnings, line => line.Contains(warning));
    }

    [Fact]
    public void FirstDuplicateWinsDeterministically()
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10, ",\"system\":\"A\"") + "," + Req(1, 11, ",\"system\":\"B\"") + "]", ["tblUsers"] = Users });
        var only = Assert.Single(data.Fixture);
        Assert.Equal((10, "A"), (only.Id, only.SystemName));
    }

    [Fact]
    public void OneBrokenRequestDoesNotHideTheOthers()
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10) + ",{\"intSysId\":2,\"reqId\":\"x\"}," + Req(3, 12) + "]", ["tblUsers"] = Users });
        Assert.Equal([10, 12], data.Fixture.Select(r => r.Id));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void EveryRequestFieldTolerantOfAnyJsonType(string value)
    {
        var fields = new[] { "simpleDesc", "detailDesc", "status", "reqState", "programmer", "system", "environment", "assignedTo", "targetDate", "dateImplemented" };
        var props = string.Concat(fields.Select(f => $",\"{f}\":{value}"));
        var data = Build(new() { ["tblRequests"] = "[{\"intSysId\":1,\"reqId\":10" + props + "}]", ["tblUsers"] = Users });
        Assert.Single(data.Fixture);
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00")]
    [InlineData("9999-12-31T23:59:59")]
    [InlineData("not a date")]
    [InlineData("2026-02-30T00:00:00")]
    public void ImpossibleDatesBecomeBlankAndAreCounted(string date)
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10, $",\"targetDate\":\"{date}\",\"dateImplemented\":\"{date}\"") + "]", ["tblUsers"] = Users });
        var request = Assert.Single(data.Fixture);
        Assert.Null(request.Target);
        Assert.Null(request.Implemented);
        Assert.Contains(data.Warnings, line => line.Contains("date(s)"));
    }

    [Fact]
    public void LooseDatesAreNormalizedToIso()
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10, ",\"targetDate\":\"12/25/2026\"") + "]", ["tblUsers"] = Users });
        Assert.Equal(new DateTime(2026, 12, 25), Assert.Single(data.Fixture).Target);
        Assert.Equal("2026-12-25T00:00:00", data.AcrsRows("tblRequests")[0].GetProperty("targetDate").GetString());
    }

    [Fact]
    public void OverlongTextIsShortenedAndCountedNotDropped()
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10, $",\"detailDesc\":\"{new string('d', 50000)}\",\"system\":\"{new string('s', 5000)}\"") + "]", ["tblUsers"] = Users });
        var request = Assert.Single(data.Fixture);
        Assert.Equal(RowGuard.LongTextLimit, request.Description.Length);
        Assert.EndsWith("…", request.Description);
        Assert.Equal(RowGuard.TextLimit, request.SystemName.Length);
        Assert.Contains(data.Warnings, line => line.Contains("2 text value(s)"));
    }

    [Fact]
    public void TruncationNeverSplitsASurrogatePair()
    {
        var emoji = string.Concat(Enumerable.Repeat("😀", 3000));
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10, $",\"system\":\"{emoji}\"") + "]", ["tblUsers"] = Users });
        var text = Assert.Single(data.Fixture).SystemName;
        Assert.DoesNotContain(text.Where((c, i) => char.IsHighSurrogate(c) && (i + 1 == text.Length || !char.IsLowSurrogate(text[i + 1]))), _ => true);
    }

    [Fact]
    public void ReportCatalogTypesCoerceMistypedColumns()
    {
        var fields = """
            [{"fldName":"REQID","fldType":"I","sqlFldName":"r.[reqId]"},
             {"fldName":"RANK","fldType":"I","sqlFldName":"r.[rank]"},
             {"fldName":"FLAG","fldType":"B","sqlFldName":"r.[flag]"},
             {"fldName":"COST","fldType":"R","sqlFldName":"r.[cost]"}]
            """;
        var data = Build(new()
        {
            ["tblRequests"] = "[" + Req(1, 10, ",\"rank\":\"abc\",\"flag\":\"yes\",\"cost\":\"1.5\"") + "," + Req(2, 11, ",\"rank\":\"7\",\"flag\":2,\"cost\":{}") + "]",
            ["tblReportFields"] = fields, ["tblUsers"] = Users
        });
        var rows = data.AcrsRows("tblRequests");
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("rank").ValueKind);
        Assert.True(rows[0].GetProperty("flag").GetBoolean());
        Assert.Equal(1.5, rows[0].GetProperty("cost").GetDouble());
        Assert.Equal(7, rows[1].GetProperty("rank").GetInt32());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("flag").ValueKind);
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("cost").ValueKind);
    }

    [Fact]
    public void ConflictingCatalogDefinitionsForOneColumnAreAligned()
    {
        var fields = """
            [{"fldName":"RANK","fldType":"I","sqlFldName":"r.[rank]"},
             {"fldName":"RANK","fldType":"B","sqlFldName":"r.[rank]"},
             {"fldName":"RANK2","fldType":"B","sqlFldName":"r.[rank]"},
             {"fldName":"NAME","fldType":"S","sqlFldName":"(SELECT 1)"},
             {"fldName":"REQID","fldType":"B","sqlFldName":"r.[reqId]"}]
            """;
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10, ",\"rank\":3") + "]", ["tblReportFields"] = fields, ["tblUsers"] = Users });
        var catalog = data.AcrsRows("tblReportFields");
        Assert.Equal(4, catalog.Count);
        Assert.All(catalog.Where(f => f.GetProperty("sqlFldName").GetString() == "r.[rank]"), f => Assert.Equal("I", f.GetProperty("fldType").GetString()));
        Assert.Contains(data.Warnings, line => line.Contains("duplicate fldName"));
        Assert.Contains(data.Warnings, line => line.Contains("2 field(s) disagreed"));
        Assert.Equal("I", catalog.Single(f => f.GetProperty("fldName").GetString() == "REQID").GetProperty("fldType").GetString());
        Assert.Equal(3, data.AcrsRows("tblRequests")[0].GetProperty("rank").GetInt32());
    }

    [Fact]
    public void ChildRowsWithoutAKnownRequestAreCountedAsOrphans()
    {
        var data = Build(new()
        {
            ["tblRequests"] = "[" + Req(1, 10) + "]", ["tblUsers"] = Users,
            ["tblRequestAssignments"] = """[{"intSysId":1,"usrName":"Dev One","role":"Programmer","currentRole":true},{"intSysId":99,"usrName":"X","role":"Y"},{"intSysId":null},"x"]"""
        });
        Assert.Contains(data.Warnings, line => line.Contains("tblRequestAssignments") && line.Contains("1 row(s) reference an unknown request"));
        Assert.Contains(data.Warnings, line => line.Contains("tblRequestAssignments") && line.Contains("2 row(s) skipped"));
        Assert.Single(data.Fixture.Single().Assignments);
    }

    [Fact]
    public void RecentlyViewedSkipsRowsWithoutAUsableDate()
    {
        var data = Build(new()
        {
            ["tblRequests"] = "[" + Req(1, 10) + "," + Req(2, 11) + "," + Req(3, 12) + "]", ["tblUsers"] = Users,
            ["tblUserMRV"] = """[{"usrId":1,"intSysId":1,"lastViewedGMT":null},{"usrId":1,"intSysId":2,"lastViewedGMT":"junk"},{"usrId":"1","intSysId":3,"lastViewedGMT":"2026-12-17T10:00:00Z"}]"""
        });
        Assert.Equal([12], data.RecentlyViewed.Select(v => v.Request.Id));
    }

    [Fact]
    public void DuplicateUsersAndReportKeysAreRemovedSoLookupsCannotThrow()
    {
        var data = Build(new()
        {
            ["tblRequests"] = "[" + Req(1, 10) + "]",
            ["tblUsers"] = """[{"usrId":1,"loginName":"AETH\\N1","usrName":"Dev One"},{"usrId":1,"loginName":"x","usrName":"Dup"}]""",
            ["tblRequestDateTime"] = """[{"intSysId":1,"actPgmrTime":1},{"intSysId":1,"actPgmrTime":2}]""",
            ["tblReleases"] = """[{"releaseDesc":"R1"},{"releaseDesc":"R1"},{"releaseDesc":null},{"releaseDesc":""}]""",
            ["tblReportDefs"] = """[{"rptId":5,"usrId":"1","views":"x"},{"rptId":5},{"rptId":"z"}]"""
        });
        Assert.Single(data.AcrsRows("tblUsers"));
        Assert.Single(data.AcrsRows("tblRequestDateTime"));
        Assert.Single(data.AcrsRows("tblReleases"));
        var report = Assert.Single(data.AcrsRows("tblReportDefs"));
        Assert.Equal(1, report.GetProperty("usrId").GetInt32());
        Assert.Equal(0, report.GetProperty("views").GetInt32());
    }

    [Fact]
    public void MissingOptionalNumbersDefaultToZero()
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10) + "]", ["tblReportDefs"] = """[{"rptId":5}]""", ["tblUsers"] = Users });
        var report = Assert.Single(data.AcrsRows("tblReportDefs"));
        Assert.Equal(0, report.GetProperty("views").GetInt32());
        Assert.Equal(0, report.GetProperty("usrId").GetInt32());
    }

    [Fact]
    public void ErnieRowsWithoutUserNameAreDropped()
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10) + "]", ["tblUsers"] = Users },
            ernie: """[null,{"UserName":null},{"UserName":"N1","Email":"a@b.c"},5]""");
        Assert.Equal("a@b.c", data.Profile.Email);
        Assert.Contains(data.Warnings, line => line.Contains("tblUserNew") && line.Contains("3 row(s)"));
    }

    [Fact]
    public void HostileTextIsKeptVerbatimAsText()
    {
        const string payload = "<img src=x onerror=alert(1)><script>alert(1)</script>'; DROP TABLE x;--";
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10, $",\"detailDesc\":{JsonSerializer.Serialize(payload)}") + "]", ["tblUsers"] = Users });
        Assert.Equal(payload, Assert.Single(data.Fixture).Description);
    }

    [Fact]
    public void LoneSurrogateRowIsQuarantinedNotFatal()
    {
        var data = Build(new() { ["tblRequests"] = "[" + Req(1, 10) + "," + Req(2, 11).Replace("t11", "\\ud800") + "]", ["tblUsers"] = Users });
        Assert.Equal([10], data.Fixture.Select(r => r.Id));
    }

    // ---- whole-file failures ----

    public static TheoryData<string, string> FileCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var file in new[] { "json/acrs/tblRequests.json", "json/acrs/tblUsers.json", "json/acrs/tblReportFields.json", "json/ernie/tblUserNew.json", "json/manifest.json" })
            foreach (var kind in new[] { "missing", "empty", "invalid", "object", "null", "binary" })
                data.Add(file, kind);
        return data;
    }

    [Theory]
    [MemberData(nameof(FileCases))]
    public void BrokenSourceFileMarksSourceUnavailableInsteadOfThrowing(string file, string kind)
    {
        var root = Copy(target =>
        {
            var path = Path.Combine(target, file);
            switch (kind)
            {
                case "missing": File.Delete(path); break;
                case "empty": File.WriteAllText(path, ""); break;
                case "invalid": File.WriteAllText(path, "[ {\"a\": 1, "); break;
                case "object": File.WriteAllText(path, "{\"rows\":[]}"); break;
                case "null": File.WriteAllText(path, "null"); break;
                default: File.WriteAllBytes(path, [0, 1, 2, 255, 254]); break;
            }
        });
        try
        {
            var data = new Requests(root);
            Assert.NotEmpty(data.Warnings);
            Assert.Contains(data.Warnings, line => line.StartsWith("Source unavailable"));
            Assert.NotEmpty(data.UnavailableTables);
            Assert.NotNull(data.Profile);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void MissingJsonFolderYieldsAnEmptyButUsableSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), "break-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var data = new Requests(root);
            Assert.Empty(data.Fixture);
            Assert.Empty(data.RecentlyViewed);
            Assert.Contains(data.Warnings, line => line.Contains("manifest.json"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ManifestAnchorOutOfRangeFallsBackToCurrentTime()
    {
        var root = Copy(target =>
        {
            var path = Path.Combine(target, "json/manifest.json");
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            node["anchorUtc"] = "0001-01-01T00:00:00Z";
            node["anchorLocalTime"] = "9999-12-31T23:59:59";
            File.WriteAllText(path, node.ToJsonString());
        });
        try
        {
            var data = new Requests(root);
            Assert.True(Math.Abs((data.AnchorUtc - DateTime.UtcNow).TotalMinutes) < 5);
            Assert.Contains(data.Warnings, line => line.Contains("anchor time"));
        }
        finally { Directory.Delete(root, true); }
    }

    // ---- SQL row mapping, git and GitHub text ----

    [Fact]
    public void SqlRowMappingSurvivesDuplicateColumnsNonFiniteNumbersAndBinary()
    {
        var row = SqlSources.RowToElement(["a", "a", "", "f", "b", "when_GMT", "n"],
            [1, 2, "unnamed", double.NaN, new byte[] { 1, 2, 3 }, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified), DBNull.Value]);
        Assert.Equal(1, row.GetProperty("a").GetInt32());
        Assert.Equal("unnamed", row.GetProperty("column2").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("f").ValueKind);
        Assert.Contains("binary", row.GetProperty("b").GetString());
        Assert.EndsWith("Z", row.GetProperty("when_GMT").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("n").ValueKind);
    }

    [Theory]
    [InlineData("a\nb\tc\u0000d", 50, "a b c d")]
    [InlineData("  padded  ", 50, "padded")]
    public void GitTextIsSingleLine(string input, int limit, string expected) => Assert.Equal(expected, LocalGit.Display(input, limit));

    [Fact]
    public void GitTextIsBoundedAndNeverSplitsSurrogates()
    {
        var text = LocalGit.Display(string.Concat(Enumerable.Repeat("😀", 400)), 301);
        Assert.True(text.Length <= 301);
        Assert.EndsWith("…", text);
        Assert.False(char.IsHighSurrogate(text[^2]));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null, 1, \"x\", [], {\"head\": 5, \"number\": \"x\"}]")]
    [InlineData("[{\"head\":{\"ref\":\"EWCR/90012-x\",\"sha\":5},\"number\":\"seven\",\"title\":null}]")]
    [InlineData("[{\"head\":{\"ref\":\"EWCR/90012-x\",\"sha\":\"zz\"},\"number\":7,\"title\":{\"a\":1},\"merged_at\":5,\"state\":[]}]")]
    public async Task GitHubPayloadGarbageDegradesToAMessage(string pulls)
    {
        using var client = new HttpClient(new Canned(pulls));
        var result = await GitHubEvidence.ReadAsyncForTest(client, "example/fixture", 90012);
        Assert.NotEmpty(result);
    }

    [Fact]
    public async Task NullRepositoryIsAMessageNotACrash()
    {
        Assert.Single(await GitHubEvidence.ReadAsync(null!, 1, CancellationToken.None));
        Assert.Empty(await GitHubEvidence.ResolveCommitsAsync(null!, ["abcdef12"], CancellationToken.None));
    }

    private sealed class Canned(string pulls) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = request.RequestUri!.AbsolutePath.EndsWith("/pulls", StringComparison.Ordinal) ? pulls : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
