using System.Text;
using System.Text.Json;
using Xunit;

namespace Workbench.Checks;

public sealed class NotificationMailTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ewcr-mail-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    private static Notification Sample() => NotificationPlanner.Plan(new RequestChange(null,
        new RequestSnapshot(90001, "Fix “export” – naïve", "ERNIE Web", "Pending Programming", "Dev", null,
            [new AssignmentSnapshot("José Muñoz", "Programmer", new DateTime(2026, 12, 20), true)]),
        "x", "Actor", new DateTime(2026, 12, 18, 13, 0, 0, DateTimeKind.Utc))).Single();

    [Fact]
    public void DirectoryResolvesKnownUsersAndExplainsSkips()
    {
        var directory = new AcrsRecipientDirectory(new Requests(Fixtures.Root));
        Assert.Equal("jose.munoz@example.test", directory.Resolve("José Muñoz").Email);
        Assert.Equal("jose.munoz@example.test", directory.Resolve("JOSÉ MUÑOZ").Email);
        Assert.Contains("not in ACRS", directory.Resolve("Nobody Atall").SkipReason);
        Assert.Contains("matches 2", directory.Resolve("Chris Lee").SkipReason);
    }

    [Theory]
    [InlineData("""[{"usrName":"A","usrEMail":""}]""", "no email")]
    [InlineData("""[{"usrName":"A","usrEMail":"not-an-address"}]""", "invalid")]
    [InlineData("""[{"usrName":"A","usrEMail":"a@x.test","active":false}]""", "inactive")]
    [InlineData("""[{"usrName":"A","usrEMail":"a@x.test","eMailAssigned":false}]""", "turned off")]
    public void DirectorySkipsUnusableRows(string json, string reason)
    {
        var rows = JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.Clone());
        var result = new AcrsRecipientDirectory(rows).Resolve("A");
        Assert.False(result.CanSend);
        Assert.Contains(reason, result.SkipReason);
    }

    [Fact]
    public async Task OutboxWritesAnEmlThatParsesBack()
    {
        var notification = Sample();
        var links = EmailLinks.For(90001, new NotificationOptions(), "https://github.com/example/repo");
        var html = "<html><body><p>Héllo “quoted” ✅ " + new string('x', 400) + "</p></body></html>";
        var message = new EmailMessage("jose.munoz@example.test", notification.RecipientUserName, notification.Subject, html,
            NotificationText.Plain(notification, links), 90001, notification.Kind);
        var result = await new OutboxMailSender(folder).SendAsync(message);
        Assert.True(result.Sent);
        var eml = File.ReadAllText(result.Location!);
        Assert.True(File.Exists(Path.ChangeExtension(result.Location!, ".html")));
        Assert.All(eml.Split("\r\n"), line => Assert.True(line.Length <= 998));

        var (headers, parts) = Parse(eml);
        Assert.Equal("jose.munoz@example.test", System.Net.Mail.MailAddress.TryCreate(headers["To"].Split('<', '>')[1], out var a) ? a.Address : null);
        Assert.Equal(notification.Subject, DecodeWords(headers["Subject"]));
        Assert.Equal("José Muñoz", DecodeWords(headers["To"].Split('<')[0].Trim().Trim('"')));
        Assert.Equal(2, parts.Count);
        Assert.Equal("text/plain", parts[0].Type);
        Assert.Equal("text/html", parts[1].Type);
        Assert.Equal(html, parts[1].Body);
        Assert.Contains("Commits and pull requests: https://github.com/example/repo", parts[0].Body);
        Assert.DoesNotContain("Open in Workbench", parts[0].Body);
    }

    [Fact]
    public void HeaderIsEncodedAndCannotInjectLines()
    {
        var header = Mime.Header("Subject\r\nBcc: evil@x.test ✅");
        Assert.DoesNotContain("Bcc: evil", header.Replace("\r\n ", ""));
        Assert.All(header.Split("\r\n"), line => Assert.True(line.Length <= 76));
    }

    [Theory]
    [InlineData("Live", true, true, "Outlook")]
    [InlineData("Live", false, true, "Outbox")]
    [InlineData("Live", true, false, "Outbox")]
    [InlineData("Sample", true, true, "Outbox")]
    [InlineData("Sandbox", true, true, "Outbox")]
    public void SelectionRule(string mode, bool enabled, bool outlook, string expected)
    {
        var outbox = new OutboxMailSender(folder);
        var chosen = MailSenderSelector.Choose(mode, enabled, outbox, outlook ? new FakeOutlook() : null);
        Assert.Equal(expected, chosen.Channel);
    }

    [Fact]
    public void SqlModesResolveMaskedAddressesFromTheSendTimeLookup()
    {
        var store = new NotificationSettingsStore(Path.Combine(folder, "m.json"));
        var service = new NotificationService(store, new StubRenderer(), new OutboxMailSender(folder), new FakeOutlook());
        var change = new RequestChange(null, new RequestSnapshot(1, "T", "ERNIE Web", "Pending Programming", "", null,
            [new AssignmentSnapshot("José Muñoz", "Programmer", null, true)]), "x", "Actor", DateTime.UtcNow);
        // The bulk SQL load masks other users' usrEMail (NULL), as SqlSources does.
        var masked = JsonDocument.Parse("""[{"usrName":"José Muñoz","usrEMail":null,"active":true,"eMailAssigned":true}]""").RootElement.EnumerateArray().ToArray();
        Assert.False(Assert.Single(service.Prepare(change, new AcrsRecipientDirectory(masked))).CanSend);

        var names = new CollectingDirectory();
        service.Prepare(change, names);
        Assert.Equal(["José Muñoz"], names.Names);
        var looked = JsonDocument.Parse("""[{"usrName":"José Muñoz","usrEMail":"jose.munoz@example.test","active":true,"eMailAssigned":true}]""").RootElement.EnumerateArray().ToArray();
        var planned = Assert.Single(service.Prepare(change, new AcrsRecipientDirectory(looked)));
        Assert.Equal("jose.munoz@example.test", planned.Recipient.Email);
    }

    [Fact]
    public async Task FailedRealSendIsParkedInTheOutbox()
    {
        var store = new NotificationSettingsStore(Path.Combine(folder, "n.json"));
        var service = new NotificationService(store, new StubRenderer(), new OutboxMailSender(folder), new FakeOutlook(fail: true));
        var directory = new AcrsRecipientDirectory(new Requests(Fixtures.Root));
        var change = new RequestChange(null, new RequestSnapshot(1, "T", "ERNIE Web", "Pending Programming", "", null,
            [new AssignmentSnapshot("José Muñoz", "Programmer", null, true), new AssignmentSnapshot("Nobody Atall", "Tester", null, true)]),
            "x", "Actor", DateTime.UtcNow);
        var planned = service.Prepare(change, directory);
        Assert.Equal(2, planned.Count);
        var outcomes = await service.SendAsync(planned, "Live", null);
        Assert.Contains(outcomes, o => !o.Result.Sent && o.Result.Error!.Contains("saved to the outbox"));
        Assert.Contains(outcomes, o => o.Result.Channel == "Skipped");
        Assert.Single(Directory.GetFiles(folder, "*.eml"));
    }

    [Fact]
    public void SettingsPersistAndSurviveCorruptFiles()
    {
        var path = Path.Combine(folder, "notifications.json");
        var store = new NotificationSettingsStore(path);
        Assert.True(store.Current.Enabled && store.Current.PreviewBeforeSending);
        store.Update(s => s.PreviewBeforeSending = false);
        Assert.False(new NotificationSettingsStore(path).Current.PreviewBeforeSending);
        File.WriteAllText(path, "{ not json");
        Assert.True(NotificationOptions.Load(path).Enabled);
    }

    [Fact]
    public void PlainTextBodyHasFactsAndLinks()
    {
        var configured = new NotificationOptions { AcrsUrlTemplate = "https://acrs.test/ewcr/{id}" };
        var text = NotificationText.Plain(Sample(), EmailLinks.For(90001, configured, null));
        Assert.Contains("EWCR 90001", text);
        Assert.Contains("Open in ACRS: https://acrs.test/ewcr/90001", text);
        Assert.DoesNotContain("Open in Workbench", text);
        Assert.Contains("You receive this because you are Programmer on EWCR 90001.", text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://insecure.test/{id}")]
    public void UnsetOrUnsafeLinkTemplatesAreHidden(string template)
    {
        var links = EmailLinks.For(90001, new NotificationOptions { AcrsUrlTemplate = template, WorkbenchUrlTemplate = template }, null);
        Assert.Null(links.AcrsUrl);
        Assert.Null(links.WorkbenchUrl);
    }

    private sealed class FakeOutlook(bool fail = false) : IOutlookMailSender
    {
        public string Channel => "Outlook";
        public Task<SendResult> SendAsync(EmailMessage message, CancellationToken token = default) =>
            Task.FromResult(fail ? SendResult.Fail(Channel, "Outlook is not installed.") : SendResult.Ok(Channel));
    }

    private sealed class StubRenderer : IEmailRenderer
    {
        public Task<string> RenderHtmlAsync(Notification notification, EmailLinks links) => Task.FromResult("<p>" + notification.Subject + "</p>");
    }

    private record Part(string Type, string Body);

    private static (Dictionary<string, string> Headers, List<Part> Parts) Parse(string eml)
    {
        var split = eml.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var headers = new Dictionary<string, string>();
        string? last = null;
        foreach (var line in eml[..split].Split("\r\n"))
        {
            if (line.StartsWith(' ') && last is not null) headers[last] += "\r\n" + line;
            else { var i = line.IndexOf(':'); last = line[..i]; headers[last] = line[(i + 1)..].Trim(); }
        }
        var boundary = headers["Content-Type"].Split("boundary=\"")[1].TrimEnd('"');
        var parts = new List<Part>();
        foreach (var chunk in eml[(split + 4)..].Split("--" + boundary).Skip(1).Where(c => !c.StartsWith("--")))
        {
            var cut = chunk.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            var head = chunk[..cut]; var body = chunk[(cut + 4)..].Trim();
            Assert.Contains("Content-Transfer-Encoding: base64", head);
            parts.Add(new(head.Split("Content-Type: ")[1].Split(';')[0], Encoding.UTF8.GetString(Convert.FromBase64String(body.Replace("\r\n", "")))));
        }
        return (headers, parts);
    }

    private static string DecodeWords(string value) =>
        string.Concat(value.Split(["\r\n "], StringSplitOptions.None).Select(word =>
            word.StartsWith("=?utf-8?B?") ? Encoding.UTF8.GetString(Convert.FromBase64String(word[10..^2])) : word));
}
