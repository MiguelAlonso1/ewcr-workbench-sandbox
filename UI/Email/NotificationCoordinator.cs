using MudBlazor;

namespace Workbench;

/// <summary>
/// The single call the app makes after a successful write: plan, optionally preview, send, and report with snackbars.
/// </summary>
public sealed class NotificationCoordinator(NotificationService service, NotificationSettingsStore settings,
    IDialogService dialogs, ISnackbar snackbar)
{
    /// <param name="recipientRows">
    /// SQL modes: reads tblUsers rows (usrName, usrEMail, active, eMailAssigned) for the given names at send time, because the
    /// loaded data masks other users' addresses. Null (Sample files): the loaded fixture rows already hold the addresses.
    /// </param>
    public async Task NotifyAsync(RequestChange change, Requests data, string mode, string? repositoryUrl = null,
        CancellationToken token = default, RecipientRows? recipientRows = null)
    {
        try
        {
            var order = StatusOrder.FromAcrs(data);
            IRecipientDirectory directory = new AcrsRecipientDirectory(data);
            if (recipientRows is not null)
            {
                // Plan once to learn who would be notified, then fetch only those addresses.
                var names = new CollectingDirectory();
                if (service.Prepare(change, names, order).Count == 0) return;
                IReadOnlyList<System.Text.Json.JsonElement> rows;
                try { rows = await recipientRows(names.Names, token); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    snackbar.Add("Saved, but email addresses could not be read from ACRS; no emails were sent.", Severity.Warning);
                    return;
                }
                directory = new AcrsRecipientDirectory(rows);
            }
            var planned = service.Prepare(change, directory, order);
            if (planned.Count == 0) return;
            foreach (var skipped in planned.Where(p => !p.CanSend))
                snackbar.Add($"No email for {skipped.Notification.RecipientUserName}: {skipped.Recipient.SkipReason}", Severity.Warning);
            var sendable = planned.Where(p => p.CanSend).ToArray();
            if (sendable.Length == 0) return;
            if (!settings.Current.Enabled && mode == "Live")
            {
                snackbar.Add("Email notifications are off; nothing was sent.", Severity.Info);
                return;
            }
            IReadOnlyList<PlannedEmail> chosen = sendable;
            if (settings.Current.PreviewBeforeSending)
            {
                var dialog = await dialogs.ShowAsync<EmailPreviewDialog>("", new DialogParameters<EmailPreviewDialog>
                {
                    { x => x.Items, planned }, { x => x.Channel, service.SenderFor(mode).Channel }, { x => x.RepositoryUrl, repositoryUrl }
                }, new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
                var result = await dialog.Result;
                if (result is null || result.Canceled || result.Data is not IReadOnlyList<PlannedEmail> picked || picked.Count == 0)
                {
                    snackbar.Add("No emails were sent.", Severity.Info);
                    return;
                }
                chosen = picked;
            }
            var outcomes = await service.SendAsync(chosen, mode, repositoryUrl, token);
            foreach (var outcome in outcomes)
            {
                var who = outcome.Planned.Notification.RecipientUserName;
                if (outcome.Result.Sent)
                    snackbar.Add(outcome.Result.Channel == "Outbox" ? $"Email for {who} saved to the outbox." : $"Email sent to {who}.", Severity.Success);
                else
                    snackbar.Add($"Email for {who} failed: {outcome.Result.Error}", Severity.Error);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A notification problem must never undo or hide a successful write.
            snackbar.Add("Notifications failed: " + ex.Message, Severity.Error);
        }
    }
}

/// <summary>Reads tblUsers rows for the named users (see <see cref="NotificationCoordinator.NotifyAsync"/>).</summary>
public delegate Task<IReadOnlyList<System.Text.Json.JsonElement>> RecipientRows(IReadOnlyCollection<string> userNames, CancellationToken token);

/// <summary>A directory that resolves nobody and only records which user names the planner asked for.</summary>
internal sealed class CollectingDirectory : IRecipientDirectory
{
    private readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<string> Names => names;
    public Recipient Resolve(string userName)
    {
        names.Add(userName.Trim());
        return new(userName, null, "not resolved yet");
    }
}
