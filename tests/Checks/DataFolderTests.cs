using Workbench;
using Xunit;

namespace Checks;

[Collection("environment")]
public class DataFolderTests
{
    [Fact]
    public void UsesOverrideWhenSet()
    {
        var before = Environment.GetEnvironmentVariable(DataFolder.Variable);
        var custom = Path.Combine(Path.GetTempPath(), "ewcr-data-test");
        try
        {
            Environment.SetEnvironmentVariable(DataFolder.Variable, custom);
            Assert.Equal(custom, DataFolder.Root);
            Assert.Equal(custom, Account.Folder);
            Assert.Equal(custom, WriteContext.DefaultFolder);
        }
        finally { Environment.SetEnvironmentVariable(DataFolder.Variable, before); }
    }

    [Fact]
    public void DefaultsToLocalAppDataEwcr()
    {
        var before = Environment.GetEnvironmentVariable(DataFolder.Variable);
        try
        {
            Environment.SetEnvironmentVariable(DataFolder.Variable, null);
            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EWCR"), DataFolder.Root);
        }
        finally { Environment.SetEnvironmentVariable(DataFolder.Variable, before); }
    }
}
