using Microsoft.Data.SqlClient;

namespace Workbench;

/// <summary>
/// Opens SQL connections. Production servers are opened exactly as before (no retries). A LocalDB server, when a
/// <see cref="LocalDbResolver"/> is set, is connected through its current named pipe and re-resolved on transient failures,
/// because the pipe changes after every idle shutdown or restart. Callers keep checking the LOGICAL server name
/// (for example in IsSandbox); the pipe is only ever placed on the connection string.
/// </summary>
public static class SqlConnector
{
    /// <summary>Set once by Desktop or DevHost at startup. Null keeps the plain (localdb)\name behavior.</summary>
    public static LocalDbResolver? LocalDb { get; set; }

    public static Task<SqlConnection> OpenAsync(SqlConnectionStringBuilder builder, string logicalServer,
        CancellationToken token, RetryPolicy? policy = null) =>
        OpenAsync(builder, logicalServer, token, policy, LocalDb, null, null, null);

    internal static async Task<SqlConnection> OpenAsync(SqlConnectionStringBuilder builder, string logicalServer,
        CancellationToken token, RetryPolicy? policy, LocalDbResolver? resolver,
        Func<SqlConnection, CancellationToken, Task>? open, Func<TimeSpan, CancellationToken, Task>? delay,
        Func<Exception, bool>? isTransient = null)
    {
        open ??= (c, t) => c.OpenAsync(t);
        if (!LocalDbResolver.IsLocalDb(logicalServer, out var instance) || resolver is null)
        {
            var plain = new SqlConnection(builder.ConnectionString);
            try { await open(plain, token); return plain; }
            catch { await plain.DisposeAsync(); throw; }
        }
        policy ??= new RetryPolicy();
        delay ??= (s, t) => Task.Delay(s, t);
        isTransient ??= IsTransientException;
        int max = Math.Max(1, policy.MaxAttempts);
        for (int attempt = 1; ; attempt++)
        {
            var status = await resolver.ResolveAsync(instance, token);
            if (status.State != LocalDbState.Running || status.Pipe is null) throw new LocalDbUnavailableException(status);
            var b = new SqlConnectionStringBuilder(builder.ConnectionString) { DataSource = status.Pipe };
            var connection = new SqlConnection(b.ConnectionString);
            try { await open(connection, token); return connection; }
            catch (Exception ex) when (attempt < max && !token.IsCancellationRequested && isTransient(ex))
            {
                await connection.DisposeAsync();
                await delay(policy.DelayFor(attempt), token);
            }
            catch { await connection.DisposeAsync(); throw; }
        }
    }

    internal static bool IsTransientException(Exception ex) =>
        ex is SqlException sql && IsTransient(sql.Number, sql.Message, sql.Errors.Cast<SqlError>().Select(e => e.Number));

    /// <summary>Connection-level failures that a fresh pipe or a short wait can cure. Login and permission failures are never retried.</summary>
    internal static bool IsTransient(int number, string? message, IEnumerable<int>? allNumbers = null)
    {
        var all = allNumbers?.ToArray() ?? [];
        if (number == 18456 || all.Contains(18456) || number is 229 or 262 or 297 or 300) return false;
        if (number is -2 or -1 or 2 or 53 or 233 or 10054 or 10060 or 10061 or 64 or 121 or 26 or 40) return true;
        if (number < 0 && number != -3) return true;
        if (number == 4060 || all.Contains(4060))
        {
            return all.Contains(922) || all.Contains(4063)
                || (message?.Contains("recover", StringComparison.OrdinalIgnoreCase) ?? false)
                || (message?.Contains("starting up", StringComparison.OrdinalIgnoreCase) ?? false);
        }
        return false;
    }
}
