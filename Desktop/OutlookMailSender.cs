using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Workbench;

/// <summary>
/// Sends through the signed-in user's own Outlook (classic desktop) using late-bound COM, so no extra package or interop assembly is needed.
/// The message is sent from the account Outlook uses by default; nothing is stored by the Workbench.
/// This class is only the COM wrapper: what a failure means, what the user reads, and the no-retry rule live in
/// <see cref="OutlookClassifier"/> (Core, unit-tested). Nothing here logs or returns recipient addresses.
/// </summary>
public sealed class OutlookMailSender : IOutlookMailSender
{
    public string Channel => "Outlook";

    public async Task<SendResult> SendAsync(EmailMessage message, CancellationToken token = default)
    {
        if (!OperatingSystem.IsWindows()) return OutlookClassifier.ToResult(Channel, OutlookOutcome.OutlookNotInstalled);
        var source = new TaskCompletionSource<SendResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        // COM objects of Outlook want a single-threaded apartment; the UI thread must not block while Outlook starts.
        var thread = new Thread(() =>
        {
            try { source.TrySetResult(Send(message)); }
            catch (Exception ex) { source.TrySetResult(OutlookClassifier.ToResult(Channel, ex)); }
        }) { IsBackground = true, Name = "Outlook mail" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            return await source.Task.WaitAsync(OutlookClassifier.Timeout, token);
        }
        catch (TimeoutException)
        {
            // The worker thread may still be inside Outlook; the message might yet be sent, so the result says so and nothing is retried.
            return OutlookClassifier.ToResult(Channel, OutlookOutcome.Timeout);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private SendResult Send(EmailMessage message)
    {
        object? app = null, item = null;
        try
        {
            var type = Type.GetTypeFromProgID("Outlook.Application");
            if (type is null)
                return OutlookClassifier.ToResult(Channel, OutlookClassifier.ForMissingProgId(Process.GetProcessesByName("olk").Length > 0));
            app = Activator.CreateInstance(type);
            if (app is null) return OutlookClassifier.ToResult(Channel, OutlookOutcome.OutlookNotRunningOrProfileMissing);
            dynamic outlook = app;
            item = outlook.CreateItem(0); // olMailItem
            dynamic mail = item!;
            mail.To = message.To;
            mail.Subject = message.Subject;
            mail.HTMLBody = message.Html;
            mail.Send();
            return OutlookClassifier.ToResult(Channel, OutlookOutcome.Sent);
        }
        catch (Exception ex)
        {
            return OutlookClassifier.ToResult(Channel, ex);
        }
        finally
        {
            if (item is not null && Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item);
            if (app is not null && Marshal.IsComObject(app)) Marshal.FinalReleaseComObject(app);
        }
    }
}
