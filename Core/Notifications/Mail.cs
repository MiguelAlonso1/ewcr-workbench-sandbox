using System.Net.Mail;
using System.Text;

namespace Workbench;

public record EmailMessage(string To, string ToName, string Subject, string Html, string Text, int ReqId, NotificationKind Kind);

public record SendResult(bool Sent, string Channel, string? Location, string? Error, OutlookOutcome? Outcome = null)
{
    public static SendResult Ok(string channel, string? location = null) => new(true, channel, location, null);
    public static SendResult Fail(string channel, string error) => new(false, channel, null, error);
}

public interface IMailSender
{
    string Channel { get; }
    Task<SendResult> SendAsync(EmailMessage message, CancellationToken token = default);
}

/// <summary>Marker for the sender that really delivers through the signed-in user's Outlook (Desktop only).</summary>
public interface IOutlookMailSender : IMailSender { }

public static class MailSenderSelector
{
    /// <summary>Live mode + Outlook available + notifications enabled sends through Outlook; everything else goes to the outbox.</summary>
    public static IMailSender Choose(string mode, bool enabled, IMailSender outbox, IMailSender? outlook) =>
        mode == "Live" && enabled && outlook is not null ? outlook : outbox;
}

public static class Mime
{
    public static string Build(EmailMessage message, string fromAddress = "workbench@localhost", string fromName = "EWCR Developer Workbench", DateTimeOffset? date = null)
    {
        var boundary = "=_ewcr_" + Guid.NewGuid().ToString("N");
        var text = new StringBuilder();
        text.Append("From: ").Append(Address(fromName, fromAddress)).Append("\r\n");
        text.Append("To: ").Append(Address(message.ToName, message.To)).Append("\r\n");
        text.Append("Subject: ").Append(Header(message.Subject)).Append("\r\n");
        text.Append("Date: ").Append((date ?? DateTimeOffset.UtcNow).ToString("r", System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
        text.Append("Message-ID: <").Append(Guid.NewGuid().ToString("N")).Append("@ewcr.workbench>\r\n");
        text.Append("X-EWCR-Request: ").Append(message.ReqId).Append("\r\n");
        text.Append("X-EWCR-Kind: ").Append(message.Kind).Append("\r\n");
        text.Append("MIME-Version: 1.0\r\n");
        text.Append("Content-Type: multipart/alternative; boundary=\"").Append(boundary).Append("\"\r\n\r\n");
        Part(text, boundary, "text/plain", message.Text);
        Part(text, boundary, "text/html", message.Html);
        text.Append("--").Append(boundary).Append("--\r\n");
        return text.ToString();
    }

    private static void Part(StringBuilder sb, string boundary, string type, string body)
    {
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Type: ").Append(type).Append("; charset=utf-8\r\n");
        sb.Append("Content-Transfer-Encoding: base64\r\n\r\n");
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(body));
        for (var i = 0; i < encoded.Length; i += 76) sb.Append(encoded, i, Math.Min(76, encoded.Length - i)).Append("\r\n");
        sb.Append("\r\n");
    }

    private static string Address(string name, string address) =>
        string.IsNullOrWhiteSpace(name) ? address : $"{Header(name, quoteIfAscii: true)} <{address}>";

    /// <summary>RFC 2047 encoded-word when the value is not plain ASCII; also strips line breaks (header injection).</summary>
    public static string Header(string value, bool quoteIfAscii = false)
    {
        value = value.Replace("\r", " ").Replace("\n", " ");
        if (value.All(c => c is >= ' ' and < '\u007f'))
            return quoteIfAscii ? "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" : value;
        var bytes = Encoding.UTF8.GetBytes(value);
        var words = new List<string>();
        // keep each encoded word under 75 characters: split on character boundaries, at most 36 bytes per word
        var chunk = new List<byte>();
        foreach (var rune in value.EnumerateRunes())
        {
            var rb = Encoding.UTF8.GetBytes(rune.ToString());
            if (chunk.Count + rb.Length > 36) { words.Add(Word(chunk)); chunk.Clear(); }
            chunk.AddRange(rb);
        }
        if (chunk.Count > 0) words.Add(Word(chunk));
        return string.Join("\r\n ", words);
        static string Word(List<byte> b) => "=?utf-8?B?" + Convert.ToBase64String(b.ToArray()) + "?=";
    }
}

/// <summary>Writes .eml files (and an .html sidecar for quick preview) instead of sending anything.</summary>
public sealed class OutboxMailSender(string? folder = null) : IMailSender
{
    public string Channel => "Outbox";
    public string Folder { get; } = folder ?? DefaultFolder;
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EWCR", "outbox");

    public Task<SendResult> SendAsync(EmailMessage message, CancellationToken token = default)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var slug = new string(message.To.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
            var name = $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-EWCR{message.ReqId}-{message.Kind}-{slug}";
            var path = Path.Combine(Folder, name + ".eml");
            File.WriteAllText(path, Mime.Build(message), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(Folder, name + ".html"), message.Html, new UTF8Encoding(false));
            return Task.FromResult(SendResult.Ok(Channel, path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(SendResult.Fail(Channel, "Could not write to the outbox: " + ex.Message));
        }
    }
}
