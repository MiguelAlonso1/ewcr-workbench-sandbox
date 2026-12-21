using System.Text.Json;
using Microsoft.Data.SqlClient;
using Workbench.TestSupport;
using Xunit;

namespace Workbench.Checks;

public sealed class SandboxProvisionerTests
{
    private static DirectoryInfo Temp() => Directory.CreateTempSubdirectory("ewcr-sandbox-");

    private static void Remove(DirectoryInfo folder)
    {
        foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories)) file.IsReadOnly = false;
        folder.Delete(recursive: true);
    }

    [Theory]
    [InlineData("EwcrSqlAcrs_0123456789abcdef0123456789abcdef", true)]
    [InlineData("EwcrSqlErnie_0123456789abcdef0123456789abcdef", true)]
    [InlineData("EwcrTest_Acrs_0123abcd", true)]
    [InlineData("EwcrTest_Ernie_0123abcd", true)]
    [InlineData("EwcrSqlAcrs_0123456789ABCDEF0123456789ABCDEF", false)]
    [InlineData("EwcrSqlAcrs_0123", false)]
    [InlineData("EwcrMockAcrs", false)]
    [InlineData("master", false)]
    [InlineData("EwcrTest_Acrs_0123abcd; DROP DATABASE master", false)]
    [InlineData("EwcrTest_Acrs_0123abcd\n", false)]
    public void OnlyGeneratedNamesAreOwned(string name, bool owned) =>
        Assert.Equal(owned, SandboxProvisioner.IsOwnName(name));

    [Fact]
    public void GeneratedNamesPassTheSandboxGuard()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var server = @"(localdb)\MSSQLLocalDB";
        Assert.True(SqlSources.IsSandbox(new(server, "EwcrSqlAcrs_" + suffix, true), "Acrs"));
        Assert.True(SqlSources.IsSandbox(new(server, "EwcrSqlErnie_" + suffix, true), "Ernie"));
    }

    [Fact]
    public void BatchesSplitOnGoLinesOnly()
    {
        var batches = SandboxProvisioner.SplitBatches("SELECT 1;\r\nGO\r\n\r\nSELECT 'GO';\n  go  \nSELECT 2;\nGO\n");
        Assert.Equal(3, batches.Count);
        Assert.Contains("SELECT 'GO';", batches[1]);
    }

    [Fact]
    public void PackagedScriptsAreEmbeddedAndNameTheMockDatabases()
    {
        Assert.Contains(SandboxProvisioner.AcrsScriptDatabase, SandboxProvisioner.ReadScript("01-create-acrs.sql"));
        Assert.Contains(SandboxProvisioner.AcrsScriptDatabase, SandboxProvisioner.ReadScript("02-seed-acrs.sql"));
        Assert.Contains(SandboxProvisioner.ErnieScriptDatabase, SandboxProvisioner.ReadScript("03-create-ernie.sql"));
        Assert.Contains(SandboxProvisioner.ErnieScriptDatabase, SandboxProvisioner.ReadScript("04-seed-ernie.sql"));
        Assert.False(SandboxProvisioner.ReadScript("01-create-acrs.sql").StartsWith('\uFEFF'));
    }

    [Fact]
    public async Task RefusesWhenSandboxJsonExistsAndTouchesNothing()
    {
        var folder = Temp();
        try
        {
            var file = Path.Combine(folder.FullName, "sandbox.json");
            await File.WriteAllTextAsync(file, "{\"Mode\":\"Sandbox\"}");
            var opened = false;
            var provisioner = new SandboxProvisioner(new SandboxOptions
            {
                DataRoot = () => folder.FullName,
                Open = (_, _) => { opened = true; throw new InvalidOperationException("must not connect"); }
            });
            var result = await provisioner.CreateAsync();
            Assert.False(result.Created);
            Assert.False(opened);
            Assert.Equal("{\"Mode\":\"Sandbox\"}", await File.ReadAllTextAsync(file));
        }
        finally { Remove(folder); }
    }

    [Fact]
    public async Task RefusesAServerThatIsNotTheLocalDbDefault()
    {
        var folder = Temp();
        try
        {
            var opened = false;
            var result = await new SandboxProvisioner(new SandboxOptions
            {
                Server = "prod-sql",
                DataRoot = () => folder.FullName,
                Open = (_, _) => { opened = true; throw new InvalidOperationException(); }
            }).CreateAsync();
            Assert.False(result.Created);
            Assert.False(opened);
            Assert.False(File.Exists(Path.Combine(folder.FullName, "sandbox.json")));
        }
        finally { Remove(folder); }
    }

    [Fact]
    public async Task ConnectionFailureWritesNoSandboxJsonAndCreatesNoGit()
    {
        var folder = Temp();
        try
        {
            var result = await new SandboxProvisioner(new SandboxOptions
            {
                DataRoot = () => folder.FullName,
                Open = (_, _) => throw new InvalidOperationException("LocalDB is not installed.")
            }).CreateAsync();
            Assert.False(result.Created);
            Assert.Contains("No database was created", result.Message);
            Assert.Empty(folder.GetFileSystemInfos());
        }
        finally { Remove(folder); }
    }

    [Fact]
    public void AtomicWriteLeavesNoTempFileAndNeverOverwrites()
    {
        var folder = Temp();
        try
        {
            var path = Path.Combine(folder.FullName, "sandbox.json");
            SandboxProvisioner.WriteAtomic(path, "{\"Mode\":\"Sandbox\"}");
            Assert.Equal("{\"Mode\":\"Sandbox\"}", File.ReadAllText(path));
            Assert.Throws<IOException>(() => SandboxProvisioner.WriteAtomic(path, "{\"Mode\":\"Other\"}"));
            Assert.Equal("{\"Mode\":\"Sandbox\"}", File.ReadAllText(path));
            Assert.Equal([path], Directory.GetFileSystemEntries(folder.FullName));
        }
        finally { Remove(folder); }
    }

    [Fact]
    public async Task SandboxGitMakesAnOriginAndAClone()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        if (await SandboxGit.FindGitAsync(timeout.Token) is null) return; // git is optional on the build machine
        var folder = Temp();
        try
        {
            var target = Path.Combine(folder.FullName, "SandboxGit");
            await SandboxGit.CreateAsync(target, timeout.Token);
            var work = Path.Combine(target, "work");
            Assert.True(Directory.Exists(Path.Combine(target, "origin.git")));
            var onMaster = Assert.Single(await LocalGit.ReadAsync(work, 90001, timeout.Token));
            Assert.StartsWith(LocalGit.OnMasterPrefix, onMaster);
            var branchOnly = Assert.Single(await LocalGit.ReadAsync(work, 90005, timeout.Token));
            Assert.StartsWith(LocalGit.OffMasterPrefix, branchOnly);
            await Assert.ThrowsAsync<InvalidOperationException>(() => SandboxGit.CreateAsync(target, timeout.Token));
        }
        finally { Remove(folder); }
    }

    [SqlFact]
    public async Task ProvisionsIsolatedTestDatabasesIntoATempFolderAndDropsOnlyThose()
    {
        if (!IsolatedSqlFixture.Requested) return; // the real provisioner is only exercised with the EwcrTest_ names
        var folder = Temp();
        var settings = IsolatedSqlFixture.ReadSettings()!.Value;
        var provisioner = new SandboxProvisioner(new SandboxOptions
        {
            Server = settings.Server,
            AcrsPrefix = "EwcrTest_Acrs_",
            ErniePrefix = "EwcrTest_Ernie_",
            HexLength = 8,
            DataRoot = () => folder.FullName,
            CreateGit = false
        });
        SandboxResult? result = null;
        try
        {
            result = await provisioner.CreateAsync();
            Assert.True(result.Created, result.Message);
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder.FullName, "sandbox.json")));
            Assert.Equal("Sandbox", json.RootElement.GetProperty("Mode").GetString());
            Assert.Equal(result.AcrsDatabase, json.RootElement.GetProperty("AcrsDatabase").GetString());
            Assert.Equal("", json.RootElement.GetProperty("GitFolder").GetString());
            Assert.Matches(@"\AEwcrTest_Acrs_[0-9a-f]{8}\z", result.AcrsDatabase!);
            Assert.Matches(@"\AEwcrTest_Ernie_[0-9a-f]{8}\z", result.ErnieDatabase!);
            Assert.Equal([Path.Combine(folder.FullName, "sandbox.json")], Directory.GetFileSystemEntries(folder.FullName));

            // a second run refuses and creates nothing new
            var again = await provisioner.CreateAsync();
            Assert.False(again.Created);
        }
        finally
        {
            await DropAsync(settings.Server, result?.AcrsDatabase, result?.ErnieDatabase);
            Remove(folder);
        }
    }

    private static async Task DropAsync(string server, params string?[] names)
    {
        SqlConnection.ClearAllPools();
        foreach (var name in names)
        {
            if (name is null || !System.Text.RegularExpressions.Regex.IsMatch(name, @"\AEwcrTest_(Acrs|Ernie)_[0-9a-f]{8}\z")) continue;
            await using var connection = await SqlConnector.OpenAsync(new SqlConnectionStringBuilder
            {
                DataSource = server, InitialCatalog = "master", IntegratedSecurity = true,
                Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = true
            }, server, CancellationToken.None);
            await using var command = new SqlCommand(
                "IF DB_ID(@n) IS NOT NULL BEGIN DECLARE @q nvarchar(300) = N'ALTER DATABASE ' + QUOTENAME(@n) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@n) + N';'; EXEC (@q); END",
                connection);
            command.Parameters.AddWithValue("@n", name);
            await command.ExecuteNonQueryAsync();
        }
        SqlConnection.ClearAllPools();
    }
}
