using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Workbench.Checks;

/// <summary>
/// Keeps tools/schema/writer-assumptions.json (the file the owner diffs against real ACRS) equal to what
/// Core/SqlRequestWriter.cs really inserts, and keeps verify-acrs-write-schema.sql read-only and in step with the json.
/// </summary>
public sealed partial class WriterSchemaAssumptionTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Core", "SqlRequestWriter.cs"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string Source => File.ReadAllText(Path.Combine(Root(), "Core", "SqlRequestWriter.cs"));
    private static string Sql => File.ReadAllText(Path.Combine(Root(), "tools", "schema", "verify-acrs-write-schema.sql"));

    private sealed record Col(string Table, string Name, string Use, string Type, int? Length, string? Param);

    private static List<Col> Assumed()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "tools", "schema", "writer-assumptions.json")));
        var list = new List<Col>();
        foreach (var t in doc.RootElement.GetProperty("tables").EnumerateArray())
            foreach (var c in t.GetProperty("columns").EnumerateArray())
                list.Add(new(t.GetProperty("name").GetString()!, c.GetProperty("name").GetString()!, c.GetProperty("use").GetString()!,
                    c.GetProperty("dataType").GetString()!,
                    c.GetProperty("maxLength").ValueKind == JsonValueKind.Null ? null : c.GetProperty("maxLength").GetInt32(),
                    c.GetProperty("param").ValueKind == JsonValueKind.Null ? null : c.GetProperty("param").GetString()));
        return list;
    }

    private static string[] Quoted(string text) => QuotedRegex().Matches(text).Select(m => m.Groups[1].Value).ToArray();

    private static string[] DraftColumns()
    {
        var m = Regex.Match(Source, "const string DraftColumns = \"([^\"]+)\"");
        Assert.True(m.Success);
        return m.Groups[1].Value.Split(',').Select(s => s.Trim()).ToArray();
    }

    [Fact]
    public void InsertedColumnsInTheJsonEqualTheInsertStatementsInTheWriter()
    {
        var fromCode = new Dictionary<string, SortedSet<string>>();
        foreach (Match m in InsertRegex().Matches(Source))
        {
            var cols = m.Groups[2].Value.Split(',').Select(c => c.Trim()).SelectMany(c => c == "{DraftColumns}" ? DraftColumns() : [c]);
            Assert.True(fromCode.TryAdd(m.Groups[1].Value, new SortedSet<string>(cols, StringComparer.Ordinal)), "second INSERT into " + m.Groups[1].Value + ": extend the json test");
        }
        var fromJson = Assumed().Where(c => c.Use == "insert").GroupBy(c => c.Table)
            .ToDictionary(g => g.Key, g => new SortedSet<string>(g.Select(c => c.Name), StringComparer.Ordinal));
        Assert.Equal(fromCode.Keys.Order(), fromJson.Keys.Order());
        foreach (var (table, columns) in fromCode) Assert.Equal(columns, fromJson[table]);
    }

    [Fact]
    public void UpdateAllowListEqualsTheDraftColumnsAndTheTablesTheWriterNamesAreAllInTheJson()
    {
        var switchNames = SwitchRegex().Matches(Source).SelectMany(m => Quoted(m.Groups[1].Value)).ToArray();
        Assert.Equal(DraftColumns().Order(), switchNames.Order());
        var inJson = Assumed().Select(c => c.Table).ToHashSet();
        var inCode = TableRegex().Matches(Source).Select(m => m.Groups[1].Value).Where(n => n != "{table}").ToHashSet();
        Assert.Empty(inCode.Except(inJson));
        // child tables are interpolated ({table}); they must equal the json's delete list
        var children = Regex.Match(Source, @"ChildTables =\s*\[([^\]]+)\]").Groups[1].Value;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "tools", "schema", "writer-assumptions.json")));
        var deleteTables = doc.RootElement.GetProperty("deleteTables").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(Quoted(children).Order(), deleteTables.Order());
        Assert.Empty(deleteTables.Except(inJson));
    }

    [Fact]
    public void TypesAndLengthsInTheJsonAreTheOnesTheWriterSends()
    {
        var bySwitch = new Dictionary<string, (string Type, int? Length)>();
        foreach (Match m in SwitchRegex().Matches(Source))
            foreach (var name in Quoted(m.Groups[1].Value)) bySwitch[name] = (TypeName(m.Groups[2].Value), int.Parse(m.Groups[3].Value) is var n and > 0 ? n : null);
        var byParam = new Dictionary<string, HashSet<(string Type, int? Length)>>();
        foreach (var line in Source.Split('\n').Where(l => l.Contains("\"@") && l.Contains("SqlDbType.") && !l.Contains("static SqlParameter P(")))
        {
            var m = ParamRegex().Match(line);
            if (!m.Success) continue;
            int? size = int.TryParse(m.Groups[3].Value, out var s) ? s : null;
            if (!byParam.TryGetValue(m.Groups[1].Value, out var set)) byParam[m.Groups[1].Value] = set = [];
            set.Add((TypeName(m.Groups[2].Value), size));
        }
        foreach (var c in Assumed().Where(c => c.Param is not null))
        {
            if (bySwitch.TryGetValue(c.Name, out var known) && c.Param == "@" + c.Name)
                Assert.Equal((c.Type, c.Length), known);
            else
            {
                Assert.True(byParam.TryGetValue(c.Param!, out var options), $"{c.Table}.{c.Name}: parameter {c.Param} not found in the writer");
                Assert.Contains((c.Type, c.Length), options!);
            }
        }
    }

    [Fact]
    public void ColumnsTheWriterReadsAreNamedInTheStatementsThatReadThem()
    {
        var lines = Source.Split('\n');
        foreach (var c in Assumed().Where(c => c.Use is "read"))
            Assert.Contains(lines, l => l.Contains("dbo." + c.Table) && Regex.IsMatch(l, @"\b" + c.Name + @"\b"));
    }

    [Fact]
    public void JsonAgreesWithTheVerifiedPartOfTheContractSchema()
    {
        var csv = File.ReadAllLines(Path.Combine(Root(), "tests", "fixtures", "contracts", "acrs-schema.csv")).Skip(1)
            .Select(l => l.Trim('"').Split("\",\"")).ToDictionary(p => (p[0], p[2]), p => (Type: p[3], Length: p[4]));
        var verifiedTables = csv.Keys.Select(k => k.Item1).ToHashSet();
        foreach (var c in Assumed().Where(c => verifiedTables.Contains(c.Table)))
        {
            Assert.True(csv.TryGetValue((c.Table, c.Name), out var real), $"{c.Table}.{c.Name} is not in the verified schema");
            Assert.Equal(real.Type, c.Type);
            if (c.Length is { } len) Assert.Equal(real.Length, len.ToString());
        }
    }

    [Fact]
    public void TheSqlScriptListsExactlyTheJsonAssumptions()
    {
        var fromSql = SqlRowRegex().Matches(Sql)
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value == "NULL" ? (int?)null : int.Parse(m.Groups[5].Value)))
            .ToList();
        var fromJson = Assumed().Select(c => (c.Table, c.Name, c.Use, c.Type, c.Length)).ToList();
        Assert.Equal(fromJson.Count, fromSql.Count);
        Assert.Equal(fromJson.Order(), fromSql.Order());
    }

    [Fact]
    public void TheSqlScriptIsReadOnly()
    {
        var text = Regex.Replace(Sql, @"/\*.*?\*/", "", RegexOptions.Singleline);
        text = Regex.Replace(text, @"--[^\n]*", "");
        foreach (Match m in ExecRegex().Matches(text))
            Assert.StartsWith("SELECT", m.Groups[1].Value.TrimStart(), StringComparison.Ordinal);
        text = ExecRegex().Replace(text, "");
        text = Regex.Replace(text, @"N?'(?:[^']|'')*'", "''");
        Assert.False(Regex.IsMatch(text, @"\b(INSERT|UPDATE|DELETE|CREATE|ALTER|DROP|TRUNCATE|MERGE|GRANT|REVOKE|DENY|EXEC|EXECUTE|INTO|DECLARE|BACKUP|DBCC|WAITFOR|OPENROWSET|OPENQUERY|xp_\w+|sp_\w+)\b", RegexOptions.IgnoreCase), "forbidden keyword in the schema script");
        Assert.DoesNotContain("#", text);
        foreach (Match set in Regex.Matches(text, @"^\s*SET\s+(\w+)", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            Assert.Contains(set.Groups[1].Value.ToUpperInvariant(), new[] { "NOCOUNT", "LOCK_TIMEOUT" });
    }

    private static string TypeName(string sqlDbType) => sqlDbType.ToLowerInvariant();

    [GeneratedRegex("\"([^\"]+)\"")] private static partial Regex QuotedRegex();
    [GeneratedRegex(@"INSERT INTO dbo\.(\w+) \(([^)]*)\)")] private static partial Regex InsertRegex();
    [GeneratedRegex(@"dbo\.(\w+|\{table\})")] private static partial Regex TableRegex();
    [GeneratedRegex(@"^\s*((?:""\w+""(?: or )?)+)\s*=>\s*\(SqlDbType\.(\w+), (\d+)\)", RegexOptions.Multiline)] private static partial Regex SwitchRegex();
    [GeneratedRegex(@"""(@\w+)"", SqlDbType\.(\w+),[^;]*?(?:, (\d+))?\);\s*$")] private static partial Regex ParamRegex();
    [GeneratedRegex(@"\(N'(\w+)', N'(\w+)', N'([\w-]+)', N'(\w+)', (NULL|\d+)\)")] private static partial Regex SqlRowRegex();
    [GeneratedRegex(@"EXEC\s*\(\s*N'((?:[^']|'')*)'\s*\)", RegexOptions.IgnoreCase)] private static partial Regex ExecRegex();
}
