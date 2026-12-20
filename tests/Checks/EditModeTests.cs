using Xunit;

namespace Workbench.Checks;

public sealed class EditModeTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ewcr-editmode-").FullName;
    private string Settings => Path.Combine(folder, "editing.json");
    public void Dispose() => Directory.Delete(folder, true);

    private static Connections Live(string server, string database) =>
        new() { Mode = "Live", AcrsServer = server, AcrsDatabase = database, ErnieServer = server, ErnieDatabase = "Ernie" };

    private static void Use(EditMode edit, Connections c) => edit.Use(c, Fixtures.Root, @"AETH\N900001", "Test Developer");

    [Fact]
    public void LiveEditingStaysOnAcrossReloadsOfTheConfirmedTarget()
    {
        var edit = new EditMode(Settings);
        Use(edit, Live("srv-a", "AcrsA"));
        Assert.False(edit.IsEnabled);
        edit.Set(true);
        Use(edit, Live("srv-a", "AcrsA"));
        Assert.True(edit.IsEnabled);
    }

    [Theory]
    [InlineData("srv-b", "AcrsA")]
    [InlineData("srv-a", "AcrsB")]
    public void SwitchingToAnotherLiveTargetTurnsEditingOff(string server, string database)
    {
        var edit = new EditMode(Settings);
        Use(edit, Live("srv-a", "AcrsA"));
        edit.Set(true);
        Use(edit, Live(server, database));
        Assert.False(edit.IsEnabled);
        Use(edit, Live("srv-a", "AcrsA"));
        Assert.False(edit.IsEnabled);
    }

    [Fact]
    public void LiveIsOffAfterRestartAndAfterComingFromSample()
    {
        var first = new EditMode(Settings);
        Use(first, new Connections());
        first.Set(true);
        Assert.True(first.IsEnabled);
        Use(first, Live("srv-a", "AcrsA"));
        Assert.False(first.IsEnabled);
        first.Set(true);

        var restarted = new EditMode(Settings);
        Use(restarted, Live("srv-a", "AcrsA"));
        Assert.False(restarted.IsEnabled);
    }
}
