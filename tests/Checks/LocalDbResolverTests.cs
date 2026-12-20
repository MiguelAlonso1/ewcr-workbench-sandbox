using Microsoft.Data.SqlClient;
using Workbench;
using Xunit;

namespace Checks;

public sealed class LocalDbResolverTests
{
    private const string Pipe = @"np:\\.\pipe\LOCALDB#A1B2C3D4\tsql\query";

    private sealed class FakeTool(Func<IReadOnlyList<string>, int, LocalDbToolResult> script, bool available = true) : ILocalDbTool
    {
        public List<string[]> Calls { get; } = [];
        public bool Available => available;
        public Task<LocalDbToolResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (Calls) { Calls.Add([.. arguments]); return Task.FromResult(script(arguments, Calls.Count(c => c[0] == arguments[0]))); }
        }
        public int Count(string verb) { lock (Calls) return Calls.Count(c => c[0] == verb); }
    }

    private static LocalDbToolResult Running(string pipe = Pipe) => new(0, $"Name: MSSQLLocalDB\nVersion: 17.0.1000.7\nState: Running\nInstance pipe name: {pipe}\n", "");
    private static LocalDbToolResult Stopped() => new(0, "Name: MSSQLLocalDB\nVersion: 17.0.1000.7\nState: Stopped\nInstance pipe name:\n", "");

    private static (LocalDbResolver Resolver, List<TimeSpan> Delays) Make(FakeTool tool, int attempts = 4)
    {
        var delays = new List<TimeSpan>();
        var resolver = new LocalDbResolver(tool, new LocalDbResolverOptions
        {
            Retry = new RetryPolicy(attempts),
            Delay = (span, _) => { lock (delays) delays.Add(span); return Task.CompletedTask; },
            UseCrossProcessMutex = false
        });
        return (resolver, delays);
    }

    /// <summary>A tool whose instance is stopped until "start" has succeeded <c>failuresBeforeStart</c> times.</summary>
    private static FakeTool Stateful(int startFailures, string pipe = Pipe)
    {
        bool running = false;
        int failed = 0;
        return new FakeTool((args, _) =>
        {
            if (args[0] == "info") return running ? Running(pipe) : Stopped();
            if (failed < startFailures) { failed++; return new(1, "", "start failed (575)"); }
            running = true;
            return new(0, "started", "");
        });
    }

    [Fact]
    public async Task RunningInstanceIsNotStarted()
    {
        var tool = new FakeTool((_, _) => Running());
        var (resolver, _) = Make(tool);
        var status = await resolver.ResolveAsync("MSSQLLocalDB");
        Assert.Equal(LocalDbState.Running, status.State);
        Assert.Equal(Pipe, status.Pipe);
        Assert.Equal("17.0.1000.7", status.Version);
        Assert.Equal(0, tool.Count("start"));
        Assert.Same(status, resolver.Last);
    }

    [Fact]
    public async Task StoppedInstanceIsStartedThenRead()
    {
        var tool = Stateful(0);
        var (resolver, delays) = Make(tool);
        var status = await resolver.ResolveAsync("MSSQLLocalDB");
        Assert.Equal(LocalDbState.Running, status.State);
        Assert.Equal(1, tool.Count("start"));
        Assert.Empty(delays);
    }

    [Fact]
    public async Task StartFailingTwiceThenSucceedingBacksOffWithinBounds()
    {
        var tool = Stateful(2);
        var (resolver, delays) = Make(tool);
        var status = await resolver.ResolveAsync("MSSQLLocalDB");
        Assert.Equal(LocalDbState.Running, status.State);
        Assert.Equal(3, tool.Count("start"));
        Assert.Equal(2, delays.Count);
        Assert.InRange(delays[0].TotalMilliseconds, 500, 600);
        Assert.InRange(delays[1].TotalMilliseconds, 1000, 1200);
        Assert.All(delays, d => Assert.True(d <= TimeSpan.FromSeconds(4)));
    }

    [Fact]
    public async Task AlwaysFailingEndsFailedAfterMaxAttemptsWithGuidance()
    {
        var tool = Stateful(int.MaxValue);
        var (resolver, delays) = Make(tool, attempts: 3);
        var status = await resolver.ResolveAsync("MSSQLLocalDB");
        Assert.Equal(LocalDbState.Failed, status.State);
        Assert.Equal(3, status.Attempts);
        Assert.Equal(3, tool.Count("start"));
        Assert.Equal(2, delays.Count);
        Assert.Contains("3 attempt", status.Problem);
        Assert.Contains("code 1", status.Problem);
        Assert.Contains("575", status.Problem);
        Assert.Contains("sqllocaldb start MSSQLLocalDB", status.Guidance);
        Assert.Contains("Retry", status.Guidance);
    }

    [Fact]
    public async Task MissingInstanceIsNeverStartedOrCreated()
    {
        var tool = new FakeTool((_, _) => new(1, "", "The specified LocalDB instance does not exist.\nError 0x89C50107"));
        var (resolver, delays) = Make(tool);
        var status = await resolver.ResolveAsync("Other");
        Assert.Equal(LocalDbState.Missing, status.State);
        Assert.Equal(0, tool.Count("start"));
        Assert.Empty(delays);
        Assert.Contains("Other", status.Problem);
        Assert.Contains("will not create", status.Guidance);
    }

    [Fact]
    public async Task MissingIsRecognisedFromTheErrorCodeAlone()
    {
        var tool = new FakeTool((_, _) => new(1, "", "Fehler -1983577849"));
        var (resolver, _) = Make(tool);
        Assert.Equal(LocalDbState.Missing, (await resolver.ResolveAsync("X")).State);
    }

    [Fact]
    public async Task ToolMissingIsReportedWithoutRunningAnything()
    {
        var tool = new FakeTool((_, _) => Running(), available: false);
        var (resolver, _) = Make(tool);
        var status = await resolver.ResolveAsync("MSSQLLocalDB");
        Assert.Equal(LocalDbState.ToolMissing, status.State);
        Assert.Empty(tool.Calls);
        Assert.Contains("LocalDB", status.Guidance);
    }

    [Fact]
    public async Task CancellationDuringBackoffThrows()
    {
        var tool = Stateful(int.MaxValue);
        using var cts = new CancellationTokenSource();
        var resolver = new LocalDbResolver(tool, new LocalDbResolverOptions
        {
            Delay = async (span, token) => { cts.Cancel(); await Task.Delay(Timeout.Infinite, token); },
            UseCrossProcessMutex = false
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync("MSSQLLocalDB", cts.Token));
    }

    [Fact]
    public async Task AlreadyCancelledTokenThrowsBeforeAnyToolCall()
    {
        var tool = new FakeTool((_, _) => Running());
        var (resolver, _) = Make(tool);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync("MSSQLLocalDB", cts.Token));
        Assert.Empty(tool.Calls);
    }

    [Fact]
    public async Task ConcurrentCallsShareOneStart()
    {
        var gate = new TaskCompletionSource();
        bool running = false;
        var tool = new SlowTool(async args =>
        {
            if (args[0] == "info") return running ? Running() : Stopped();
            await gate.Task;
            running = true;
            return new(0, "", "");
        });
        var (resolver, _) = Make2(tool);
        var calls = Enumerable.Range(0, 8).Select(_ => resolver.ResolveAsync("MSSQLLocalDB")).ToArray();
        await Task.Delay(100);
        gate.SetResult();
        var all = await Task.WhenAll(calls);
        Assert.All(all, s => Assert.Equal(LocalDbState.Running, s.State));
        Assert.Equal(1, tool.Count("start"));
    }

    private sealed class SlowTool(Func<IReadOnlyList<string>, Task<LocalDbToolResult>> run) : ILocalDbTool
    {
        private readonly List<string> verbs = [];
        public bool Available => true;
        public int Count(string verb) { lock (verbs) return verbs.Count(v => v == verb); }
        public Task<LocalDbToolResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            lock (verbs) verbs.Add(arguments[0]);
            return run(arguments);
        }
    }

    private static (LocalDbResolver, List<TimeSpan>) Make2(SlowTool tool)
    {
        var delays = new List<TimeSpan>();
        return (new LocalDbResolver(tool, new LocalDbResolverOptions { Delay = (s, _) => { delays.Add(s); return Task.CompletedTask; }, UseCrossProcessMutex = false }), delays);
    }

    [Fact]
    public async Task LocalizedOutputIsStillParsedByThePipePattern()
    {
        var tool = new FakeTool((_, _) => new(0,
            "Name:                   MSSQLLocalDB\nVersion:                17.0.1000.7\nAutomatisch erstellt:   Ja\nStatus:                 Wird ausgeführt\n" +
            @"Instanzpipename:        np:\\.\pipe\LOCALDB#0f3e9a\tsql\query" + "\n", ""));
        var (resolver, _) = Make(tool);
        var status = await resolver.ResolveAsync("MSSQLLocalDB");
        Assert.Equal(LocalDbState.Running, status.State);
        Assert.Equal(@"np:\\.\pipe\LOCALDB#0f3e9a\tsql\query", status.Pipe);
    }

    [Fact]
    public async Task PipeIsReadFreshOnEveryResolve()
    {
        string pipe = @"np:\\.\pipe\LOCALDB#AAAA\tsql\query";
        var tool = new FakeTool((_, _) => Running(pipe));
        var (resolver, _) = Make(tool);
        Assert.Equal(pipe, (await resolver.ResolveAsync("MSSQLLocalDB")).Pipe);
        pipe = @"np:\\.\pipe\LOCALDB#BBBB\tsql\query";
        Assert.Equal(pipe, (await resolver.ResolveAsync("MSSQLLocalDB")).Pipe);
    }

    [Fact]
    public async Task OnlyInfoAndStartAreEverRun()
    {
        foreach (var tool in new[] { Stateful(0), Stateful(int.MaxValue), new FakeTool((_, _) => new(1, "", "does not exist")) })
        {
            var (resolver, _) = Make(tool, 3);
            await resolver.ResolveAsync("MSSQLLocalDB");
            Assert.All(tool.Calls, c =>
            {
                Assert.Contains(c[0], new[] { "info", "start" });
                Assert.Equal(2, c.Length);
                Assert.Equal("MSSQLLocalDB", c[1]);
            });
        }
    }

    [Theory]
    [InlineData(@"(localdb)\MSSQLLocalDB", true, "MSSQLLocalDB")]
    [InlineData(@"  (LocalDB)\Other  ", true, "Other")]
    [InlineData(@"(localdb)\", false, "")]
    [InlineData(@"(localdb)", false, "")]
    [InlineData(@"SQLPROD01\ACRS", false, "")]
    [InlineData(@"np:\\.\pipe\LOCALDB#A\tsql\query", false, "")]
    [InlineData("", false, "")]
    public void IsLocalDbParsesTheInstance(string server, bool expected, string name)
    {
        Assert.Equal(expected, LocalDbResolver.IsLocalDb(server, out var instance));
        Assert.Equal(name, instance);
    }

    [Fact]
    public void BackoffIsBounded()
    {
        var policy = new RetryPolicy(10);
        for (int a = 1; a <= 10; a++) Assert.True(policy.DelayFor(a) <= TimeSpan.FromSeconds(4));
    }

    // --- SqlConnector -------------------------------------------------------------------------------

    private static SqlConnectionStringBuilder Builder(string server) => new() { DataSource = server, InitialCatalog = "db", IntegratedSecurity = true };

    [Fact]
    public async Task NonLocalDbServerPassesThroughUntouched()
    {
        var tool = new FakeTool((_, _) => Running());
        var (resolver, _) = Make(tool);
        string? seen = null;
        int opens = 0;
        await using var c = await SqlConnector.OpenAsync(Builder("PROD01"), "PROD01", default, null, resolver,
            (conn, _) => { seen = conn.DataSource; opens++; return Task.CompletedTask; }, null);
        Assert.Equal("PROD01", seen);
        Assert.Equal(1, opens);
        Assert.Empty(tool.Calls);
    }

    [Fact]
    public async Task NonLocalDbFailureIsNotRetried()
    {
        int opens = 0;
        await Assert.ThrowsAsync<TimeoutException>(() => SqlConnector.OpenAsync(Builder("PROD01"), "PROD01", default, null, null,
            (_, _) => { opens++; throw new TimeoutException(); }, null, _ => true));
        Assert.Equal(1, opens);
    }

    [Fact]
    public async Task LocalDbWithoutResolverKeepsTheLogicalName()
    {
        string? seen = null;
        await using var c = await SqlConnector.OpenAsync(Builder(@"(localdb)\MSSQLLocalDB"), @"(localdb)\MSSQLLocalDB", default, null, null,
            (conn, _) => { seen = conn.DataSource; return Task.CompletedTask; }, null);
        Assert.Equal(@"(localdb)\MSSQLLocalDB", seen);
    }

    [Fact]
    public async Task LocalDbConnectsThroughThePipeAndReResolvesOnTransientFailure()
    {
        var pipes = new Queue<string>([@"np:\\.\pipe\LOCALDB#1111\tsql\query", @"np:\\.\pipe\LOCALDB#2222\tsql\query"]);
        var tool = new FakeTool((args, _) => args[0] == "info" ? Running(pipes.Count > 1 ? pipes.Dequeue() : pipes.Peek()) : new(0, "", ""));
        var (resolver, _) = Make(tool);
        var seen = new List<string>();
        var delays = new List<TimeSpan>();
        await using var c = await SqlConnector.OpenAsync(Builder(@"(localdb)\MSSQLLocalDB"), @"(localdb)\MSSQLLocalDB", default, null, resolver,
            (conn, _) =>
            {
                seen.Add(conn.DataSource);
                if (seen.Count == 1) throw new TimeoutException();
                return Task.CompletedTask;
            }, (s, _) => { delays.Add(s); return Task.CompletedTask; }, e => e is TimeoutException);
        Assert.Equal(2, seen.Count);
        Assert.NotEqual(seen[0], seen[1]);
        Assert.Contains("1111", seen[0]);
        Assert.Contains("2222", seen[1]);
        Assert.Single(delays);
    }

    [Fact]
    public async Task LocalDbRetriesAreBoundedAndNonTransientErrorsAreNotRetried()
    {
        var tool = new FakeTool((_, _) => Running());
        var (resolver, _) = Make(tool);
        int opens = 0;
        await Assert.ThrowsAsync<TimeoutException>(() => SqlConnector.OpenAsync(Builder(@"(localdb)\X"), @"(localdb)\X", default,
            new RetryPolicy(3), resolver, (_, _) => { opens++; throw new TimeoutException(); }, (_, _) => Task.CompletedTask, _ => true));
        Assert.Equal(3, opens);
        opens = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => SqlConnector.OpenAsync(Builder(@"(localdb)\X"), @"(localdb)\X", default,
            null, resolver, (_, _) => { opens++; throw new InvalidOperationException(); }, (_, _) => Task.CompletedTask, _ => false));
        Assert.Equal(1, opens);
    }

    [Fact]
    public async Task UnresolvableLocalDbThrowsWithStatus()
    {
        var tool = new FakeTool((_, _) => new(1, "", "does not exist"));
        var (resolver, _) = Make(tool);
        var ex = await Assert.ThrowsAsync<LocalDbUnavailableException>(() => SqlConnector.OpenAsync(Builder(@"(localdb)\Gone"),
            @"(localdb)\Gone", default, null, resolver, (_, _) => Task.CompletedTask, null));
        Assert.Equal(LocalDbState.Missing, ex.Status.State);
    }

    [Theory]
    [InlineData(-2, "timeout", true)]
    [InlineData(53, "network path not found", true)]
    [InlineData(233, "no process on the other end of the pipe", true)]
    [InlineData(10054, "reset", true)]
    [InlineData(18456, "Login failed for user", false)]
    [InlineData(229, "permission denied", false)]
    [InlineData(4060, "Cannot open database requested by the login", false)]
    [InlineData(4060, "Database is being recovered", true)]
    [InlineData(208, "Invalid object name", false)]
    public void TransientClassification(int number, string message, bool expected) =>
        Assert.Equal(expected, SqlConnector.IsTransient(number, message));

    [Fact]
    public void LoginFailureAmongTheErrorsIsNeverTransient() =>
        Assert.False(SqlConnector.IsTransient(-2, "x", [-2, 18456]));

    [Theory]
    [InlineData(@"(localdb)\MSSQLLocalDB", "EwcrSqlAcrs_0123456789abcdef0123456789abcdef", true)]
    [InlineData(@"(localdb)\MSSQLLocalDB", "ACRS", false)]
    [InlineData(@"np:\\.\pipe\LOCALDB#A1B2\tsql\query", "EwcrSqlAcrs_0123456789abcdef0123456789abcdef", false)]
    public void IsSandboxStillDependsOnTheLogicalServerOnly(string server, string database, bool expected) =>
        Assert.Equal(expected, SqlSources.IsSandbox(new SqlSourceOptions(server, database), "Acrs"));
}
