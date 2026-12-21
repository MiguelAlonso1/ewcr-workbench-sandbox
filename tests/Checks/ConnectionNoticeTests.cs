using Workbench;
using Xunit;

namespace Checks;

public sealed class ConnectionNoticeTests
{
    private static readonly DateTime T0 = new(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AnIdenticalMessageIsSuppressedInsideTheWindowAndAllowedAfterIt()
    {
        var throttle = new NotificationThrottle(TimeSpan.FromSeconds(30));
        Assert.True(throttle.Allow("ACRS and ERNIE unavailable", T0));
        Assert.False(throttle.Allow("ACRS and ERNIE unavailable", T0.AddSeconds(10)));
        Assert.False(throttle.Allow("ACRS and ERNIE unavailable", T0.AddSeconds(29)));
        Assert.True(throttle.Allow("ACRS and ERNIE unavailable", T0.AddSeconds(30)));
    }

    [Fact]
    public void DifferentMessagesAreIndependentAndResetForgetsThem()
    {
        var throttle = new NotificationThrottle();
        Assert.True(throttle.Allow("ACRS unavailable", T0));
        Assert.True(throttle.Allow("ERNIE unavailable", T0));
        Assert.False(throttle.Allow("ACRS unavailable", T0.AddSeconds(1)));
        throttle.Reset();
        Assert.True(throttle.Allow("ACRS unavailable", T0.AddSeconds(2)));
    }

    [Fact]
    public void ClockMovingBackwardsDoesNotSuppressForever()
    {
        var throttle = new NotificationThrottle();
        Assert.True(throttle.Allow("x", T0));
        Assert.True(throttle.Allow("x", T0.AddMinutes(-5)));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("ACRS", "ACRS")]
    [InlineData("ACRS|ERNIE", "ACRS and ERNIE")]
    [InlineData("ACRS|ERNIE|Git", "ACRS, ERNIE and Git")]
    public void NamesJoinIntoOneSentence(string names, string expected) =>
        Assert.Equal(expected, NotificationThrottle.Join(names.Length == 0 ? [] : names.Split('|')));

    [Theory]
    [InlineData(@"(localdb)\MSSQLLocalDB", "MSSQLLocalDB")]
    [InlineData(@"  (LocalDB)\Sandbox ", "Sandbox")]
    [InlineData(@"(localdb)\", null)]
    [InlineData("sqlserver01", null)]
    [InlineData("127.0.0.1,1", null)]
    [InlineData(null, null)]
    public void LocalDbInstanceIsReadFromTheServerName(string? server, string? expected) =>
        Assert.Equal(expected, LocalDbServer.Instance(server));

    [Fact]
    public async Task TheDefaultHealthHasNothingToReport()
    {
        IConnectionHealth health = new NoConnectionHealth();
        Assert.Null(health.LocalDb);
        Assert.Null(health.StaleCopyPath);
        Assert.Null(await health.CheckAsync(CancellationToken.None));
    }
}

public sealed class SourceReasonTests
{
    [Fact]
    public void EachSourceGetsItsOwnReasonAndNeverAnotherOnes()
    {
        var problems = new Dictionary<string, string>
        {
            ["ACRS"] = "  Cannot open database (4060)  ",
            ["ERNIE"] = "Login timeout"
        };
        Assert.Equal("Cannot open database (4060)", NotificationThrottle.ReasonFor("ACRS", problems));
        Assert.Equal("Login timeout", NotificationThrottle.ReasonFor("ERNIE", problems));
    }

    [Fact]
    public void ASourceWithoutAProblemHasNoReasonInsteadOfBorrowingOne()
    {
        var problems = new Dictionary<string, string> { ["ACRS"] = "Cannot open database (4060)" };
        Assert.Null(NotificationThrottle.ReasonFor("ERNIE", problems));
        Assert.Null(NotificationThrottle.ReasonFor("ERNIE", null));
        Assert.Null(NotificationThrottle.ReasonFor("ACRS", new Dictionary<string, string> { ["ACRS"] = "  " }));
    }

    [Fact]
    public void LongReasonsAreTrimmed()
    {
        var text = NotificationThrottle.ReasonFor("ACRS", new Dictionary<string, string> { ["ACRS"] = new string('x', 300) })!;
        Assert.Equal(118, text.Length);
        Assert.EndsWith("…", text);
    }
}
