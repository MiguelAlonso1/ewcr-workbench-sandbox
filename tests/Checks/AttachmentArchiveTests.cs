using Xunit;

namespace Workbench.Checks;

public sealed class AttachmentArchiveTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ewcr-attach-").FullName;
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void DeletedRequestsAttachmentsDoNotShowOnAReusedNumber()
    {
        var source = new Connections();
        var old = new AttachmentStore(90161, source, false, root);
        var stored = Path.Combine(root, "Sample", "90161", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stored);
        File.WriteAllText(Path.Combine(stored, "spec.txt"), "old request");
        Assert.Single(old.Read());

        var archive = old.ArchiveDeleted();

        Assert.NotNull(archive);
        Assert.Empty(new AttachmentStore(90161, source, false, root).Read());
        Assert.True(File.Exists(Path.Combine(archive!, Path.GetFileName(stored), "spec.txt")));
        Assert.Null(new AttachmentStore(90162, source, false, root).ArchiveDeleted());
    }
}
