namespace Workbench;

/// <summary>What happened when one email was handed to classic Outlook.</summary>
public enum OutlookOutcome
{
    Sent,
    OutlookNotInstalled,
    NewOutlookOnly,
    BlockedByPolicy,
    OutlookNotRunningOrProfileMissing,
    Timeout,
    Unknown
}

public enum MessageLevel { Success, Info, Warning, Error }

/// <summary>
/// Decides what an Outlook failure means and what the user is told. Pure logic (no COM), so it is tested on any platform;
/// the Desktop sender only talks to COM and hands every exception or missing ProgID to this class.
/// Rules: nothing is retried automatically (a retry could send a second copy); the text never contains an email address or the
/// raw exception message (COM messages can echo recipients); "sent" is claimed only for <see cref="OutlookOutcome.Sent"/>.
/// </summary>
public static class OutlookClassifier
{
    /// <summary>Longest wait for Outlook to start and accept one message.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);

    /// <summary>Failed emails are never re-sent by the app; the user decides (see the outbox copy).</summary>
    public const bool RetryAutomatically = false;

    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private const int ServerExecFailure = unchecked((int)0x80080005);
    private const int RpcUnavailable = unchecked((int)0x800706BA);
    private const int RpcFailed = unchecked((int)0x800706BE);
    private const int RpcDisconnected = unchecked((int)0x80010108);
    private const int RpcServerUnavailable = unchecked((int)0x800706B5);
    private const int Abort = unchecked((int)0x80004004);
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int MapiLogonFailed = unchecked((int)0x80040111);
    private const int MapiFailOneProvider = unchecked((int)0x8004011D);
    private const int MapiNotInitialized = unchecked((int)0x80040605);
    private const int MapiNetworkError = unchecked((int)0x80040115);

    /// <summary>Outcome when the "Outlook.Application" ProgID is not registered. Without COM classic Outlook is absent; the new Outlook may still be running.</summary>
    public static OutlookOutcome ForMissingProgId(bool newOutlookRunning) =>
        newOutlookRunning ? OutlookOutcome.NewOutlookOnly : OutlookOutcome.OutlookNotInstalled;

    public static OutlookOutcome Classify(Exception exception) => exception switch
    {
        TimeoutException => OutlookOutcome.Timeout,
        UnauthorizedAccessException => OutlookOutcome.BlockedByPolicy,
        _ => FromHResult(exception.HResult)
    };

    public static OutlookOutcome FromHResult(int hresult) => hresult switch
    {
        ClassNotRegistered => OutlookOutcome.OutlookNotInstalled,
        Abort or AccessDenied => OutlookOutcome.BlockedByPolicy,
        ServerExecFailure or RpcUnavailable or RpcFailed or RpcDisconnected or RpcServerUnavailable
            or MapiLogonFailed or MapiFailOneProvider or MapiNotInitialized or MapiNetworkError => OutlookOutcome.OutlookNotRunningOrProfileMissing,
        _ => OutlookOutcome.Unknown
    };

    /// <summary>Technical code for support, safe to show: the exception type and HRESULT only.</summary>
    public static string Detail(Exception exception) => $"{exception.GetType().Name} 0x{(uint)exception.HResult:X8}";

    public static string Message(OutlookOutcome outcome, string? detail = null) => outcome switch
    {
        OutlookOutcome.Sent => "Outlook accepted the email for sending. Check Sent Items to confirm delivery.",
        OutlookOutcome.OutlookNotInstalled => "Classic Outlook is not installed on this computer, so the email was not sent.",
        OutlookOutcome.NewOutlookOnly => "Only the new Outlook for Windows was found. It cannot be automated; switch to classic Outlook. The email was not sent.",
        OutlookOutcome.BlockedByPolicy => "Outlook blocked the Workbench from sending (a security prompt was declined or a policy forbids programmatic access). The email was not sent.",
        OutlookOutcome.OutlookNotRunningOrProfileMissing => "Outlook could not be reached or has no signed-in mail profile. Open classic Outlook, sign in, and send again. The email was not sent.",
        OutlookOutcome.Timeout => "Outlook did not answer within " + (int)Timeout.TotalSeconds + " seconds. The email may or may not have been sent: check Sent Items before sending it again.",
        _ => "Outlook could not send the email" + (detail is null ? "." : $" ({detail}).")
    };

    public static SendResult ToResult(string channel, OutlookOutcome outcome, string? detail = null) =>
        outcome == OutlookOutcome.Sent
            ? SendResult.Ok(channel) with { Outcome = outcome }
            : SendResult.Fail(channel, Message(outcome, detail)) with { Outcome = outcome };

    public static SendResult ToResult(string channel, Exception exception)
    {
        var outcome = Classify(exception);
        return ToResult(channel, outcome, outcome == OutlookOutcome.Unknown ? Detail(exception) : null);
    }
}

/// <summary>The one line the UI shows per email, and how serious it is. Identifies the person by user name, never by address.</summary>
public static class OutcomeMessage
{
    public static (string Text, MessageLevel Level) For(EmailOutcome outcome)
    {
        var who = outcome.Planned.Notification.RecipientUserName;
        var r = outcome.Result;
        if (r.Sent)
            return r.Channel == "Outbox"
                ? ($"Email for {who} saved to the outbox (not sent).", MessageLevel.Success)
                : ($"Email for {who}: {OutlookClassifier.Message(OutlookOutcome.Sent)}", MessageLevel.Success);
        if (r.Channel == "Skipped") return ($"No email for {who}: {r.Error}", MessageLevel.Warning);
        return ($"Email for {who} was NOT sent. {r.Error}", MessageLevel.Error);
    }
}
