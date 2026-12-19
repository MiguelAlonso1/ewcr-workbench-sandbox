using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Workbench;

/// <summary>Append-only local record of every write: who, where, what operation, which field NAMES (never values).</summary>
public static class WriteAudit
{
    private static readonly object Gate = new();

    public static string TargetHash(string server, string database) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{server.ToLowerInvariant()}|{database.ToLowerInvariant()}")))[..12].ToLowerInvariant();

    /// <summary>Returns null on success, or a warning text when the audit line could not be written.</summary>
    public static string? Append(WriteContext context, string operation, int reqId, IEnumerable<string> fields, string outcome = "ok")
    {
        var line = JsonSerializer.Serialize(new
        {
            utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss'Z'"),
            mode = context.Mode,
            target = TargetHash(context.Server, context.Database),
            login = context.Login,
            op = operation,
            reqId,
            fields = fields.ToArray(),
            outcome
        });
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(context.AuditPath)!);
                File.AppendAllText(context.AuditPath, line + Environment.NewLine);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "The change was saved but the local audit log could not be written.";
        }
    }
}
