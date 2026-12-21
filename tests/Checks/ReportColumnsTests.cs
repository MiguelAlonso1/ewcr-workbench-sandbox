using Workbench;
using Xunit;

namespace Checks;

public class ReportColumnsTests
{
    [Fact]
    public void KeepsTheFirstOfEachFieldIgnoringCase()
    {
        var result = ReportColumns.DistinctFields([new("REQID", 80), new("STATUS"), new("reqid", 300), new("STATUS", 200), new("SYSTEM")]);
        Assert.Equal(["REQID", "STATUS", "SYSTEM"], result.Select(x => x.Field));
        Assert.Equal(80, result[0].Width);
        Assert.Equal(140, result[1].Width);
    }

    [Fact]
    public void EmptyStaysEmpty() => Assert.Empty(ReportColumns.DistinctFields([]));
}
