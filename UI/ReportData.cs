using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workbench;

public sealed record ReportField(string Key, string Label, string Type, string Group, string Source, string Column);
public sealed record ReportSaved(int Id, string Name, string Type, string Owner, string Org, string Last, int Views, string Raw);
public sealed record ReportColumn(string Field, int Width = 140);
public sealed record ReportFilter(string Field, string Operation, string Value);
public sealed record ReportSort(string Field, bool Descending);

public static class ReportColumns
{
    /// <summary>Each field once, first occurrence kept: the grid keys its columns by field, and a repeated key stops rendering.</summary>
    public static List<ReportColumn> DistinctFields(IEnumerable<ReportColumn> columns) =>
        columns.DistinctBy(x => x.Field, StringComparer.OrdinalIgnoreCase).ToList();
}
public sealed record ReportView(string Name, int SavedId, string Preset, string Search, string Group, List<ReportColumn> Columns, List<ReportFilter> Filters, List<ReportSort> Sorts, int? Ewcr = null, string? Status = null, string? Developer = null, DateTime? TargetStart = null, DateTime? TargetEnd = null, ReportCriteria? Criteria = null);
public sealed record ReportRow(int Id, JsonElement Request, JsonElement Dates, JsonElement Release);

public sealed class ReportData
{
    internal static readonly string[] Defaults = ["REQID", "SIMPLEDESC", "SYSTEM", "STATUS", "PROGRAMMER", "TGTDATE"];
    private static readonly HashSet<string> Calculated = ["PASTDUE", "ACTHRS0", "DAYSTOTGT", "HRSVAR", "AGEDAYS", "STATEGRP", "TGTMONTH", "IMPACTCNT", "TARGETWEEK", "CURRENTROLE"];
    internal Dictionary<string, ReportField> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<ReportSaved> Saved { get; } = [];
    internal List<ReportRow> Rows { get; } = [];
    private readonly ILookup<string, JsonElement> assignments;
    private readonly ILookup<int, JsonElement> assignmentsByRequest;
    private readonly DateTime today;

    internal ReportData(Requests data)
    {
        today = data.Today;
        IReadOnlyList<JsonElement> Read(string table) => data.AcrsRows("tbl"+table);
        var users = Read("Users").GroupBy(x => Num(x, "usrId")).ToDictionary(g => g.Key, g => Str(g.First(), "usrName"));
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
        Fields["CURRENTROLE"] = new("CURRENTROLE", "Current role", "S", "C", "", "");
        var dates = Read("RequestDateTime").GroupBy(x => Num(x, "intSysId")).ToDictionary(g => g.Key, g => g.First());
        var releases = Read("Releases").GroupBy(x => Str(x, "releaseDesc")).ToDictionary(g => g.Key, g => g.First());
        var assignmentRows = Read("RequestAssignments");
        assignments = assignmentRows.ToLookup(x => Str(x, "usrName"), StringComparer.OrdinalIgnoreCase);
        assignmentsByRequest = assignmentRows.ToLookup(x => Num(x, "intSysId"));
        foreach (var x in Read("Requests"))
            Rows.Add(new(Num(x, "reqId"), x, dates.GetValueOrDefault(Num(x, "intSysId")), releases.GetValueOrDefault(Str(x, "releaseDesc"))));
    }



    private static JsonElement Prop(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : default;
    private static string Str(JsonElement x, string key) => Prop(x, key).ToString();
    private static int Num(JsonElement x, string key) => Prop(x, key) is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var v) ? v
        : int.TryParse(Prop(x, key).ValueKind == JsonValueKind.String ? Prop(x, key).GetString() : null, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 0;
    // Hours feed sums and charts: anything that is not a plausible, finite, non-negative figure counts as 0 so totals cannot overflow to NaN/Infinity.
    private const double MaxHours = 100_000;
    private static double Hours(JsonElement x, string key) =>
        Prop(x, key) is { ValueKind: JsonValueKind.Number } n && n.TryGetDouble(out var v) && double.IsFinite(v) && v is >= 0 and <= MaxHours ? v : 0;
    private static DateTime? Date(JsonElement x, string key) => Prop(x, key).TryDate();
    private static int Bit(JsonElement x, string key) => Prop(x, key).ValueKind == JsonValueKind.True ? 1 : 0;

    internal DateTime Today => today;
    internal string CurrentRole(ReportRow row)
    {
        var roles = assignmentsByRequest[Num(row.Request, "intSysId")].Where(x => Bit(x, "currentRole") == 1)
            .Select(x => Str(x, "role")).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return roles.Length == 0 ? "" : string.Join(", ", roles);
    }
    internal DateTime? Target(ReportRow row) => Date(row.Request, "targetDate");
    internal bool IsOpen(ReportRow row) => Str(row.Request, "reqState") != "Closed";
    internal string Text(ReportRow row, string key) => Fields.ContainsKey(key) ? Display(Value(row, key)) : "";
    internal bool IsPeerReview(ReportRow row) => Str(row.Request, "status").Contains("Peer Review", StringComparison.OrdinalIgnoreCase);
    internal bool IsImplemented(ReportRow row) => Date(row.Request, "dateImplemented") is not null || Str(row.Request, "status") == "Implemented";
    internal double EstimatedHours(ReportRow row) => Hours(row.Dates, "estPgmrTime");
    internal double ActualHours(ReportRow row) => Hours(row.Dates, "actPgmrTime");
    internal int? Age(ReportRow row) => (today.Date - Date(row.Request, "enteredDateGMT")?.Date)?.Days;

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
                "CURRENTROLE" => CurrentRole(row),
                "IMPACTCNT" => Bit(row.Request, "impactDirectRateCalc") + Bit(row.Request, "impactDirectForms") + Bit(row.Request, "impactDirectReporting"),
                _ => null
            };
        var value = Prop(field.Source switch { "dt" => row.Dates, "rl" => row.Release, _ => row.Request }, field.Column);
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return field.Type switch
        {
            "D" => value.TryDate(),
            "B" => value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null },
            "I" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var i) ? i : null,
            "R" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var r) ? r : null,
            _ => value.ToString()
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
        if (left.GetType() == right.GetType() && left is IComparable comparable) return comparable.CompareTo(right);
        if (IsNumber(left) && IsNumber(right)) return Convert.ToDouble(left, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(right, CultureInfo.InvariantCulture));
        return StringComparer.OrdinalIgnoreCase.Compare(Display(left), Display(right));
    }

    private static bool IsNumber(object value) => value is int or long or double or decimal or float;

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


/// <summary>Report-level criteria edited in the filter bar. Empty collections mean "any".</summary>
public sealed class ReportCriteria
{
    public string Ewcr { get; set; } = "";
    public IEnumerable<string> Systems { get; set; } = new HashSet<string>();
    public IEnumerable<string> Statuses { get; set; } = new HashSet<string>();
    public IEnumerable<string> Developers { get; set; } = new HashSet<string>();
    public IEnumerable<string> Peers { get; set; } = new HashSet<string>();
    public IEnumerable<string> Environments { get; set; } = new HashSet<string>();
    public IEnumerable<string> Roles { get; set; } = new HashSet<string>();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    /// <summary>"", "overdue", "next7" or "month".</summary>
    public string Quick { get; set; } = "";

    internal static readonly (string Key, string Label)[] QuickDates = [("overdue", "Overdue"), ("next7", "Next 7 days"), ("month", "This month")];

    private IEnumerable<int> EwcrNumbers() => (Ewcr ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(x => int.TryParse(x.TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).Where(x => x >= 0);

    public bool Any => Chips().Any();

    public void Clear()
    {
        Ewcr = "";
        Systems = Statuses = Developers = Peers = Environments = Roles = new HashSet<string>();
        From = To = null;
        Quick = "";
    }

    public ReportCriteria Copy() => new()
    {
        Ewcr = Ewcr, Systems = [.. Systems ?? []], Statuses = [.. Statuses ?? []], Developers = [.. Developers ?? []], Peers = [.. Peers ?? []],
        Environments = [.. Environments ?? []], Roles = [.. Roles ?? []], From = From, To = To, Quick = Quick ?? ""
    };

    /// <summary>One closable chip per active criterion: key, icon-free text.</summary>
    public IEnumerable<(string Key, string Text)> Chips()
    {
        static string List(IEnumerable<string>? values) => string.Join(", ", values ?? []);
        if (!string.IsNullOrWhiteSpace(Ewcr)) yield return ("ewcr", $"EWCR {Ewcr.Trim()}");
        if ((Systems ?? []).Any()) yield return ("system", $"System: {List(Systems)}");
        if ((Statuses ?? []).Any()) yield return ("status", $"Status: {List(Statuses)}");
        if ((Developers ?? []).Any()) yield return ("developer", $"Developer: {List(Developers)}");
        if ((Peers ?? []).Any()) yield return ("peer", $"Peer reviewer: {List(Peers)}");
        if ((Environments ?? []).Any()) yield return ("environment", $"Environment: {List(Environments)}");
        if ((Roles ?? []).Any()) yield return ("role", $"Role: {List(Roles)}");
        if (From.HasValue || To.HasValue)
            yield return ("dates", $"Target {From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "…"} → {To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "…"}");
        if (!string.IsNullOrEmpty(Quick)) yield return ("quick", QuickDates.FirstOrDefault(x => x.Key == Quick).Label ?? Quick);
    }

    public void Remove(string key)
    {
        switch (key)
        {
            case "ewcr": Ewcr = ""; break;
            case "system": Systems = new HashSet<string>(); break;
            case "status": Statuses = new HashSet<string>(); break;
            case "developer": Developers = new HashSet<string>(); break;
            case "peer": Peers = new HashSet<string>(); break;
            case "environment": Environments = new HashSet<string>(); break;
            case "role": Roles = new HashSet<string>(); break;
            case "dates": From = To = null; break;
            case "quick": Quick = ""; break;
        }
    }

    private static bool In(IEnumerable<string>? wanted, string actual) => wanted is null || !wanted.Any() || wanted.Contains(actual, StringComparer.OrdinalIgnoreCase);

    public bool Matches(ReportData source, ReportRow row)
    {
        var numbers = EwcrNumbers().ToArray();
        if (!string.IsNullOrWhiteSpace(Ewcr) && !numbers.Contains(row.Id)) return false;
        if (!In(Systems, source.Text(row, "SYSTEM")) || !In(Statuses, source.Text(row, "STATUS")) || !In(Developers, source.Text(row, "PROGRAMMER")) ||
            !In(Peers, source.Text(row, "PGMRPEER")) || !In(Environments, source.Text(row, "ENVIRONMENT"))) return false;
        if ((Roles ?? []).Any() && !(Roles ?? []).Any(x => source.CurrentRole(row).Split(", ").Contains(x, StringComparer.OrdinalIgnoreCase))) return false;
        var target = source.Target(row)?.Date;
        if (From.HasValue && !(target >= From.Value.Date)) return false;
        if (To.HasValue && !(target <= To.Value.Date)) return false;
        var today = source.Today.Date;
        return Quick switch
        {
            "overdue" => source.IsOpen(row) && target < today,
            "next7" => target >= today && target <= today.AddDays(7),
            "month" => target is { } t && t.Year == today.Year && t.Month == today.Month,
            _ => true
        };
    }
}

/// <summary>Typed cell values for one grid row so every column can use the grid's own filter menu.</summary>
public sealed class ReportGridRow(ReportRow row)
{
    public ReportRow Row { get; } = row;
    public int Id => Row.Id;
    public Dictionary<string, string?> Texts { get; } = new();
    public Dictionary<string, DateTime?> Dates { get; } = new();
    public Dictionary<string, double?> Numbers { get; } = new();
    public Dictionary<string, bool?> Flags { get; } = new();
    public Dictionary<string, string> Shown { get; } = new();
}

public sealed record ReportExportInfo(string Report, string Definition, string Filters);
