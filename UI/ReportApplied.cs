namespace Workbench;

/// <summary>One thing the user has applied on top of the current view: a search, a criterion or a condition.</summary>
public sealed record AppliedFilter(string Key, string Text);

/// <summary>The single list of everything applied (search, filter-sheet criteria, "more conditions") so the chip row, badge, export and Clear all agree.</summary>
public static class ReportApplied
{
    private const string CriteriaPrefix = "criteria:";
    private const string FilterPrefix = "filter:";

    public static IReadOnlyList<AppliedFilter> Build(ReportCriteria criteria, IReadOnlyList<ReportFilter> filters, string search, Func<ReportFilter, string> describe)
    {
        var list = new List<AppliedFilter>();
        if (!string.IsNullOrWhiteSpace(search)) list.Add(new("search", $"Search: “{search.Trim()}”"));
        foreach (var chip in criteria.Chips()) list.Add(new(CriteriaPrefix + chip.Key, chip.Text));
        for (var i = 0; i < filters.Count; i++) list.Add(new(FilterPrefix + i, describe(filters[i])));
        return list;
    }

    public static void Remove(string key, ReportCriteria criteria, List<ReportFilter> filters, ref string search)
    {
        if (key == "search") search = "";
        else if (key.StartsWith(CriteriaPrefix, StringComparison.Ordinal)) criteria.Remove(key[CriteriaPrefix.Length..]);
        else if (key.StartsWith(FilterPrefix, StringComparison.Ordinal) && int.TryParse(key[FilterPrefix.Length..], out var index) && index >= 0 && index < filters.Count)
            filters.RemoveAt(index);
    }

    /// <summary>Clears search, criteria and conditions only; the view's own definition, group, columns and sorts stay.</summary>
    public static void ClearAll(ReportCriteria criteria, List<ReportFilter> filters, ref string search)
    {
        criteria.Clear();
        filters.Clear();
        search = "";
    }

    public static bool IsDirty(ReportCriteria criteria, IReadOnlyList<ReportFilter> filters, string search) =>
        !string.IsNullOrWhiteSpace(search) || criteria.Any || filters.Count > 0;
}
