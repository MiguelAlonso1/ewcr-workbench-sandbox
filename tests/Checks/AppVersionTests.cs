using Workbench;
using Xunit;

namespace Checks;

public sealed class AppVersionTests
{
    private static AppVersionInfo Running(string version = "1.1.4", string build = "1", string? feed = null) =>
        new(version, build, "da85c841bc31dabaa6a02d00a1b8be234fe44489", DateTimeOffset.UnixEpoch, "Portable", feed);

    private static string Feed(string version) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <AppInstaller Uri="\\server\share\EWCR-Workbench.appinstaller" Version="{version}" xmlns="http://schemas.microsoft.com/appx/appinstaller/2021">
          <MainPackage Name="Ewcr.Workbench" Publisher="CN=EWCR Workbench" Version="{version}" ProcessorArchitecture="x64" Uri="\\server\share\x.msix" />
        </AppInstaller>
        """;

    [Fact]
    public void StampedMetadataIsRead()
    {
        // The test assembly carries no Workbench metadata, so this exercises the fallbacks; DevHost's is checked below.
        var info = AssemblyVersionSource.Read(typeof(AppVersionTests).Assembly, "Development host");
        Assert.False(string.IsNullOrWhiteSpace(info.Version));
        Assert.Equal("Development host", info.Distribution);
    }

    [Fact]
    public void DevHostCarriesVersionFromDesktopProject()
    {
        var devHost = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "DevHost", "bin", "Debug", "net11.0", "DevHost.dll");
        if (!File.Exists(devHost)) return; // DevHost not built in this run
        var project = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Desktop", "Desktop.csproj"));
        var expected = System.Text.RegularExpressions.Regex.Match(project, "<ApplicationDisplayVersion>([0-9.]+)<").Groups[1].Value;
        var context = new System.Runtime.Loader.AssemblyLoadContext("devhost-metadata", isCollectible: true);
        try
        {
            var info = AssemblyVersionSource.Read(context.LoadFromAssemblyPath(Path.GetFullPath(devHost)), "Development host");
            Assert.Equal(expected, info.Version);
            Assert.NotNull(info.BuiltUtc);
        }
        finally { context.Unload(); }
    }

    [Theory]
    [InlineData("1.1.5.2", UpdateState.Available)]
    [InlineData("1.1.4.2", UpdateState.Available)]
    [InlineData("1.1.4.1", UpdateState.UpToDate)]
    [InlineData("1.1.3.1", UpdateState.UpToDate)]
    public void FeedVersionIsComparedWithTheRunningBuild(string published, UpdateState expected)
    {
        var status = AssemblyVersionSource.Compare(Running(), Feed(published));
        Assert.Equal(expected, status.State);
        Assert.Equal(Version.Parse(published), status.Latest);
    }

    [Theory]
    [InlineData("<bad")]
    [InlineData("<AppInstaller />")]
    public void UnreadableFeedIsUnknown(string xml) =>
        Assert.Equal(UpdateState.Unknown, AssemblyVersionSource.Compare(Running(), xml).State);

    [Fact]
    public async Task MissingFeedOrShareIsReportedNotThrown()
    {
        Assert.Equal(UpdateState.Unknown, (await AssemblyVersionSource.CheckFeedAsync(Running(), CancellationToken.None)).State);
        var gone = await AssemblyVersionSource.CheckFeedAsync(Running(feed: Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".appinstaller")), CancellationToken.None);
        Assert.Equal(UpdateState.Unknown, gone.State);
        Assert.Contains("not found", gone.Message);
    }

    [Fact]
    public async Task FeedFileIsRead()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".appinstaller");
        File.WriteAllText(file, Feed("1.2.0.1"));
        try { Assert.Equal(UpdateState.Available, (await AssemblyVersionSource.CheckFeedAsync(Running(feed: file), CancellationToken.None)).State); }
        finally { File.Delete(file); }
    }

    [Fact]
    public void LabelsAndShortCommit()
    {
        Assert.Equal("1.1.4 (build 1)", Running().Label);
        Assert.Equal("da85c84", Running().ShortCommit);
        Assert.Equal(new Version(1, 1, 4, 1), Running().Comparable);
    }
}
