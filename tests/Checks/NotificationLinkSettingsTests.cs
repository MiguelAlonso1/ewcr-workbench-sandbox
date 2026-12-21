using System.Text.Json.Nodes;
using Workbench;
using Xunit;

public class NotificationLinkSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ewcr-notif-" + Guid.NewGuid().ToString("N"));
    private string PathIn(string name = "notifications.json") => Path.Combine(folder, name);
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("https://acrs.test/ewcr/{id}")]
    [InlineData("HTTPS://acrs.test/view?req={id}&x=1")]
    public void AcceptableTemplates(string? template) => Assert.Null(NotificationOptions.ValidateUrlTemplate(template));

    [Theory]
    [InlineData("http://acrs.test/ewcr/{id}")]
    [InlineData("acrs.test/ewcr/{id}")]
    [InlineData("https://acrs.test/ewcr/")]
    [InlineData("https://{id}")]
    [InlineData("https:///{id}")]
    [InlineData("javascript:alert({id})")]
    public void RejectedTemplates(string template) => Assert.NotNull(NotificationOptions.ValidateUrlTemplate(template));

    [Fact]
    public void ValidTemplateExpandsTheSampleId() =>
        Assert.Equal("https://acrs.test/ewcr/90001", EmailLinks.Expand("https://acrs.test/ewcr/{id}", 90001));

    [Fact]
    public void SaveCreatesFolderAndRoundTrips()
    {
        var path = PathIn();
        new NotificationOptions { Enabled = false, AcrsUrlTemplate = "https://a.test/{id}", WorkbenchUrlTemplate = "https://w.test/{id}" }.Save(path);
        var loaded = NotificationOptions.Load(path);
        Assert.False(loaded.Enabled);
        Assert.Equal("https://a.test/{id}", loaded.AcrsUrlTemplate);
        Assert.Equal("https://w.test/{id}", loaded.WorkbenchUrlTemplate);
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public void SavePreservesUnknownProperties()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(PathIn(), "{\"Future\":{\"a\":1},\"Enabled\":true}");
        new NotificationOptions { AcrsUrlTemplate = "https://a.test/{id}" }.Save(PathIn());
        var json = JsonNode.Parse(File.ReadAllText(PathIn()))!.AsObject();
        Assert.Equal(1, (int)json["Future"]!["a"]!);
        Assert.Equal("https://a.test/{id}", (string)json["AcrsUrlTemplate"]!);
    }

    [Fact]
    public void InvalidJsonOnDiskIsKeptBeforeBeingReplaced()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(PathIn(), "{ not json");
        Assert.True(NotificationOptions.Load(PathIn()).Enabled); // defaults when invalid
        new NotificationOptions { Enabled = false }.Save(PathIn());
        Assert.Equal("{ not json", File.ReadAllText(PathIn() + ".invalid"));
        Assert.False(NotificationOptions.Load(PathIn()).Enabled);
    }

    [Fact]
    public void MissingFileLoadsDefaults()
    {
        var loaded = NotificationOptions.Load(PathIn("absent.json"));
        Assert.Equal("", loaded.AcrsUrlTemplate);
        Assert.True(loaded.PreviewBeforeSending);
    }
}
