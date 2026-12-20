namespace Workbench;

/// <summary>One planned email: the notification, who it goes to, and why it cannot be sent (if so).</summary>
public record PlannedEmail(Notification Notification, Recipient Recipient)
{
    public bool CanSend => Recipient.CanSend;
}

public record EmailOutcome(PlannedEmail Planned, SendResult Result);

/// <summary>Turns an HTML email out of a notification; implemented in UI with Blazor's HtmlRenderer.</summary>
public interface IEmailRenderer
{
    Task<string> RenderHtmlAsync(Notification notification, EmailLinks links);
}

public sealed class NotificationService(NotificationSettingsStore settings, IEmailRenderer renderer,
    OutboxMailSender outbox, IOutlookMailSender? outlook = null)
{
    public bool OutlookAvailable => outlook is not null;

    public IReadOnlyList<PlannedEmail> Prepare(RequestChange change, IRecipientDirectory directory, StatusOrder? order = null) =>
        NotificationPlanner.Plan(change, order).Select(n => new PlannedEmail(n, directory.Resolve(n.RecipientUserName))).ToArray();

    public IMailSender SenderFor(string mode) => MailSenderSelector.Choose(mode, settings.Current.Enabled, outbox, outlook);

    public async Task<EmailMessage> BuildAsync(PlannedEmail planned, string? repositoryUrl)
    {
        var links = EmailLinks.For(planned.Notification.ReqId, settings.Current, repositoryUrl);
        var html = await renderer.RenderHtmlAsync(planned.Notification, links);
        return new EmailMessage(planned.Recipient.Email ?? "", planned.Notification.RecipientUserName, planned.Notification.Subject,
            html, NotificationText.Plain(planned.Notification, links), planned.Notification.ReqId, planned.Notification.Kind);
    }

    /// <summary>Sends each email; when the real channel fails the email is parked in the outbox so nothing is lost.</summary>
    public async Task<IReadOnlyList<EmailOutcome>> SendAsync(IEnumerable<PlannedEmail> items, string mode, string? repositoryUrl, CancellationToken token = default)
    {
        var sender = SenderFor(mode);
        var outcomes = new List<EmailOutcome>();
        foreach (var item in items)
        {
            if (!item.CanSend) { outcomes.Add(new(item, SendResult.Fail("Skipped", item.Recipient.SkipReason ?? "No address."))); continue; }
            try
            {
                var message = await BuildAsync(item, repositoryUrl);
                var result = await sender.SendAsync(message, token);
                if (!result.Sent && sender != outbox)
                {
                    var parked = await outbox.SendAsync(message, token);
                    result = result with { Error = result.Error + (parked.Sent ? " The email was saved to the outbox instead." : "") };
                }
                outcomes.Add(new(item, result));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A sender must report its own failures; an exception that escapes is classified, and the raw message is not shown
                // (it could echo a recipient address). Nothing is retried here.
                outcomes.Add(new(item, sender == outbox || sender is not IOutlookMailSender
                    ? SendResult.Fail(sender.Channel, ex.Message)
                    : OutlookClassifier.ToResult(sender.Channel, ex)));
            }
        }
        return outcomes;
    }
}
