namespace Workbench;

/// <summary>
/// Installed from the MSIX: the version, build and update location come from the package identity Windows registered.
/// Portable (unpackaged) folder: Windows has no identity for the process, so the executable's stamped metadata is used.
/// </summary>
public sealed class PackageVersionSource : AssemblyVersionSource
{
    private readonly bool packaged;

    public PackageVersionSource() : base(typeof(PackageVersionSource).Assembly, "Portable")
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        try
        {
            var package = Windows.ApplicationModel.Package.Current; // throws when the process has no package identity
            var id = package.Id.Version;
            string? feed = null;
            try { feed = package.GetAppInstallerInfo()?.Uri?.ToString(); } catch (Exception) { }
            Current = Current with
            {
                Version = $"{id.Major}.{id.Minor}.{id.Build}",
                Build = id.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Distribution = "Installed package (MSIX)",
                UpdateFeed = feed ?? Current.UpdateFeed
            };
            packaged = true;
        }
        catch (Exception) { }
    }

    public override async Task<UpdateStatus> CheckForUpdatesAsync(CancellationToken token = default)
    {
        var fromFeed = await base.CheckForUpdatesAsync(token);
        if (fromFeed.State != UpdateState.Unknown || !packaged || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return Packaged(fromFeed);
        try
        {
            var result = await Windows.ApplicationModel.Package.Current.CheckUpdateAvailabilityAsync().AsTask(token).WaitAsync(FeedTimeout, token);
            return result.Availability switch
            {
                Windows.ApplicationModel.PackageUpdateAvailability.Available or Windows.ApplicationModel.PackageUpdateAvailability.Required =>
                    Packaged(new(UpdateState.Available, "A newer version is available from the update feed.")),
                Windows.ApplicationModel.PackageUpdateAvailability.NoUpdates => new(UpdateState.UpToDate, $"You have the latest version ({Current.Comparable})."),
                _ => fromFeed
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested) { return fromFeed; }
    }

    // An installed package updates itself from the .appinstaller feed when it starts.
    private UpdateStatus Packaged(UpdateStatus status) => packaged && status.State == UpdateState.Available
        ? status with { Message = status.Message + " Close and reopen the Workbench to install it." }
        : status;
}
