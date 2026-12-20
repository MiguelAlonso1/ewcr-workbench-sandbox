using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Workbench.TestSupport;

/// <summary>
/// Opt-in isolated SQL fixtures. Creates uniquely named EwcrTest_Acrs_&lt;8 hex&gt; and EwcrTest_Ernie_&lt;8 hex&gt; databases from the
/// scripts in tests/fixtures/sql, and drops exactly those databases (tracked by name, never by pattern) on disposal.
/// Settings come from environment variables; see tests/SqlChecks/README.md.
/// </summary>
public sealed class IsolatedSqlFixture : IAsyncDisposable
{
    public const string AcrsScriptDatabase = "EwcrMockAcrs";
    public const string ErnieScriptDatabase = "EwcrMockErnie";
    private static readonly Regex OwnName = new(@"\AEwcrTest_(Acrs|Ernie)_[0-9a-f]{8}\z", RegexOptions.CultureInvariant);
    private static readonly Regex BatchSeparator = new(@"^[ \t]*GO[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    private readonly List<string> created = [];

    private IsolatedSqlFixture(string server, string? user, string? password, string acrs, string ernie)
    {
        Server = server; User = user; Password = password; AcrsDatabase = acrs; ErnieDatabase = ernie;
    }

    public string Server { get; }
    /// <summary>Null means integrated (Windows) authentication.</summary>
    public string? User { get; }
    public string? Password { get; }
    public string AcrsDatabase { get; }
    public string ErnieDatabase { get; }
    public IReadOnlyList<string> CreatedDatabases => created;

    public static bool Requested => Environment.GetEnvironmentVariable("WORKBENCH_SQL_ISOLATED") == "1";

    /// <summary>Server, user and password from the environment, or null when the settings are incomplete.</summary>
    public static (string Server, string? User, string? Password)? ReadSettings()
    {
        var server = Environment.GetEnvironmentVariable("WORKBENCH_SQL_SERVER");
        if (string.IsNullOrWhiteSpace(server) && OperatingSystem.IsWindows()) server = @"(localdb)\MSSQLLocalDB";
        if (string.IsNullOrWhiteSpace(server)) return null;
        var user = Environment.GetEnvironmentVariable("WORKBENCH_SQL_USER");
        var password = Environment.GetEnvironmentVariable("WORKBENCH_SQL_PASSWORD");
        if (string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(password)) user = "sa";
        if (!string.IsNullOrEmpty(user) && string.IsNullOrEmpty(password)) return null;
        return (server, string.IsNullOrEmpty(user) ? null : user, password);
    }

    /// <summary>Creates the schema and seed data in two new databases. Databases created before a failure are still dropped by disposal.</summary>
    public static async Task<IsolatedSqlFixture> CreateAsync()
    {
        var settings = ReadSettings() ?? throw new InvalidOperationException(
            "Isolated SQL tests need WORKBENCH_SQL_SERVER (default (localdb)\\MSSQLLocalDB on Windows) and either integrated authentication or WORKBENCH_SQL_USER with WORKBENCH_SQL_PASSWORD.");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var fixture = new IsolatedSqlFixture(settings.Server, settings.User, settings.Password, "EwcrTest_Acrs_" + suffix, "EwcrTest_Ernie_" + suffix);
        try
        {
            await fixture.LoadAsync("01-create-acrs.sql", AcrsScriptDatabase, fixture.AcrsDatabase);
            await fixture.LoadAsync("02-seed-acrs.sql", AcrsScriptDatabase, fixture.AcrsDatabase);
            await fixture.LoadAsync("03-create-ernie.sql", ErnieScriptDatabase, fixture.ErnieDatabase);
            await fixture.LoadAsync("04-seed-ernie.sql", ErnieScriptDatabase, fixture.ErnieDatabase);
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    public string ConnectionString(string database) => new SqlConnectionStringBuilder
    {
        DataSource = Server,
        InitialCatalog = database,
        IntegratedSecurity = User is null,
        UserID = User ?? "",
        Password = Password ?? "",
        Encrypt = SqlConnectionEncryptOption.Mandatory,
        TrustServerCertificate = true,
        ConnectTimeout = 30,
        ApplicationName = "EWCR Workbench tests"
    }.ConnectionString;

    private async Task LoadAsync(string script, string scriptDatabase, string database)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "sql", script);
        var text = File.ReadAllText(path);
        if (!text.Contains(scriptDatabase, StringComparison.Ordinal))
            throw new InvalidOperationException($"{script} does not mention {scriptDatabase}; refusing to run it.");
        if (!OwnName.IsMatch(database)) throw new InvalidOperationException("Unexpected fixture database name.");
        // Register before running: the script's first batch creates the database, and a later failure must still clean it up.
        if (!created.Contains(database)) created.Add(database);
        text = text.Replace(scriptDatabase, database, StringComparison.Ordinal);
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        foreach (var batch in BatchSeparator.Split(text).Where(b => !string.IsNullOrWhiteSpace(b)))
        {
            using var command = new SqlCommand(batch, connection) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        Exception? failure = null;
        foreach (var name in created.ToArray())
        {
            if (!OwnName.IsMatch(name)) continue; // only ever drops names this fixture generated
            try
            {
                await using var connection = new SqlConnection(ConnectionString("master"));
                await connection.OpenAsync();
                using var command = new SqlCommand(
                    "IF DB_ID(@n) IS NOT NULL BEGIN DECLARE @q nvarchar(300) = N'ALTER DATABASE ' + QUOTENAME(@n) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@n) + N';'; EXEC (@q); END",
                    connection) { CommandTimeout = 60 };
                command.Parameters.AddWithValue("@n", name);
                await command.ExecuteNonQueryAsync();
                created.Remove(name);
            }
            catch (Exception ex) { failure ??= ex; Console.Error.WriteLine($"Could not drop test database {name}: {ex.Message}"); }
        }
        SqlConnection.ClearAllPools();
        if (failure is not null) throw new InvalidOperationException("Some isolated test databases were not dropped: " + string.Join(", ", created), failure);
    }
}
