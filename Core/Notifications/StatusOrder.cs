using System.Text.Json;

namespace Workbench;

/// <summary>Ordering of statuses per system, taken from tblStatus.orderBy.</summary>
public sealed class StatusOrder
{
    private readonly Dictionary<(string System, string Status), int> order = new();
    private readonly Dictionary<string, int> byStatus = new(StringComparer.OrdinalIgnoreCase);

    public StatusOrder(IEnumerable<(string System, string Status, int Order)> rows)
    {
        foreach (var (system, status, value) in rows)
        {
            order[(system.ToLowerInvariant(), status.ToLowerInvariant())] = value;
            byStatus.TryAdd(status, value);
        }
    }

    public static StatusOrder FromAcrs(Requests data) => new(data.AcrsRows("tblStatus").Select(row =>
        (row.TryGetProperty("system", out var s) ? s.GetString() ?? "" : "",
         row.TryGetProperty("status", out var t) ? t.GetString() ?? "" : "",
         row.TryGetProperty("orderBy", out var o) && o.ValueKind == JsonValueKind.Number ? o.GetInt32() : 0)));

    /// <summary>Used when no tblStatus is available; mirrors the ERNIE workflow.</summary>
    public static StatusOrder Default { get; } = new(new[]
    {
        "Pending Coding Estimate", "Pending Programming", "Programming In Progress", "Pending Programming Peer Review",
        "Programming Complete, Ready To Deploy", "Pending Test", "In UAT", "Implemented"
    }.Select((status, index) => ("", status, (index + 1) * 10)));

    public int? Of(string system, string status)
    {
        if (order.TryGetValue((system.ToLowerInvariant(), status.ToLowerInvariant()), out var value)) return value;
        return byStatus.TryGetValue(status, out value) ? value : null;
    }
}
