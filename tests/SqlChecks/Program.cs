using System.Text.Json;
using Workbench;
using Workbench.TestSupport;

const string login = @"AETH\N900001";

// WORKBENCH_SQL_ISOLATED=1: create uniquely named EwcrTest_* databases from tests/fixtures/sql, run against them and drop only those.
// Otherwise (default): read the existing LocalDB sandbox from %LOCALAPPDATA%/EWCR/sandbox.json, read-only, as before.
await using var isolated = IsolatedSqlFixture.Requested ? await IsolatedSqlFixture.CreateAsync() : null;
if (isolated is not null)
    Console.WriteLine($"Isolated mode: {isolated.Server}, databases {isolated.AcrsDatabase} and {isolated.ErnieDatabase}");
JsonDocument? config = null;
if (isolated is null)
{
    var configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EWCR", "sandbox.json");
    config = JsonDocument.Parse(File.ReadAllText(configPath));
}

SqlSourceOptions SandboxOption(string source)
{
    var options = isolated is not null
        ? new SqlSourceOptions(isolated.Server, source == "Acrs" ? isolated.AcrsDatabase : isolated.ErnieDatabase,
            TrustServerCertificate: true, SqlLogin: isolated.User, SqlPassword: isolated.Password)
        : new SqlSourceOptions(config!.RootElement.GetProperty(source + "Server").GetString() ?? "",
            config.RootElement.GetProperty(source + "Database").GetString() ?? "", TrustServerCertificate: true);
    if (!SqlSources.IsSandbox(options, source))
        throw new InvalidOperationException($"The {source} test target must be an isolated EWCR sandbox on LocalDB.");
    return options;
}

var acrs = SandboxOption("Acrs");
var ernie = SandboxOption("Ernie");
var anchor = new DateTime(2026, 12, 18, 13, 0, 0, DateTimeKind.Utc);
var result = await SqlSources.LoadAsync(acrs, ernie, login, asOfUtc: anchor, includeSandboxReports: true);
var r = result.Requests;
var f = new Requests(Path.Combine(AppContext.BaseDirectory, "fixtures"));
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }
Check(result.UnavailableSources.Count == 0, string.Join(", ", result.UnavailableSources.DefaultIfEmpty("SQL sources fully loaded")));
Check(r.All.Select(x => x.Id).SequenceEqual(f.Fixture.Select(x => x.Id)), "SQL request IDs match fixture and synthetic example excluded");
Check(r.CurrentAssignments.Select(x => (x.Request.Id, x.Assignment.Role)).SequenceEqual(f.CurrentAssignments.Select(x => (x.Request.Id, x.Assignment.Role))), "current work assignments and ordering");
Check(r.PeerReviewQueue.Select(x => (x.Id, x.ReviewWaitingDays)).SequenceEqual(f.PeerReviewQueue.Select(x => (x.Id, x.ReviewWaitingDays))), "review queue and waiting days");
Check(r.RecentlyViewed.Select(x => x.Request.Id).SequenceEqual(f.RecentlyViewed.Select(x => x.Request.Id)), "recently viewed IDs");
Check(r.Profile == f.Profile && r.OwnErnie.GetProperty("UserName").GetString() == "N900001", "own profile from both SQL databases");
Check(r.AcrsRows("tblReportFields").Count == f.AcrsRows("tblReportFields").Count && r.AcrsRows("tblReportDefs").Count == f.AcrsRows("tblReportDefs").Count, "report definitions and catalog sourced from SQL");
var failure = await SqlSources.LoadAsync(acrs with { Database = isolated is not null ? "EwcrTest_Acrs_" + Guid.NewGuid().ToString("N")[..8] : "EwcrSqlAcrs_" + Guid.NewGuid().ToString("N") }, ernie, login);
Check(failure.UnavailableSources.SequenceEqual(new[] {"ACRS"}) && failure.Requests.All.Count == 0 && failure.Requests.Profile.Email == f.Profile.Email, "partial results when ACRS is unavailable");

var restricted = await SqlSources.LoadAsync(acrs, ernie, login, asOfUtc: anchor);
Check(restricted.UnavailableSources.Count == 0, "live SQL filtering runs against sandbox sources");
var expectedReports = f.AcrsRows("tblReportDefs").Where(row =>
    row.GetProperty("rptType").GetString() == "O" || row.GetProperty("usrId").GetInt32() == f.Profile.UserId)
    .Select(row => row.GetProperty("rptId").GetInt32()).Order();
var visibleReports = restricted.Requests.AcrsRows("tblReportDefs")
    .Select(row => row.GetProperty("rptId").GetInt32()).Order();
Check(visibleReports.SequenceEqual(expectedReports), "live report definitions are limited to own and team reports");
var users = restricted.Requests.AcrsRows("tblUsers");
Check(users.Where(row => row.GetProperty("usrId").GetInt32() != f.Profile.UserId)
    .All(row => row.GetProperty("usrEMail").ValueKind == JsonValueKind.Null), "other users' ACRS emails are excluded");
var ownUser = users.Single(row => row.GetProperty("usrId").GetInt32() == f.Profile.UserId);
Check(new[] {"autoWatchEntered", "autoWatchLead", "sortOrderHistory", "sortOrderAttach"}
    .All(field => ownUser.TryGetProperty(field, out _)), "own ACRS watch preferences and sort options are available");
config?.Dispose();
