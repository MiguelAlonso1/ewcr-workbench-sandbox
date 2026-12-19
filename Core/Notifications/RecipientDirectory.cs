using System.Net.Mail;
using System.Text.Json;

namespace Workbench;

public record Recipient(string UserName, string? Email, string? SkipReason)
{
    public bool CanSend => Email is not null;
}

public interface IRecipientDirectory
{
    Recipient Resolve(string userName);
}

/// <summary>Resolves usrName to usrEMail from the loaded ACRS tblUsers rows.</summary>
public sealed class AcrsRecipientDirectory : IRecipientDirectory
{
    private readonly ILookup<string, JsonElement> users;

    public AcrsRecipientDirectory(Requests data) : this(data.AcrsRows("tblUsers")) { }

    public AcrsRecipientDirectory(IEnumerable<JsonElement> rows) =>
        users = rows.ToLookup(row => Text(row, "usrName").Trim(), StringComparer.OrdinalIgnoreCase);

    public Recipient Resolve(string userName)
    {
        var matches = users[userName.Trim()].ToArray();
        if (matches.Length == 0) return new(userName, null, $"{userName} is not in ACRS tblUsers.");
        var emails = matches.Select(m => Text(m, "usrEMail").Trim()).Where(e => e != "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (emails.Length == 0) return new(userName, null, $"{userName} has no email address in ACRS.");
        if (matches.Length > 1)
        {
            var active = matches.Where(m => !m.TryGetProperty("active", out var a) || a.ValueKind != JsonValueKind.False).ToArray();
            if (active.Length != 1) return new(userName, null, $"{userName} matches {matches.Length} ACRS users; cannot tell which one to email.");
            matches = active;
            emails = [Text(matches[0], "usrEMail").Trim()];
            if (emails[0] == "") return new(userName, null, $"{userName} has no email address in ACRS.");
        }
        var user = matches[0];
        if (user.TryGetProperty("active", out var isActive) && isActive.ValueKind == JsonValueKind.False)
            return new(userName, null, $"{userName} is inactive in ACRS.");
        if (user.TryGetProperty("eMailAssigned", out var wants) && wants.ValueKind == JsonValueKind.False)
            return new(userName, null, $"{userName} turned off assignment emails in ACRS.");
        return MailAddress.TryCreate(emails[0], out var address) && address.Address == emails[0]
            ? new(userName, emails[0], null)
            : new(userName, null, $"{userName} has an invalid email address in ACRS.");
    }

    private static string Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
