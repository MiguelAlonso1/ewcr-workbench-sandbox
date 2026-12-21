namespace Workbench;

/// <summary>The app's own data folder: %LOCALAPPDATA%\EWCR, or EWCR_DATA when that is set.</summary>
/// <remarks>On Windows, SpecialFolder.LocalApplicationData ignores the LOCALAPPDATA variable, so the test runners
/// set EWCR_DATA to keep their sample edits, events and settings out of the real folder.</remarks>
public static class DataFolder
{
    public const string Variable = "EWCR_DATA";

    public static string Root =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EWCR");
}
