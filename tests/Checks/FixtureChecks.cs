using System.Text.Json;
using Xunit;

namespace Workbench.Checks;

internal static class Fixtures
{
    public static string Root => Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static JsonElement Read(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, path)));
        return document.RootElement.Clone();
    }

    public static JsonElement Expected(string name) => Read($"expected/{name}.json");
}

public sealed class PersonalQueueTests
{
    [Fact]
    public void ActiveWorkIncludesCurrentRolesAndExcludesFormerAssignments()
    {
        var data = new Requests(Fixtures.Root);
        Assert.Equal(new[]{90021,90004,90020,90002,90005,90012,90014,90001,90009,90008},
            data.ActiveWork.Select(row=>row.Id));
        Assert.Equal(13,data.CurrentWork.Count);
        Assert.All(data.ActiveWork,row=>Assert.Contains(row.Assignments,role=>
            role.Current && role.UserName==data.UserName));
    }
}

public sealed class ReconciliationTests
{
    public static TheoryData<string> Scenarios()
    {
        var data = new TheoryData<string>();
        foreach (var scenario in Rows())
            data.Add(scenario.GetProperty("id").GetString()!);
        return data;
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void FindingsMatchFixture(string scenarioId)
    {
        var scenario = Rows().Single(row => row.GetProperty("id").GetString() == scenarioId);
        var expected = scenario.GetProperty("expectedFindings").EnumerateArray()
            .Select(finding => finding.GetProperty("code").GetString()!)
            .Order(StringComparer.Ordinal);
        Assert.Equal(expected, Evidence.Evaluate(scenario));
    }

    [Fact]
    public void EvidenceIncludesTrackerLinksAndCommitHistory()
    {
        var evidence = new Evidence(Fixtures.Root).Get(90004, false);
        Assert.Equal(2, evidence.Commits.Count);
        Assert.NotEmpty(evidence.Links);
        Assert.Contains("TRACKER_BEHIND", evidence.Finding);
    }

    [Fact]
    public void RecordedPullRequestIncludesReviewStatus()
    {
        var review = Assert.Single(new Evidence(Fixtures.Root).Get(90012, false).Reviews);
        Assert.Contains("changes requested", review);
        Assert.Contains("check failed", review);
    }

    [Fact]
    public void IllustrationIdentifiesItsSourceAndShowsFourCommits()
    {
        var evidence = new Evidence(Fixtures.Root).Get(20500, false);
        Assert.Equal(4, evidence.Commits.Count);
        Assert.Contains("Spec illustration", evidence.Explanation);
    }

    private static JsonElement.ArrayEnumerator Rows() =>
        Fixtures.Read("scenarios/reconciliation-scenarios.json").GetProperty("scenarios").EnumerateArray();
}

public sealed class QueueTests
{
    private readonly Requests requests = new(Fixtures.Root);

    [Fact]
    public void CurrentWorkMatchesFixture()
    {
        Assert.Equal(ExpectedIds("my-current-work"), requests.CurrentWork.Select(request => request.Id));
    }

    [Fact]
    public void AssociatedWorkMatchesFixture()
    {
        Assert.Equal(ExpectedIds("associated-with"), requests.AssociatedWork.Select(request => request.Id));
    }

    [Fact]
    public void PeerReviewMatchesFixture()
    {
        var expected = Fixtures.Expected("peer-review-queue").GetProperty("rows").EnumerateArray().Select(row =>
        {
            var days = row.GetProperty("waitingDays");
            return (row.GetProperty("reqId").GetInt32(), days.ValueKind == JsonValueKind.Null ? (int?)null : days.GetInt32(),
                row.GetProperty("reviewer").GetString());
        });
        Assert.Equal(expected, requests.PeerReviewQueue.Select(request => (request.Id, request.ReviewWaitingDays, request.Reviewer)));
    }

    [Fact]
    public void RecentlyViewedMatchesFixture()
    {
        var expected = Fixtures.Expected("recently-viewed").GetProperty("rows").EnumerateArray().Select(row =>
            (row.GetProperty("reqId").GetInt32(), row.GetProperty("lastViewedGMT").GetDateTime()));
        Assert.Equal(expected, requests.RecentlyViewed.Select(item => (item.Request.Id, item.ViewedUtc)));
    }

    private static IEnumerable<int> ExpectedIds(string name) =>
        Fixtures.Expected(name).GetProperty("distinctReqIds").EnumerateArray().Select(id => id.GetInt32());
}
