using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using System.Data.SqlTypes;

namespace Workbench;

/// <param name="SqlLogin">Only for the isolated integration tests, which run against a throwaway database on a loopback SQL Server
/// (Docker has no Windows login). It is honoured only when <see cref="SqlSources.IsSandbox"/> accepts the target; the app never sets it.</param>
public sealed record SqlSourceOptions(string Server, string Database, bool TrustServerCertificate = false,
    string? SqlLogin = null, string? SqlPassword = null);
/// <param name="Problems">Why each unavailable source ("ACRS", "ERNIE") could not be read: a short reason, never a secret.</param>
/// <param name="LocalDb">The resolver's last LocalDB status when a LocalDB instance was involved.</param>
public sealed record SqlSourceResult(Requests Requests, IReadOnlyList<string> UnavailableSources,
    IReadOnlyDictionary<string, string>? Problems = null, LocalDbStatus? LocalDb = null);

public static class SqlSources
{
    // Fixed SELECT statements are the only SQL surface. Catalog expressions remain data.
    private static readonly (string Table, string Select)[] AcrsQueries =
    [
        ("tblUsers", """
            SELECT usrId, loginName, usrName, active,
                   CASE WHEN loginName = @login OR (loginName = @shortLogin AND NOT EXISTS (
                        SELECT 1 FROM dbo.tblUsers WHERE loginName = @login
                   )) THEN usrEMail END AS usrEMail,
                   defaultSystem, mgrName, admin, eMailAssigned, lastLoginGMT, feVersion,
                   autoWatchEntered, autoWatchLead, sortOrderHistory, sortOrderAttach FROM dbo.tblUsers
            """),
        ("tblRequests", "SELECT * FROM dbo.tblRequests"),
        ("tblRequestDateTime", "SELECT * FROM dbo.tblRequestDateTime"),
        ("tblRequestAssignments", "SELECT intSysId, usrName, role, dueDate, currentRole FROM dbo.tblRequestAssignments"),
        ("tblRequestMilestones", "SELECT intSysId, status, environment, enteredDateGMT FROM dbo.tblRequestMilestones"),
        ("tblHistory", "SELECT intSysId, noteType, dateEnteredGMT, enteredBy, note FROM dbo.tblHistory"),
        ("tblObstacles", "SELECT intSysId, status, obstacleDesc FROM dbo.tblObstacles"),
        ("tblUserMRV", """
            SELECT m.usrId, m.intSysId, m.lastViewedGMT FROM dbo.tblUserMRV AS m
            WHERE EXISTS (SELECT 1 FROM dbo.tblUsers AS u
                WHERE u.usrId = m.usrId AND (u.loginName = @login OR u.loginName = @shortLogin))
            """),
        ("tblReportFields", "SELECT fldName, displayFldName, fldType, rptGrp, sqlFldName FROM dbo.tblReportFields"),
        ("tblReportDefs", """
            SELECT d.rptId, d.rptType, d.usrId, d.org, d.rptDesc, d.lastRunGMT, d.views, d.rptDef
            FROM dbo.tblReportDefs AS d
            WHERE @includeSandboxReports = 1 OR d.rptType = N'O' OR EXISTS (
                SELECT 1 FROM dbo.tblUsers AS u
                WHERE u.usrId = d.usrId AND (u.loginName = @login OR
                    (u.loginName = @shortLogin AND NOT EXISTS (SELECT 1 FROM dbo.tblUsers WHERE loginName = @login)))
            )
            """),
        ("tblReleases", "SELECT * FROM dbo.tblReleases")
    ];

    private const string ErnieQuery = """
        SELECT UserName, UserFirstName, UserLastName, UserType, DisabledUser, Email, Phone,
               AetnaID, Notes, UserLocation, AdministratorRights, DeveloperRights,
               AccessAdvancedFunctions, MarketingAdmin, TestUser, ReadOnlyUser, ReadOnlyQuote,
               CorpUser, SalesAccess, ApplicationOwner, ProposalOwner, Medical, Dental, Vision
        FROM dbo.tblUserNew
        WHERE UserName = @shortLogin OR UserName = @login
        """;

    public static async Task<SqlSourceResult> LoadAsync(SqlSourceOptions acrs, SqlSourceOptions ernie,
        string login, CancellationToken token = default, DateTime? asOfUtc = null, bool includeSandboxReports = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        var errors = new List<string>();
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        var warnings = new List<string>();
        var tables = new Dictionary<string, JsonElement[]>(StringComparer.Ordinal);
        var ernieTask = ReadErnieAsync(ernie, login, token);
        bool canReadAllReports = includeSandboxReports && IsSandbox(acrs, "Acrs") && IsSandbox(ernie, "Ernie");
        try
        {
            await using var connection = await OpenAsync(acrs, token);
            foreach (var (table, select) in AcrsQueries)
            {
                try
                {
                    var read = await ReadRowsAsync(connection, select, login, token, canReadAllReports, warnings, table);
                    tables[table] = read;
                }
                catch (SqlException ex) when (ex.Number is 207 or 208 or 229 && connection.State == ConnectionState.Open)
                {
                    errors.Add($"ACRS · {table}");
                }
                catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException
                    or InvalidCastException or FormatException or OverflowException)
                {
                    // One unreadable table must not discard the others.
                    errors.Add($"ACRS · {table}");
                    warnings.Add($"Source unavailable · {table} · rows could not be read ({ex.GetType().Name})");
                }
            }
        }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException)
        {
            errors.Add("ACRS");
            problems["ACRS"] = Reason(ex);
        }
        var (profiles, ernieUnavailable, ernieProblem) = await ernieTask;
        warnings.AddRange(errors.Where(e => e.StartsWith("ACRS · ")).Select(e => $"Source unavailable · {e[7..]} · query failed"));
        warnings = warnings.Distinct().ToList();
        if (ernieUnavailable)
        {
            errors.Add("ERNIE");
            problems["ERNIE"] = ernieProblem ?? "ERNIE could not be read.";
        }
        var utc = asOfUtc ?? DateTime.UtcNow;
        return new(new Requests(table => tables.GetValueOrDefault(table) ?? [],
            profiles, login, utc.ToLocalTime(), utc, null, warnings, errors), errors, problems,
            problems.Count > 0 ? SqlConnector.LocalDb?.Last : null);
    }

    private static async Task<(JsonElement[] Profiles, bool Unavailable, string? Problem)> ReadErnieAsync(
        SqlSourceOptions options, string login, CancellationToken token)
    {
        try
        {
            await using var connection = await OpenAsync(options, token);
            var profiles = await ReadRowsAsync(connection, ErnieQuery, login, token);
            return profiles.Length <= 1 ? (profiles, false, null) : ([], true, "More than one ERNIE profile matched the login.");
        }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException
            or JsonException or NotSupportedException or FormatException)
        {
            return ([], true, Reason(ex));
        }
    }

    /// <summary>A short, secret-free reason for an unavailable source.</summary>
    private static string Reason(Exception ex) => ex switch
    {
        LocalDbUnavailableException local => local.Status.Problem ?? "LocalDB is unavailable.",
        SqlException sql => $"SQL error {sql.Number}: {FirstLine(sql.Message)}",
        _ => $"{ex.GetType().Name}: {FirstLine(ex.Message)}"
    };

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return line.Length > 200 ? line[..200] : line;
    }

    /// <summary>Most recipients a single lookup will resolve; a change never notifies more people than this.</summary>
    public const int MaxRecipientLookup = 50;

    /// <summary>
    /// Reads usrEMail for exactly the named users, at send time. The bulk load keeps other users' addresses masked (PII:
    /// shown only to the user themselves), so notifications fetch the few addresses they need here; the rows go only into the
    /// email being sent and are never added to the loaded data, the UI or a log.
    /// </summary>
    public static async Task<IReadOnlyList<JsonElement>> ReadRecipientsAsync(SqlSourceOptions acrs,
        IReadOnlyCollection<string> userNames, CancellationToken token)
    {
        var names = userNames.Select(n => n.Trim()).Where(n => n.Length is > 0 and <= 50)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxRecipientLookup).ToArray();
        if (names.Length == 0) return [];
        await using var connection = await OpenAsync(acrs, token);
        var parameters = names.Select((_, i) => $"@u{i}").ToArray();
        using var command = new SqlCommand(
            $"SELECT usrName, usrEMail, active, eMailAssigned FROM dbo.tblUsers WHERE usrName IN ({string.Join(", ", parameters)})",
            connection) { CommandTimeout = 15 };
        for (int i = 0; i < names.Length; i++)
            command.Parameters.Add(parameters[i], SqlDbType.NVarChar, 50).Value = names[i];
        await using var reader = await command.ExecuteReaderAsync(token);
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        var rows = new List<JsonElement>();
        while (await reader.ReadAsync(token))
        {
            var values = new object?[columns.Length];
            for (int i = 0; i < columns.Length; i++) values[i] = reader.GetValue(i);
            rows.Add(RowToElement(columns, values));
        }
        return rows;
    }

    /// <summary>
    /// True only for a throwaway target: a LocalDB database named EwcrSql{source}_{32 hex} (the provisioned sandbox) or
    /// EwcrTest_{source}_{8 hex} (a database the isolated test fixture created), or, for a test that supplies a SQL login,
    /// the same EwcrTest_ name on a loopback server. The app never supplies a SQL login, so a production or remote server
    /// is never a sandbox.
    /// </summary>
    public static bool IsSandbox(SqlSourceOptions options, string source)
    {
        if (source is not ("Acrs" or "Ernie")) return false;
        bool localDb = StringComparer.OrdinalIgnoreCase.Equals(options.Server, @"(localdb)\MSSQLLocalDB");
        bool provisioned = Regex.IsMatch(options.Database, $@"\AEwcrSql{source}_[0-9a-fA-F]{{32}}\z", RegexOptions.CultureInvariant);
        bool testDatabase = Regex.IsMatch(options.Database, $@"\AEwcrTest_{source}_[0-9a-f]{{8}}\z", RegexOptions.CultureInvariant);
        if (localDb) return provisioned || testDatabase;
        return options.SqlLogin is not null && testDatabase && IsLoopback(options.Server);
    }

    private static bool IsLoopback(string server)
    {
        var host = server.Trim();
        if (host.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        int comma = host.IndexOf(',');
        if (comma >= 0) host = host[..comma];
        return host is "127.0.0.1" or "::1" or "[::1]" || StringComparer.OrdinalIgnoreCase.Equals(host, "localhost");
    }

    private static Task<SqlConnection> OpenAsync(SqlSourceOptions options, CancellationToken token) =>
        SqlConnector.OpenAsync(BuildConnection(options), options.Server, token);

    private static SqlConnectionStringBuilder BuildConnection(SqlSourceOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Server);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Database);
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = options.Server,
            InitialCatalog = options.Database,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = options.TrustServerCertificate,
            ApplicationIntent = ApplicationIntent.ReadOnly,
            ApplicationName = "EWCR Workbench",
            ConnectTimeout = 6,
            ConnectRetryCount = 0
        };
        if (options.SqlLogin is null) connection.IntegratedSecurity = true;
        else if (IsSandbox(options, "Acrs") || IsSandbox(options, "Ernie"))
        {
            connection.UserID = options.SqlLogin;
            connection.Password = options.SqlPassword ?? "";
        }
        else throw new InvalidOperationException("A SQL login is only allowed for an isolated test database.");
        return connection;
    }

    private static async Task<JsonElement[]> ReadRowsAsync(SqlConnection connection, string select,
        string login, CancellationToken token, bool includeSandboxReports = false,
        List<string>? warnings = null, string table = "")
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(token);
        try
        {
            using var command = new SqlCommand(select, connection, transaction) { CommandTimeout = 15 };
            command.Parameters.Add("@login", SqlDbType.NVarChar, 256).Value = login;
            command.Parameters.Add("@shortLogin", SqlDbType.NVarChar, 256).Value = login[(login.LastIndexOf('\\') + 1)..];
            command.Parameters.Add("@includeSandboxReports", SqlDbType.Bit).Value = includeSandboxReports;
            await using var reader = await command.ExecuteReaderAsync(token);
            var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<JsonElement>();
            int skipped = 0;
            while (await reader.ReadAsync(token))
            {
                var values = new object?[names.Length];
                try
                {
                    for (int index = 0; index < names.Length; index++)
                        values[index] = reader.GetValue(index);
                    rows.Add(RowToElement(names, values));
                }
                catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidCastException
                    or ArgumentException or InvalidOperationException or FormatException or OverflowException
                    or SqlTypeException)
                {
                    skipped++;
                }
            }
            if (skipped > 0)
                warnings?.Add($"Data quality · {table} · {skipped} row(s) could not be read and were skipped");
            return rows.ToArray();
        }
        finally
        {
            if (transaction.Connection is not null)
                await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    /// <summary>Converts one database row to JSON. Duplicate column names keep the first value; values JSON cannot carry become null.</summary>
    internal static JsonElement RowToElement(IReadOnlyList<string> names, IReadOnlyList<object?> values)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (int index = 0; index < names.Count; index++)
        {
            var name = string.IsNullOrEmpty(names[index]) ? $"column{index}" : names[index];
            if (row.ContainsKey(name))
                continue;
            row[name] = values[index] switch
            {
                null or DBNull => null,
                DateTime dt when name.EndsWith("GMT", StringComparison.OrdinalIgnoreCase)
                    => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
                double d when !double.IsFinite(d) => null,
                float f when !float.IsFinite(f) => null,
                byte[] bytes => $"[binary {bytes.Length} bytes]",
                var other => other
            };
        }
        return JsonSerializer.SerializeToElement(row);
    }
}
