using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Lifecycle;

namespace CraftSharingProtocol.Tests.FileStore;

/// <summary>End to end against the checked-in sample store.</summary>
public sealed class SampleStoreTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly StoreUri _store;
    private readonly FileCraftStore _backend;

    public SampleStoreTests()
    {
        _store = StoreUri.Parse(SampleStore.CopyTo(_temp.Path));
        _backend = new FileCraftStore([_temp.Path]);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Resolve_CheckedInCopyAtItsOwnLocation_RejectsPlaceholderUri()
    {
        var backend = new FileCraftStore([SampleStore.CheckedInFolder]);

        var ex = Assert.Throws<CraftStoreException>(() => backend.Resolve(backend.Stores[0]));

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, ex.Code);
        Assert.Contains("canonical location", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_ReturnsMetadataWithDigestOverMetadataWithoutSpec()
    {
        var metadata = _backend.Resolve(_store);

        Assert.Equal(_store, metadata.Uri);
        Assert.Equal("sample-store", metadata.Name);
        var json = metadata.ToJsonObject();
        json.Remove("csp_spec");
        Assert.Equal(CanonicalJson.Sha256Digest(json), metadata.Digest);
    }

    [Fact]
    public void Resolve_StoreDirectoryPath_GivesSameCanonicalUri()
    {
        var backend = new FileCraftStore([Path.Combine(_temp.Path, ".csp_store") + Path.DirectorySeparatorChar]);

        Assert.Equal(_store, backend.Stores[0]);
        Assert.Equal("sample-store", backend.Resolve(_store).Name);
    }

    [Fact]
    public void List_OrdersByNameAndSkipsTombstonesRevokedDefaultsAndUnknownObjects()
    {
        var entries = _backend.List(_store);

        Assert.Equal(["deploy-checklist", "old-logger", "retry-helper"], entries.Select(e => e.Metadata.Name));
        var logger = entries[1];
        Assert.True(logger.Deprecated);
        Assert.Equal(LifecycleLabels.Deprecated, logger.Lifecycle.Label);
        Assert.Equal(["github.com/alice", "github.com/bob"], entries[0].Authors);
        Assert.Equal($"{_store}#{SampleStore.Retry}", entries[2].Uri.Value);
        Assert.Equal(entries[2].Revision, entries[2].PinnedUri.Revision);
    }

    [Fact]
    public void Fetch_Default_VerifiesRevision()
    {
        var result = _backend.Fetch(Uri(SampleStore.Retry));

        Assert.Equal(LifecycleDecision.Allowed, result.Lifecycle.Decision);
        Assert.Equal("retry-helper", result.Revision.Metadata.Name);
        Assert.Equal("Retry at most three times.\n", result.Revision.Body);
        Assert.Equal(result.Index.DefaultRevisionDigest, result.Digest);
        Assert.False(result.Revision.IsComplete);
    }

    [Fact]
    public void Fetch_Deprecated_IsKeptAndLabeled()
    {
        var result = _backend.Fetch(Uri(SampleStore.Logger));

        Assert.Equal(LifecycleDecision.AllowedWithWarning, result.Lifecycle.Decision);
        Assert.Equal(LifecycleState.Deprecated, result.Lifecycle.State);
    }

    [Fact]
    public void Fetch_RevokedDefault_IsRefused()
    {
        var ex = Assert.Throws<CraftStoreException>(() => _backend.Fetch(Uri(SampleStore.Leaky)));

        Assert.Equal(CraftStoreErrorCode.Refused, ex.Code);
        Assert.Equal(LifecycleState.Revoked, ex.Lifecycle!.State);
    }

    [Fact]
    public void Fetch_DeletedCraft_IsRefused()
    {
        var ex = Assert.Throws<CraftStoreException>(() => _backend.Fetch(Uri(SampleStore.Gone)));

        Assert.Equal(CraftStoreErrorCode.Refused, ex.Code);
        Assert.Equal(LifecycleState.Deleted, ex.Lifecycle!.State);
    }

    [Fact]
    public void Fetch_PinnedRevokedRevision_IsRefusedNotSubstituted()
    {
        var index = _backend.Fetch(Uri(SampleStore.Deploy)).Index;
        var revoked = index.Revisions.Single(r => r.Value.Revoked is not null).Key;

        var ex = Assert.Throws<CraftStoreException>(() => _backend.Fetch(Uri(SampleStore.Deploy).Pin(revoked)));

        Assert.Equal(CraftStoreErrorCode.Refused, ex.Code);
        Assert.Equal(LifecycleState.Revoked, ex.Lifecycle!.State);
    }

    [Fact]
    public void Fetch_PinnedDeletedRevision_IsRefused()
    {
        var ex = Assert.Throws<CraftStoreException>(() => _backend.Fetch(Uri(SampleStore.Deploy).Pin(SampleStore.DeployDeleted)));

        Assert.Equal(LifecycleState.Deleted, ex.Lifecycle!.State);
    }

    [Fact]
    public void Fetch_PinnedDefault_ReturnsThatRevision()
    {
        var unpinned = _backend.Fetch(Uri(SampleStore.Deploy));

        var pinned = _backend.Fetch(Uri(SampleStore.Deploy).Pin(unpinned.Digest));

        Assert.Equal("Current checklist.\n", pinned.Revision.Body);
    }

    [Fact]
    public void Fetch_UnlistedDigestOrUnknownCraft_IsNotFound()
    {
        var unlisted = Uri(SampleStore.Retry).Pin(RevisionDigest.Parse("sha256:" + new string('e', 64)));
        var unknown = CraftUri.Parse($"{_store}#craft_4z3gq4mysx9j79mr9dby5grfgq");

        Assert.Equal(CraftStoreErrorCode.NotFound, Assert.Throws<CraftStoreException>(() => _backend.Fetch(unlisted)).Code);
        Assert.Equal(CraftStoreErrorCode.NotFound, Assert.Throws<CraftStoreException>(() => _backend.Fetch(unknown)).Code);
    }

    [Fact]
    public void Search_Browse_ActiveBeforeDeprecatedThenUri()
    {
        var result = _backend.Search(new CraftSearchRequest());

        Assert.Equal(["retry-helper", "deploy-checklist", "old-logger"], result.Hits.Select(h => h.Craft.Metadata.Name));
        Assert.All(result.Hits, h => Assert.Empty(h.Matches));
        Assert.True(result.IsComplete);
    }

    [Fact]
    public void Search_Keywords_RanksAndExcludesRevokedDefault()
    {
        var result = _backend.Search(new CraftSearchRequest { Query = new CraftSearchQuery("retry") });

        // leaky-cache mentions retry but its default is revoked; the deprecated old-logger ranks last.
        Assert.Equal(["retry-helper", "old-logger"], result.Hits.Select(h => h.Craft.Metadata.Name));
        Assert.Equal("name", result.Hits[0].Matches[0].Field);
        Assert.True(result.IsComplete);
    }

    [Fact]
    public void Search_Limit_ReportsResultLimitOnce()
    {
        var result = _backend.Search(new CraftSearchRequest { Limit = 1 });

        Assert.Single(result.Hits);
        Assert.Equal([CraftSearchResult.ResultLimit], result.Skipped);
        Assert.False(result.IsComplete);
    }

    private CraftUri Uri(CraftId id) => CraftUri.Parse($"{_store}#{id}");
}

/// <summary>Regenerates the checked-in sample store when <c>CSP_WRITE_SAMPLE_STORE=1</c>.</summary>
public sealed class SampleStoreGenerator
{
    [Fact]
    public void Generate()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("CSP_WRITE_SAMPLE_STORE") == "1", "Set CSP_WRITE_SAMPLE_STORE=1 to regenerate the sample store.");
        var folder = SampleStore.CheckedInFolder;
        if (Directory.Exists(Path.Combine(folder, ".csp_store")))
        {
            Directory.Delete(Path.Combine(folder, ".csp_store"), recursive: true);
        }

        SampleStore.Write(folder, SampleStore.PlaceholderUri);
    }
}
