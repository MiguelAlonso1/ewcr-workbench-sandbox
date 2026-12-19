using Xunit;

namespace Workbench.Checks;

public sealed class CommitEvidenceTests
{
    private readonly Evidence evidence = new(Fixtures.Root);

    [Theory]
    [InlineData(90020, "2ae7b7bec1ada88c928b4d82a350b018534261fd", "EWCR/90020-sandbox")]
    [InlineData(90021, "5da443dd77917cf0c3e0a93552d2218a43ffc1c9", "EWCR/90021-sandbox")]
    public void SandboxBranchCommitsAreRecordedWithFullSha(int id, string sha, string branch)
    {
        var commit = Assert.Single(evidence.Get(id, false).CommitRows);
        Assert.Equal(sha, commit.Sha);
        Assert.False(commit.OnMaster);
        Assert.Contains(branch, commit.Branches);
        Assert.Equal("Miguel Alonso", commit.Author);
    }

    [Fact]
    public void RecordedLinksPointAtTheCommitInTheSandboxRepository()
    {
        var rows = evidence.Get(90004, false).CommitRows;
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Matches("^[0-9a-f]{40}$", row.Sha));
        Assert.All(rows, row => Assert.Equal(
            $"https://github.com/MiguelAlonso1/ewcr-workbench-sandbox/commit/{row.Sha}", row.Url(Evidence.SampleRepository)));
    }

    [Fact]
    public void SpecIllustrationHasNoStructuredCommits()
    {
        Assert.Empty(evidence.Get(20500, false).CommitRows);
    }

    [Fact]
    public void LiveLocalGitLinesAreParsed()
    {
        var commit = CommitInfo.Parse(
            "Branch only · 5da443dd · EWCR 90021 - Add steps · Miguel Alonso · 2026-12-18T20:45:36-05:00 · Branches EWCR/90021-sandbox, origin/EWCR/90021-sandbox")!;
        Assert.Equal("5da443dd", commit.Sha);
        Assert.False(commit.OnMaster);
        Assert.Equal(new[] { "EWCR/90021-sandbox", "origin/EWCR/90021-sandbox" }, commit.Branches);
        Assert.Null(CommitInfo.Parse("Git unavailable · Check the checkout path, Git installation and local refs."));
    }

    [Fact]
    public void BranchLinksKeepTheSlashes()
    {
        Assert.Equal("https://github.com/o/r/tree/EWCR/90021-sandbox", CommitInfo.BranchUrl("o/r", "EWCR/90021-sandbox"));
    }

    [Fact]
    public void OnlyTheKnownPullRequestIsLinked()
    {
        Assert.Equal(1, Evidence.SamplePullRequests[90012]);
    }
}
