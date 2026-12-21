using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Workbench;

public sealed record SandboxOptions
{
    /// <summary>Only the LocalDB automatic instance is accepted by the sandbox guard (<see cref="SqlSources.IsSandbox"/>).</summary>
    public string Server { get; init; } = @"(localdb)\MSSQLLocalDB";
    public string AcrsPrefix { get; init; } = "EwcrSqlAcrs_";
    public string ErniePrefix { get; init; } = "EwcrSqlErnie_";
    /// <summary>Length of the random hex suffix: 32 for the app, 8 for the EwcrTest_ names used by tests.</summary>
    public int HexLength { get; init; } = 32;
    /// <summary>Folder that holds sandbox.json and SandboxGit. Defaults to <see cref="DataFolder.Root"/>.</summary>
    public Func<string>? DataRoot { get; init; }
    /// <summary>Opens a connection to master. Defaults to integrated authentication through <see cref="SqlConnector"/> (LocalDB pipe resolution).</summary>
    public Func<string, CancellationToken, Task<SqlConnection>>? Open { get; init; }
    /// <summary>Also build the sandbox Git repository when git is installed.</summary>
    public bool CreateGit { get; init; } = true;
    public Func<string>? NewSuffix { get; init; }
}

/// <param name="Created">True when sandbox.json was written.</param>
/// <param name="GitCreated">True when the sandbox Git repository was built and GitFolder is set.</param>
public sealed record SandboxResult(bool Created, string Message, bool GitCreated = false, string? AcrsDatabase = null, string? ErnieDatabase = null);

/// <summary>
/// Creates the local SQL sandbox: two NEW databases (random names), the mock schema and data from the packaged scripts, then
/// sandbox.json (atomically). It never overwrites sandbox.json, never reuses, reseeds or drops a database that already existed,
/// and after a failure drops only the databases it created in this run. Integrated authentication only.
/// </summary>
public sealed class SandboxProvisioner(SandboxOptions? options = null)
{
    public const string AcrsScriptDatabase = "EwcrMockAcrs";
    public const string ErnieScriptDatabase = "EwcrMockErnie";
    private static readonly Regex OwnName = new(@"\A(EwcrSql(Acrs|Ernie)_[0-9a-f]{32}|EwcrTest_(Acrs|Ernie)_[0-9a-f]{8})\z", RegexOptions.CultureInvariant);
    private static readonly Regex BatchSeparator = new(@"^[ \t]*GO[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    private static readonly string[] ScriptNames = ["01-create-acrs.sql", "02-seed-acrs.sql", "03-create-ernie.sql", "04-seed-ernie.sql"];

    private readonly SandboxOptions settings = options ?? new SandboxOptions();
    private string Root => settings.DataRoot?.Invoke() ?? DataFolder.Root;

    public string SandboxFile => Path.Combine(Root, "sandbox.json");
    public bool Exists => File.Exists(SandboxFile);

    /// <summary>True for a name this provisioner may create or drop.</summary>
    public static bool IsOwnName(string name) => OwnName.IsMatch(name);

    /// <summary>Splits a script at its GO lines and drops empty batches.</summary>
    public static IReadOnlyList<string> SplitBatches(string script) =>
        BatchSeparator.Split(script).Where(b => !string.IsNullOrWhiteSpace(b)).ToList();

    public static string ReadScript(string name)
    {
        var assembly = typeof(SandboxProvisioner).Assembly;
        using var stream = assembly.GetManifestResourceStream("sandbox-sql/" + name)
            ?? throw new InvalidOperationException($"The packaged script {name} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    public async Task<SandboxResult> CreateAsync(CancellationToken token = default)
    {
        if (Exists) return new(false, "A local sandbox already exists. It was not changed.");
        var suffixLength = settings.HexLength;
        string Suffix() => settings.NewSuffix?.Invoke() ?? Guid.NewGuid().ToString("N").PadRight(32, '0')[..suffixLength];
        var acrs = settings.AcrsPrefix + Suffix();
        var ernie = settings.ErniePrefix + Suffix();
        if (!IsOwnName(acrs) || !IsOwnName(ernie) || acrs == ernie)
            return new(false, "The sandbox database names are not valid. Nothing was created.");
        if (!SqlSources.IsSandbox(new SqlSourceOptions(settings.Server, acrs, true), "Acrs")
            || !SqlSources.IsSandbox(new SqlSourceOptions(settings.Server, ernie, true), "Ernie"))
            return new(false, @"The sandbox can only be created on (localdb)\MSSQLLocalDB. Nothing was created.");

        var created = new List<string>();
        try
        {
            await using (var probe = await OpenMasterAsync(token))
                foreach (var name in new[] { acrs, ernie })
                    if (await DatabaseExistsAsync(probe, name, token))
                        return new(false, "A generated database name is already in use. Nothing was created; try again.");

            await RunScriptAsync("01-create-acrs.sql", AcrsScriptDatabase, acrs, created, token);
            await RunScriptAsync("02-seed-acrs.sql", AcrsScriptDatabase, acrs, created, token);
            await RunScriptAsync("03-create-ernie.sql", ErnieScriptDatabase, ernie, created, token);
            await RunScriptAsync("04-seed-ernie.sql", ErnieScriptDatabase, ernie, created, token);
            await VerifyAsync(acrs, ernie, token);

            var (gitFolder, gitNote) = await BuildGitAsync(token);
            WriteSandboxFile(acrs, ernie, gitFolder);
            var message = "Local sandbox created: " + acrs + " and " + ernie + "." + (gitNote.Length > 0 ? " " + gitNote : "");
            return new(true, message, gitFolder.Length > 0, acrs, ernie);
        }
        catch (Exception ex)
        {
            var dropped = await DropCreatedAsync(created);
            var why = ex is OperationCanceledException ? "Cancelled." : Brief(ex);
            return new(false, "The sandbox could not be created. " + why
                + (created.Count == 0 ? " No database was created." : dropped ? " The databases made by this attempt were removed." : " Some databases made by this attempt could not be removed: " + string.Join(", ", created) + "."));
        }
    }

    private static string Brief(Exception ex)
    {
        if (ex is LocalDbUnavailableException local) return local.Message;
        var text = ex.Message.Split('\n')[0].Trim();
        return text.Length > 200 ? text[..200] + "…" : text;
    }

    private Task<SqlConnection> OpenMasterAsync(CancellationToken token)
    {
        if (settings.Open is { } open) return open(settings.Server, token);
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = settings.Server,
            InitialCatalog = "master",
            IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = true,
            ConnectTimeout = 30,
            ApplicationName = "EWCR Workbench sandbox setup"
        };
        return SqlConnector.OpenAsync(builder, settings.Server, token);
    }

    private static async Task<bool> DatabaseExistsAsync(SqlConnection connection, string name, CancellationToken token)
    {
        await using var command = new SqlCommand("SELECT DB_ID(@n)", connection);
        command.Parameters.AddWithValue("@n", name);
        var value = await command.ExecuteScalarAsync(token);
        return value is not null and not DBNull;
    }

    private async Task RunScriptAsync(string script, string scriptDatabase, string database, List<string> created, CancellationToken token)
    {
        if (!IsOwnName(database)) throw new InvalidOperationException("Unexpected sandbox database name.");
        var text = ReadScript(script);
        if (!text.Contains(scriptDatabase, StringComparison.Ordinal))
            throw new InvalidOperationException($"{script} does not mention {scriptDatabase}; refusing to run it.");
        text = text.Replace(scriptDatabase, database, StringComparison.Ordinal);
        await using var connection = await OpenMasterAsync(token);
        foreach (var batch in SplitBatches(text))
        {
            // The packaged scripts begin by dropping a database of that name; a new sandbox never drops anything.
            if (batch.Contains("DROP DATABASE", StringComparison.OrdinalIgnoreCase)) continue;
            await using var command = new SqlCommand(batch, connection) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync(token);
            if (batch.Contains("CREATE DATABASE", StringComparison.OrdinalIgnoreCase) && !created.Contains(database))
                created.Add(database); // tracked only once this run really created it
        }
    }

    private async Task VerifyAsync(string acrs, string ernie, CancellationToken token)
    {
        await using var connection = await OpenMasterAsync(token);
        foreach (var (database, table) in new[] { (acrs, "tblRequests"), (ernie, "tblUserNew") })
        {
            if (!IsOwnName(database)) throw new InvalidOperationException("Unexpected sandbox database name.");
            await using var command = new SqlCommand($"SELECT COUNT_BIG(*) FROM [{database}].dbo.[{table}]", connection) { CommandTimeout = 60 };
            var rows = Convert.ToInt64(await command.ExecuteScalarAsync(token));
            if (rows < 1) throw new InvalidOperationException($"{table} has no rows after seeding.");
        }
    }

    private async Task<(string Folder, string Note)> BuildGitAsync(CancellationToken token)
    {
        if (!settings.CreateGit) return ("", "Code evidence was left empty.");
        var folder = Path.Combine(Root, "SandboxGit");
        try
        {
            if (await SandboxGit.FindGitAsync(token) is null)
                return ("", "Git is not installed, so no sample Git checkout was made; install Git and add a checkout path if you want code evidence.");
            await SandboxGit.CreateAsync(folder, token);
            return (Path.Combine(folder, "work"), "A sample Git checkout was made for code evidence.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ("", "The sample Git checkout could not be made (" + Brief(ex) + ").");
        }
    }

    private void WriteSandboxFile(string acrs, string ernie, string gitFolder)
    {
        var path = SandboxFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(new
        {
            Mode = "Sandbox",
            AcrsServer = settings.Server,
            AcrsDatabase = acrs,
            ErnieServer = settings.Server,
            ErnieDatabase = ernie,
            GitFolder = gitFolder,
            Repository = ""
        }, new JsonSerializerOptions { WriteIndented = true });
        WriteAtomic(path, json);
    }

    /// <summary>Writes a temp file beside the target, then moves it into place without overwriting; never leaves a partial file.</summary>
    public static void WriteAtomic(string path, string json)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: false); // throws when another process wrote sandbox.json first
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private async Task<bool> DropCreatedAsync(List<string> created)
    {
        if (created.Count == 0) return true;
        SqlConnection.ClearAllPools();
        foreach (var name in created.ToArray())
        {
            if (!IsOwnName(name)) continue;
            try
            {
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await using var connection = await OpenMasterAsync(cancel.Token);
                await using var command = new SqlCommand(
                    "IF DB_ID(@n) IS NOT NULL BEGIN DECLARE @q nvarchar(300) = N'ALTER DATABASE ' + QUOTENAME(@n) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@n) + N';'; EXEC (@q); END",
                    connection) { CommandTimeout = 60 };
                command.Parameters.AddWithValue("@n", name);
                await command.ExecuteNonQueryAsync(cancel.Token);
                created.Remove(name);
            }
            catch (Exception) { /* reported through the remaining names */ }
        }
        SqlConnection.ClearAllPools();
        return created.Count == 0;
    }
}
