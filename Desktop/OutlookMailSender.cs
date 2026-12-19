using System.Runtime.InteropServices;

namespace Workbench;

/// <summary>
/// Sends through the signed-in user's own Outlook (classic desktop) using late-bound COM, so no extra package or interop assembly is needed.
/// The message is sent from the account Outlook uses by default; nothing is stored by the Workbench.
/// </summary>
public sealed class OutlookMailSender : IOutlookMailSender
{
    public string Channel => "Outlook";

    public Task<SendResult> SendAsync(EmailMessage message, CancellationToken token = default)
    {
        if (!OperatingSystem.IsWindows()) return Task.FromResult(SendResult.Fail(Channel, "Outlook is only available on Windows."));
        var source = new TaskCompletionSource<SendResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        // COM objects of Outlook want a single-threaded apartment; the UI thread must not block while Outlook starts.
        var thread = new Thread(() => source.SetResult(Send(message))) { IsBackground = true, Name = "Outlook mail" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return source.Task.WaitAsync(token);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private SendResult Send(EmailMessage message)
    {
        object? app = null, item = null;
        try
        {
            var type = Type.GetTypeFromProgID("Outlook.Application");
            if (type is null) return SendResult.Fail(Channel, "Outlook is not installed on this computer (classic Outlook is required; the new Outlook for Windows has no automation).");
            app = Activator.CreateInstance(type);
            if (app is null) return SendResult.Fail(Channel, "Outlook could not be started.");
            dynamic outlook = app;
            item = outlook.CreateItem(0); // olMailItem
            dynamic mail = item!;
            mail.To = message.To;
            mail.Subject = message.Subject;
            mail.HTMLBody = message.Html;
            mail.Send();
            return SendResult.Ok(Channel);
        }
        catch (COMException ex)
        {
            return SendResult.Fail(Channel, Describe(ex));
        }
        catch (Exception ex) when (ex is InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException)
        {
            return SendResult.Fail(Channel, "Outlook refused the request: " + ex.Message);
        }
        finally
        {
            if (item is not null && Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item);
            if (app is not null && Marshal.IsComObject(app)) Marshal.FinalReleaseComObject(app);
        }
    }

    private static string Describe(COMException ex) => (uint)ex.HResult switch
    {
        0x80080005 or 0x800706BA or 0x800706BE => "Outlook could not be started or is not responding. Open Outlook once, sign in, and try again.",
        0x80004004 or 0x80040154 => "Outlook blocked the program from sending (a security prompt was declined, or a policy blocks programmatic access).",
        0x80020009 => "Outlook rejected the message. Check that your mail profile is signed in and the recipient address is valid.",
        _ => $"Outlook error 0x{(uint)ex.HResult:X8}: {ex.Message}"
    };
}
