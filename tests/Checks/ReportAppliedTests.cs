using Workbench;
using Xunit;

namespace Checks;

public sealed class ReportAppliedTests
{
    private static string Describe(ReportFilter f) => $"{f.Field} {f.Operation} {f.Value}".TrimEnd();

    private static ReportCriteria Criteria() => new() { Ewcr = "123", Statuses = new HashSet<string> { "Open", "Hold" } };

    private static List<ReportFilter> Conditions() => [new("A", "equals", "1"), new("B", "contains", "x"), new("C", "is blank", "")];

    [Fact]
    public void BuildListsSearchThenCriteriaThenConditionsWithKeys()
    {
        var applied = ReportApplied.Build(Criteria(), Conditions(), " bug ", Describe);
        Assert.Equal(["search", "criteria:ewcr", "criteria:status", "filter:0", "filter:1", "filter:2"], applied.Select(x => x.Key));
        Assert.Equal("Search: “bug”", applied[0].Text);
        Assert.Equal("EWCR 123", applied[1].Text);
        Assert.Equal("Status: Open, Hold", applied[2].Text);
        Assert.Equal("B contains x", applied[4].Text);
        Assert.Equal("C is blank", applied[5].Text);
    }

    [Fact]
    public void BuildIsEmptyWhenNothingApplied()
    {
        Assert.Empty(ReportApplied.Build(new(), [], "  ", Describe));
        Assert.False(ReportApplied.IsDirty(new(), [], "  "));
    }

    [Fact]
    public void RemoveSearch()
    {
        var search = "bug";
        var filters = Conditions();
        ReportApplied.Remove("search", Criteria(), filters, ref search);
        Assert.Equal("", search);
        Assert.Equal(3, filters.Count);
    }

    [Fact]
    public void RemoveCriteriaOnlyClearsThatChip()
    {
        var criteria = Criteria();
        var search = "s";
        ReportApplied.Remove("criteria:status", criteria, Conditions(), ref search);
        Assert.Equal("EWCR 123", Assert.Single(criteria.Chips()).Text);
        Assert.Equal("s", search);
    }

    [Fact]
    public void RemovingAConditionShiftsLaterIndexes()
    {
        var filters = Conditions();
        var search = "";
        ReportApplied.Remove("filter:1", new(), filters, ref search);
        Assert.Equal(["A", "C"], filters.Select(x => x.Field));
        var applied = ReportApplied.Build(new(), filters, search, Describe);
        Assert.Equal(["filter:0", "filter:1"], applied.Select(x => x.Key));
        Assert.Equal("C is blank", applied[1].Text);
    }

    [Fact]
    public void RemoveIgnoresUnknownOrOutOfRangeKeys()
    {
        var filters = Conditions();
        var search = "s";
        ReportApplied.Remove("filter:9", Criteria(), filters, ref search);
        ReportApplied.Remove("filter:x", Criteria(), filters, ref search);
        ReportApplied.Remove("other", Criteria(), filters, ref search);
        Assert.Equal(3, filters.Count);
        Assert.Equal("s", search);
    }

    [Fact]
    public void ClearAllClearsAppliedButNotDefinitionState()
    {
        var criteria = Criteria();
        var filters = Conditions();
        var search = "bug";
        List<ReportFilter> definition = [new("STATUS", "equals", "Open")];
        List<ReportColumn> columns = [new("REQID")];
        List<ReportSort> sorts = [new("REQID", true)];
        var group = "STATUS";
        ReportApplied.ClearAll(criteria, filters, ref search);
        Assert.False(criteria.Any);
        Assert.Empty(filters);
        Assert.Equal("", search);
        Assert.Single(definition);
        Assert.Single(columns);
        Assert.Single(sorts);
        Assert.Equal("STATUS", group);
        Assert.False(ReportApplied.IsDirty(criteria, filters, search));
    }

    [Theory]
    [InlineData("x", false, 0, true)]
    [InlineData("", true, 0, true)]
    [InlineData("", false, 1, true)]
    [InlineData("", false, 0, false)]
    public void IsDirtyWhenAnythingIsApplied(string search, bool criteria, int conditions, bool expected)
    {
        var c = new ReportCriteria();
        if (criteria) c.Ewcr = "5";
        var filters = Conditions().Take(conditions).ToList();
        Assert.Equal(expected, ReportApplied.IsDirty(c, filters, search));
    }
}
