using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workbench;

internal sealed record ReportField(string Key, string Label, string Type, string Group, string Source, string Column);
internal sealed record ReportSaved(int Id, string Name, string Type, string Owner, string Org, string Last, int Views, string Raw);
internal sealed record ReportColumn(string Field, int Width = 140);
internal sealed record ReportFilter(string Field, string Operation, string Value);
internal sealed record ReportSort(string Field, bool Descending);
internal sealed record ReportView(string Name, int SavedId, string Preset, string Search, string Group, List<ReportColumn> Columns, List<ReportFilter> Filters, List<ReportSort> Sorts, int? Ewcr = null, string? Status = null, string? Developer = null, DateTime? TargetStart = null, DateTime? TargetEnd = null);
internal sealed record ReportRow(int Id, JsonElement Request, JsonElement Dates, JsonElement Release);

internal sealed class ReportData
{
    internal static readonly string[] Defaults = ["REQID", "SIMPLEDESC", "SYSTEM", "STATUS", "PROGRAMMER", "TGTDATE"];
    private static readonly HashSet<string> Calculated = ["PASTDUE", "ACTHRS0", "DAYSTOTGT", "HRSVAR", "AGEDAYS", "STATEGRP", "TGTMONTH", "IMPACTCNT", "TARGETWEEK"];
    internal Dictionary<string, ReportField> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<ReportSaved> Saved { get; } = [];
    internal List<ReportRow> Rows { get; } = [];
    private readonly ILookup<string, JsonElement> assignments;
    private readonly DateTime today;

    internal ReportData(Requests data)
    {
        today = data.Today;
        IReadOnlyList<JsonElement> Read(string table) => data.AcrsRows("tbl"+table);
        var users = Read("Users").ToDictionary(x => Num(x, "usrId"), x => Str(x, "usrName"));
        foreach (var x in Read("ReportDefs"))
            Saved.Add(new(Num(x, "rptId"), Str(x, "rptDesc"), Str(x, "rptType"), users.GetValueOrDefault(Num(x, "usrId"), ""), Str(x, "org"), Str(x, "lastRunGMT"), Num(x, "views"), Str(x, "rptDef")));
        foreach (var x in Read("ReportFields"))
        {
            var key = Str(x, "fldName");
            var match = Regex.Match(Str(x, "sqlFldName"), @"^(r|dt|rl)\.\[([A-Za-z][A-Za-z0-9]*)\]$");
            if (match.Success || Calculated.Contains(key))
                Fields[key] = new(key, Str(x, "displayFldName"), Str(x, "fldType"), Str(x, "rptGrp"), match.Groups[1].Value, match.Groups[2].Value);
        }
        Fields["TARGETWEEK"] = new("TARGETWEEK", "Target week", "D", "R", "", "");
        var dates = Read("RequestDateTime").ToDictionary(x => Num(x, "intSysId"));
        var releases = Read("Releases").ToDictionary(x => Str(x, "releaseDesc"));
        assignments = Read("RequestAssignments").ToLookup(x => Str(x, "usrName"), StringComparer.OrdinalIgnoreCase);
        foreach (var x in Read("Requests"))
            Rows.Add(new(Num(x, "reqId"), x, dates.GetValueOrDefault(Num(x, "intSysId")), releases.GetValueOrDefault(Str(x, "releaseDesc"))));
    }



    private static JsonElement Prop(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : default;
    private static string Str(JsonElement x, string key) => Prop(x, key).ToString();
    private static int Num(JsonElement x, string key) => Prop(x, key).GetInt32();
    private static double Hours(JsonElement x, string key) => Prop(x, key).ValueKind == JsonValueKind.Number ? Prop(x, key).GetDouble() : 0;
    private static DateTime? Date(JsonElement x, string key) => Prop(x, key).TryDate();
    private static int Bit(JsonElement x, string key) => Prop(x, key).ValueKind == JsonValueKind.True ? 1 : 0;

    internal object? Value(ReportRow row, string key)
    {
        var field = Fields[key];
        var target = Date(row.Request, "targetDate");
        if (field.Source.Length == 0)
            return key switch
            {
                "PASTDUE" => target < today.Date.AddHours(8) ? "Past" : "OK",
                "ACTHRS0" => Hours(row.Dates, "actPgmrTime"),
                "DAYSTOTGT" => (target?.Date - today.Date)?.Days,
                "HRSVAR" => Hours(row.Dates, "actPgmrTime") - Hours(row.Dates, "estPgmrTime"),
                "AGEDAYS" => (today.Date - Date(row.Request, "enteredDateGMT")?.Date)?.Days,
                "STATEGRP" => Str(row.Request, "reqState") == "Closed" ? "Done" : Str(row.Request, "priority") == "Critical" ? "Hot" : "Active",
                "TGTMONTH" => target?.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                "TARGETWEEK" => target?.Date.AddDays(-((int)target.Value.DayOfWeek + 6) % 7),
                "IMPACTCNT" => Bit(row.Request, "impactDirectRateCalc") + Bit(row.Request, "impactDirectForms") + Bit(row.Request, "impactDirectReporting"),
                _ => null
            };
        var value = Prop(field.Source switch { "dt" => row.Dates, "rl" => row.Release, _ => row.Request }, field.Column);
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return field.Type switch
        {
            "D" => value.TryDate(), "B" => value.GetBoolean(), "I" => value.GetInt32(), "R" => value.GetDouble(), _ => value.ToString()
        };
    }

    internal IEnumerable<ReportRow> Scope(ReportSaved? report)
    {
        if (report?.Type is not ("M" or "A")) return Rows;
        var assigned = assignments[report.Owner].ToLookup(x => Num(x, "intSysId"));
        var rows = Rows.Where(x => assigned.Contains(Num(x.Request, "intSysId")));
        return report.Type == "A" ? rows.OrderBy(x => x.Id) : rows
            .Where(x => Date(x.Request, "dateImplemented") is null)
            .OrderByDescending(x => assigned[Num(x.Request, "intSysId")].Any(a => Bit(a, "currentRole") == 1))
            .ThenBy(x => Date(x.Request, "targetDate")).ThenBy(x => x.Id);
    }

    internal static string Display(object? value) => value switch
    {
        null => "", DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool bit => bit ? "Yes" : "No", _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    internal static int Compare(object? left, object? right)
    {
        if (left is null) return right is null ? 0 : -1;
        if (right is null) return 1;
        if (left is string s && right is string t)
        {
            var result = CultureInfo.InvariantCulture.CompareInfo.Compare(s, t, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
            return result == 0 ? StringComparer.OrdinalIgnoreCase.Compare(s, t) : result;
        }
        return ((IComparable)left).CompareTo(right);
    }

    internal bool Matches(ReportRow row, ReportFilter filter)
    {
        var cell = Value(row, filter.Field);
        if (filter.Operation == "is blank") return cell is null || Display(cell) == "";
        if (cell is null) return false;
        var term = filter.Value;
        if (cell is DateTime date)
        {
            if (filter.Operation == "next 7 days") return date.Date >= today.Date && date.Date <= today.Date.AddDays(7);
            return DateTime.TryParse(term, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) &&
                Accept(date.Date.CompareTo(parsed.Date), filter.Operation);
        }
        if (cell is bool bit) return bit == (term.ToLowerInvariant() is "yes" or "1" or "true");
        if (cell is not string)
            return double.TryParse(term, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                Accept(Convert.ToDouble(cell, CultureInfo.InvariantCulture).CompareTo(number), filter.Operation);
        var text = Display(cell);
        return filter.Operation switch
        {
            "contains" => text.Contains(term, StringComparison.OrdinalIgnoreCase),
            "in list" => term.Split(',', StringSplitOptions.TrimEntries).Contains(text, StringComparer.OrdinalIgnoreCase),
            _ => text.Equals(term, StringComparison.OrdinalIgnoreCase)
        };
    }

    private static bool Accept(int comparison, string operation) => operation switch
    {
        "from" or "at least" => comparison >= 0, "through" or "at most" => comparison <= 0, _ => comparison == 0
    };
}

internal static class ReportJson
{
    internal static DateTime? TryDate(this JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.TryGetDateTime(out var date) ? date : null;
}
