using System.Globalization;
using System.Reflection;
using System.Xml.Linq;

namespace Workbench;

/// <summary>What is running: never typed in by hand. Comes from the installed MSIX identity or, for portable and
/// development builds, from the metadata Directory.Build.targets stamps into the executable.</summary>
public sealed record AppVersionInfo(string Version, string Build, string? Commit, DateTimeOffset? BuiltUtc, string Distribution, string? UpdateFeed)
{
    /// <summary>The four-part number MSIX and the .appinstaller feed use (version.build).</summary>
    public Version Comparable => System.Version.TryParse(Build.Length > 0 ? $"{Version}.{Build}" : Version, out var parsed) ? parsed : new Version(0, 0);
    public string Label => Build.Length > 0 ? $"{Version} (build {Build})" : Version;
    public string? ShortCommit => Commit is { Length: > 7 } ? Commit[..7] : Commit;
}

public enum UpdateState { UpToDate, Available, Unknown }

public sealed record UpdateStatus(UpdateState State, string Message, Version? Latest = null);

public interface IAppVersionSource
{
    AppVersionInfo Current { get; }
    Task<UpdateStatus> CheckForUpdatesAsync(CancellationToken token = default);
}

/// <summary>Reads the stamped metadata of the running executable. Desktop adds the MSIX identity on top (PackageVersionSource).</summary>
public class AssemblyVersionSource : IAppVersionSource
{
    public static readonly TimeSpan FeedTimeout = TimeSpan.FromSeconds(10);

    public AssemblyVersionSource(Assembly? assembly = null, string distribution = "Development host")
    {
        Current = Read(assembly ?? Assembly.GetEntryAssembly() ?? typeof(AssemblyVersionSource).Assembly, distribution);
    }

    public AppVersionInfo Current { get; protected set; }

    public static AppVersionInfo Read(Assembly assembly, string distribution)
    {
        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Value is { Length: > 0 })
            .GroupBy(attribute => attribute.Key).ToDictionary(group => group.Key, group => group.Last().Value!);
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = informational.IndexOf('+');
        var fromInformational = plus >= 0 ? informational[..plus] : informational;
        var version = metadata.GetValueOrDefault("WorkbenchVersion")
            ?? (fromInformational.Length > 0 ? fromInformational : assembly.GetName().Version?.ToString(3) ?? "unknown");
        var commit = metadata.GetValueOrDefault("WorkbenchCommit") ?? (plus >= 0 ? informational[(plus + 1)..] : null);
        DateTimeOffset? built = DateTimeOffset.TryParse(metadata.GetValueOrDefault("WorkbenchBuildDate"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
        var feed = Environment.GetEnvironmentVariable("EWCR_UPDATE_FEED") is { Length: > 0 } overridden ? overridden : metadata.GetValueOrDefault("WorkbenchUpdateFeed");
        return new(version, metadata.GetValueOrDefault("WorkbenchBuild") ?? "", commit, built, distribution, feed);
    }

    public virtual Task<UpdateStatus> CheckForUpdatesAsync(CancellationToken token = default) => CheckFeedAsync(Current, token);

    /// <summary>Compares the running version with the .appinstaller file Build-Installer publishes to the team share.</summary>
    public static async Task<UpdateStatus> CheckFeedAsync(AppVersionInfo current, CancellationToken token, HttpClient? http = null)
    {
        if (current.UpdateFeed is not { Length: > 0 } feed)
            return new(UpdateState.Unknown, "This build has no update location. Builds published to the team share with -ShareFolder check that share.");
        string xml;
        try
        {
            xml = Uri.TryCreate(feed, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                ? await (http ?? Shared).GetStringAsync(uri, token).WaitAsync(FeedTimeout, token)
                : await Task.Run(() => File.ReadAllText(uri?.IsFile == true ? uri.LocalPath : feed), token).WaitAsync(FeedTimeout, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TimeoutException or TaskCanceledException && !token.IsCancellationRequested)
        {
            return new(UpdateState.Unknown, $"Could not read the update location ({Reason(ex)}). Check that the team share is reachable.");
        }
        return Compare(current, xml);
    }

    public static UpdateStatus Compare(AppVersionInfo current, string appInstallerXml)
    {
        Version? latest = null;
        try
        {
            var root = XDocument.Parse(appInstallerXml).Root;
            var text = root?.Elements().FirstOrDefault(element => element.Name.LocalName == "MainPackage")?.Attribute("Version")?.Value
                ?? root?.Attribute("Version")?.Value;
            System.Version.TryParse(text, out latest);
        }
        catch (System.Xml.XmlException) { }
        if (latest is null) return new(UpdateState.Unknown, "The update location does not list a version.");
        return Normalize(latest) > Normalize(current.Comparable)
            ? new(UpdateState.Available, $"Version {latest} is available (this is {current.Comparable}).", latest)
            : new(UpdateState.UpToDate, $"You have the latest version ({current.Comparable}).", latest);
    }

    private static Version Normalize(Version value) => new(value.Major, value.Minor, Math.Max(value.Build, 0), Math.Max(value.Revision, 0));

    private static string Reason(Exception ex) => ex switch
    {
        TimeoutException or TaskCanceledException => $"no answer within {FeedTimeout.TotalSeconds:0} seconds",
        FileNotFoundException or DirectoryNotFoundException => "not found",
        UnauthorizedAccessException => "access denied",
        HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code}",
        _ => ex.GetType().Name
    };

    private static readonly HttpClient Shared = new();
}
