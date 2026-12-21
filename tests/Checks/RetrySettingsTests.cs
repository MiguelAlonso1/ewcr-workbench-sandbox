using Workbench;
using Xunit;

public class RetrySettingsTests
{
    private static Connections Live(string db)=>new(){Mode="Live",AcrsServer="s",AcrsDatabase=db,ErnieServer="s",ErnieDatabase="e"};

    [Fact]
    public void SavedSettingsWinOverTheLastAttempt()
    {
        var chosen=Connections.ForRetry(Live("Acrs"),Live("Acrs"));
        Assert.Equal("Acrs",chosen.AcrsDatabase);
    }

    [Fact]
    public void WithoutASavedFileTheLastGoodSettingsAreUsed()
    {
        var committed=Live("Acrs");
        Assert.Same(committed,Connections.ForRetry(committed,null));
    }

    [Fact]
    public void RetryReadsTheFileAfreshSoACorrectedSaveIsHonoured()
    {
        var path=Path.Combine(Path.GetTempPath(),"retry-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(Live("Wrong")));
            Assert.Equal("Wrong",Connections.ForRetry(Live("Acrs"),Connections.Read(path)).AcrsDatabase);
            File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(Live("Right")));
            Assert.Equal("Right",Connections.ForRetry(Live("Acrs"),Connections.Read(path)).AcrsDatabase);
        }
        finally { File.Delete(path); }
    }
}
