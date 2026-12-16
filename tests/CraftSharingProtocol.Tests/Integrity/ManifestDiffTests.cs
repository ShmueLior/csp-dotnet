using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests.Integrity;

public sealed class ManifestDiffTests
{
    [Fact]
    public void Identical_ReportsNothing()
    {
        var builder = new RevisionBuilder().Asset("scripts/run.sh", "x", executable: true);

        Assert.Empty(ManifestDiff.Compare(Parse(builder), Parse(builder)));
    }

    [Fact]
    public void ReportsEveryDifferingPathInOrdinalOrder()
    {
        var previous = new RevisionBuilder().Asset("scripts/run.sh", "x").Asset("refs/old.txt", "o").Asset("refs/media", "m").Asset("refs/same", "s");
        var current = new RevisionBuilder { DocumentBytes = [1, 2, 3] }
            .Asset("scripts/run.sh", "x", executable: true)
            .Asset("refs/new.txt", "n")
            .Asset("refs/media", "m", mediaType: "text/markdown")
            .Asset("refs/same", "s");

        var changes = ManifestDiff.Compare(Parse(previous), Parse(current));

        Assert.Equal(
            [
                new ManifestChange("CRAFT.md", ManifestFieldChanges.Sha256 | ManifestFieldChanges.Size),
                new ManifestChange("refs/media", ManifestFieldChanges.MediaType),
                new ManifestChange("refs/new.txt", ManifestFieldChanges.Added),
                new ManifestChange("refs/old.txt", ManifestFieldChanges.Removed),
                new ManifestChange("scripts/run.sh", ManifestFieldChanges.Executable),
            ],
            changes);
    }

    [Fact]
    public void SameSizeContentChange_IsReported()
    {
        var changes = ManifestDiff.Compare(Parse(new RevisionBuilder().Asset("a/b", "1")), Parse(new RevisionBuilder().Asset("a/b", "2")));

        Assert.Equal([new ManifestChange("a/b", ManifestFieldChanges.Sha256)], changes);
    }

    private static CraftManifest Parse(RevisionBuilder builder) => CraftManifest.Parse(builder.ManifestJson());
}
