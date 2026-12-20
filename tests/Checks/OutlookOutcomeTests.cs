using System.Runtime.InteropServices;
using Xunit;

namespace Workbench.Checks;

public sealed class OutlookOutcomeTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ewcr-outlook-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    [Theory]
    [InlineData(0x80040154u, OutlookOutcome.OutlookNotInstalled)]
    [InlineData(0x80004004u, OutlookOutcome.BlockedByPolicy)]
    [InlineData(0x80070005u, OutlookOutcome.BlockedByPolicy)]
    [InlineData(0x80080005u, OutlookOutcome.OutlookNotRunningOrProfileMissing)]
    [InlineData(0x800706BAu, OutlookOutcome.OutlookNotRunningOrProfileMissing)]
    [InlineData(0x800706BEu, OutlookOutcome.OutlookNotRunningOrProfileMissing)]
    [InlineData(0x80010108u, OutlookOutcome.OutlookNotRunningOrProfileMissing)]
    [InlineData(0x80040111u, OutlookOutcome.OutlookNotRunningOrProfileMissing)]
    [InlineData(0x8004011Du, OutlookOutcome.OutlookNotRunningOrProfileMissing)]
    [InlineData(0x80040605u, OutlookOutcome.OutlookNotRunningOrProfileMissing)]
    [InlineData(0x80020009u, OutlookOutcome.Unknown)]
    [InlineData(0x80004005u, OutlookOutcome.Unknown)]
    [InlineData(0x12345678u, OutlookOutcome.Unknown)]
    public void HResultsMapToOutcomes(uint hresult, OutlookOutcome expected)
    {
        Assert.Equal(expected, OutlookClassifier.FromHResult(unchecked((int)hresult)));
        Assert.Equal(expected, OutlookClassifier.Classify(new COMException("x", unchecked((int)hresult))));
    }

    [Fact]
    public void ExceptionTypesMapToOutcomes()
    {
        Assert.Equal(OutlookOutcome.Timeout, OutlookClassifier.Classify(new TimeoutException()));
        Assert.Equal(OutlookOutcome.BlockedByPolicy, OutlookClassifier.Classify(new UnauthorizedAccessException()));
        Assert.Equal(OutlookOutcome.Unknown, OutlookClassifier.Classify(new InvalidCastException()));
        Assert.Equal(OutlookOutcome.Unknown, OutlookClassifier.Classify(new InvalidOperationException("boom")));
    }

    [Theory]
    [InlineData(false, OutlookOutcome.OutlookNotInstalled)]
    [InlineData(true, OutlookOutcome.NewOutlookOnly)]
    public void MissingProgIdSeparatesNoOutlookFromNewOutlook(bool newOutlookRunning, OutlookOutcome expected) =>
        Assert.Equal(expected, OutlookClassifier.ForMissingProgId(newOutlookRunning));

    [Fact]
    public void EveryFailureSaysTheEmailWasNotSentOrMayNotHaveBeen()
    {
        foreach (var outcome in Enum.GetValues<OutlookOutcome>().Where(o => o != OutlookOutcome.Sent))
        {
            var result = OutlookClassifier.ToResult("Outlook", outcome, "X 0x1");
            Assert.False(result.Sent);
            Assert.Equal(outcome, result.Outcome);
            var text = result.Error!;
            Assert.True(text.Contains("not sent", StringComparison.OrdinalIgnoreCase) || text.Contains("may or may not", StringComparison.OrdinalIgnoreCase) || text.Contains("could not send", StringComparison.OrdinalIgnoreCase), text);
            Assert.DoesNotContain("sent to", text, StringComparison.OrdinalIgnoreCase);
        }
        var ok = OutlookClassifier.ToResult("Outlook", OutlookOutcome.Sent);
        Assert.True(ok.Sent);
        Assert.Null(ok.Error);
    }

    [Fact]
    public void TimeoutIsBoundedAndWarnsAboutPossibleDuplicates()
    {
        Assert.InRange(OutlookClassifier.Timeout, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(2));
        Assert.Contains("Sent Items", OutlookClassifier.Message(OutlookOutcome.Timeout));
    }

    [Fact]
    public void UserTextNeverEchoesTheRawExceptionMessageOrAnAddress()
    {
        var ex = new COMException("Cannot deliver to jose.munoz@example.test", unchecked((int)0x80020009));
        var result = OutlookClassifier.ToResult("Outlook", ex);
        Assert.DoesNotContain("jose.munoz", result.Error);
        Assert.DoesNotContain("@", result.Error);
        Assert.Contains("0x80020009", result.Error);
        foreach (var outcome in Enum.GetValues<OutlookOutcome>())
            Assert.DoesNotContain("@", OutlookClassifier.Message(outcome, OutlookClassifier.Detail(ex)));
    }

    private static PlannedEmail Planned(string user, string email = "jose.munoz@example.test") =>
        new(new Notification(NotificationKind.NewlyAssigned, user, 90001, "Subject", [], [], "T", "ERNIE Web", "Programmer", "Actor", DateTime.UtcNow, null, null, ""), new Recipient(user, email, null));

    [Fact]
    public void ReportLinesNameTheExactOutcomeAndNeverClaimSentForAFailure()
    {
        var ok = OutcomeMessage.For(new(Planned("A"), OutlookClassifier.ToResult("Outlook", OutlookOutcome.Sent)));
        Assert.Equal(MessageLevel.Success, ok.Level);
        Assert.Contains("accepted", ok.Text);

        foreach (var outcome in Enum.GetValues<OutlookOutcome>().Where(o => o != OutlookOutcome.Sent))
        {
            var line = OutcomeMessage.For(new(Planned("A"), OutlookClassifier.ToResult("Outlook", outcome)));
            Assert.Equal(MessageLevel.Error, line.Level);
            Assert.Contains("NOT sent", line.Text);
            Assert.DoesNotContain("@", line.Text);
        }

        Assert.Equal(MessageLevel.Warning, OutcomeMessage.For(new(Planned("A"), SendResult.Fail("Skipped", "no address"))).Level);
        Assert.Contains("outbox", OutcomeMessage.For(new(Planned("A"), SendResult.Ok("Outbox", "x.eml"))).Text);
    }

    private sealed class CountingOutlook(Func<EmailMessage, SendResult>? result = null, Exception? throws = null) : IOutlookMailSender
    {
        public int Calls;
        public string Channel => "Outlook";
        public Task<SendResult> SendAsync(EmailMessage message, CancellationToken token = default)
        {
            Calls++;
            if (throws is not null) throw throws;
            return Task.FromResult(result!(message));
        }
    }

    private sealed class StubRenderer : IEmailRenderer
    {
        public Task<string> RenderHtmlAsync(Notification notification, EmailLinks links) => Task.FromResult("<p>x</p>");
    }

    private (NotificationService Service, IReadOnlyList<PlannedEmail> Planned) Setup(IOutlookMailSender outlook)
    {
        var store = new NotificationSettingsStore(Path.Combine(folder, "n.json"));
        store.Update(o => o.Enabled = true);
        var service = new NotificationService(store, new StubRenderer(), new OutboxMailSender(folder), outlook);
        var change = new RequestChange(null, new RequestSnapshot(1, "T", "ERNIE Web", "Pending Programming", "", null,
            [new AssignmentSnapshot("José Muñoz", "Programmer", null, true)]), "x", "Actor", DateTime.UtcNow);
        return (service, service.Prepare(change, new AcrsRecipientDirectory(new Requests(Fixtures.Root))));
    }

    [Fact]
    public async Task AFailedSendIsTriedOnceAndParkedNeverRetried()
    {
        var outlook = new CountingOutlook(_ => OutlookClassifier.ToResult("Outlook", OutlookOutcome.Timeout));
        var (service, planned) = Setup(outlook);
        var outcomes = await service.SendAsync(planned, "Live", null);
        var outcome = Assert.Single(outcomes);
        Assert.Equal(1, outlook.Calls);
        Assert.False(outcome.Result.Sent);
        Assert.Equal(OutlookOutcome.Timeout, outcome.Result.Outcome);
        Assert.Contains("saved to the outbox", outcome.Result.Error);
        Assert.Single(Directory.GetFiles(folder, "*.eml"));
    }

    [Fact]
    public async Task AnExceptionEscapingTheSenderIsClassifiedWithoutLeakingItsMessage()
    {
        var outlook = new CountingOutlook(throws: new COMException("recipient jose.munoz@example.test rejected", unchecked((int)0x80004004)));
        var (service, planned) = Setup(outlook);
        var outcome = Assert.Single(await service.SendAsync(planned, "Live", null));
        Assert.Equal(1, outlook.Calls);
        Assert.Equal(OutlookOutcome.BlockedByPolicy, outcome.Result.Outcome);
        Assert.DoesNotContain("jose.munoz", outcome.Result.Error);
    }

    [Fact]
    public async Task OnlyARealSuccessIsReportedAsSent()
    {
        var outlook = new CountingOutlook(_ => OutlookClassifier.ToResult("Outlook", OutlookOutcome.Sent));
        var (service, planned) = Setup(outlook);
        var outcome = Assert.Single(await service.SendAsync(planned, "Live", null));
        Assert.True(outcome.Result.Sent);
        Assert.Empty(Directory.Exists(folder) ? Directory.GetFiles(folder, "*.eml") : []);
    }
}
