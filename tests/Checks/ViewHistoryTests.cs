using Workbench;
using Xunit;

namespace Checks;

public sealed class ViewHistoryTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ewcr-views-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    private static Request Item(int id) => new(id, $"Request {id}", "Open", "Dev", "", null, "ERNIE Web", "", true, false, false, false, []);

    [Fact]
    public void OpeningARequestIsRememberedPerUserAcrossRestarts()
    {
        var views = new ViewHistory(folder);
        views.Record("TDev", 90001, new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc));
        views.Record("tdev", 90002, new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc));
        views.Record("someone", 90003);
        views.Record("TDEV", 90001, new DateTime(2026, 12, 18, 11, 0, 0, DateTimeKind.Utc));

        var reloaded = new ViewHistory(folder).For("tdev");
        Assert.Equal([90001, 90002], reloaded.Select(entry => entry.Id));
        Assert.Single(new ViewHistory(folder).For("someone"));
        Assert.Empty(new ViewHistory(folder).For("nobody"));
    }

    [Fact]
    public void HistoryIsCapped()
    {
        var views = new ViewHistory(folder);
        for (var id = 1; id <= ViewHistory.Limit + 10; id++) views.Record("u", id);
        var kept = new ViewHistory(folder).For("u");
        Assert.Equal(ViewHistory.Limit, kept.Count);
        Assert.Equal(ViewHistory.Limit + 10, kept[0].Id);
    }

    [Fact]
    public void MergeKeepsTheLatestViewAndDropsUnknownRequests()
    {
        var all = new[] { Item(1), Item(2), Item(3) };
        var acrs = new[] { new ViewedRequest(all[0], new DateTime(2026, 12, 1)), new ViewedRequest(all[1], new DateTime(2026, 12, 10)) };
        var local = new[] { new ViewHistory.Entry(1, new DateTime(2026, 12, 15)), new ViewHistory.Entry(3, new DateTime(2026, 12, 5)), new ViewHistory.Entry(99, new DateTime(2026, 12, 20)) };

        var merged = ViewHistory.Merge(acrs, local, all);

        Assert.Equal([1, 2, 3], merged.Select(viewed => viewed.Request.Id));
        Assert.Equal(new DateTime(2026, 12, 15), merged[0].ViewedUtc);
    }

    [Fact]
    public void CorruptFileStartsEmpty()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "recent.json"), "{not json");
        Assert.Empty(new ViewHistory(folder).For("u"));
    }
}
