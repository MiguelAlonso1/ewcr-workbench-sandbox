namespace Workbench;

/// <summary>Looks up the Outlook.Application ProgID the sender uses. It only reads the registry; it never starts Outlook.</summary>
public sealed class OutlookProbe : IOutlookProbe
{
    public bool IsInstalled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return Type.GetTypeFromProgID("Outlook.Application") is not null; }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException or System.Security.SecurityException) { return false; }
    }
}
