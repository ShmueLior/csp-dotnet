using System.Text;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.State;

namespace CraftSharingProtocol.Tests.FileStore;

public sealed class FileCraftStoreTests : IDisposable
{
    private static readonly CraftId _a = SampleStore.Gone;
    private static readonly CraftId _b = SampleStore.Retry;

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void List_EmptyStore_IsValid()
    {
        var store = new StoreBuilder(_temp.Path);
        var backend = new FileCraftStore([store.Folder]);

        Assert.Empty(backend.List(backend.Stores[0]));
        Assert.True(backend.Search(new CraftSearchRequest()).IsComplete);
    }

    [Fact]
    public void Resolve_MissingStore_IsNotFound()
    {
        var backend = new FileCraftStore([_temp.Sub("missing")]);

        Assert.Equal(CraftStoreErrorCode.NotFound, Assert.Throws<CraftStoreException>(() => backend.Resolve(backend.Stores[0])).Code);
    }

    [Fact]
    public void Resolve_MissingMetadata_IsNotFound()
    {
        Directory.CreateDirectory(Path.Combine(_temp.Path, ".csp_store"));
        var backend = new FileCraftStore([_temp.Path]);

        Assert.Equal(CraftStoreErrorCode.NotFound, Assert.Throws<CraftStoreException>(() => backend.Resolve(backend.Stores[0])).Code);
    }

    [Fact]
    public void Operations_UnregisteredStore_AreInvalidParameter()
    {
        var store = new StoreBuilder(_temp.Sub("one"));
        var backend = new FileCraftStore([store.Folder]);
        var other = FileCraftStore.GetStoreUri(_temp.Sub("two"));

        Assert.Equal(CraftStoreErrorCode.InvalidParameter, Assert.Throws<CraftStoreException>(() => backend.Resolve(other)).Code);
        Assert.Equal(CraftStoreErrorCode.InvalidParameter, Assert.Throws<CraftStoreException>(() => backend.Fetch(CraftUri.Parse($"{other}#{_a}"))).Code);
        var search = Assert.Throws<CraftStoreException>(() => backend.Search(new CraftSearchRequest { StoreUris = [backend.Stores[0], other] }));
        Assert.Equal("/store_uris/1", search.Parameter);
    }

    [Fact]
    public void Search_DuplicateStores_AreRejected()
    {
        var store = new StoreBuilder(_temp.Path);
        var backend = new FileCraftStore([store.Folder]);

        var ex = Assert.Throws<CraftStoreException>(() => backend.Search(new CraftSearchRequest { StoreUris = [backend.Stores[0], backend.Stores[0]] }));

        Assert.Equal("/store_uris", ex.Parameter);
        Assert.Throws<ArgumentException>(() => new FileCraftStore([store.Folder, store.Root]));
    }

    [Theory]
    [InlineData(CraftSearchTarget.Content)]
    [InlineData(CraftSearchTarget.All)]
    public void Search_ContentTargets_AreInvalidChoice(CraftSearchTarget target)
    {
        var backend = new FileCraftStore([new StoreBuilder(_temp.Path).Folder]);

        var ex = Assert.Throws<CraftStoreException>(() => backend.Search(new CraftSearchRequest { Target = target }));

        Assert.Equal(("invalid_choice", "/target"), (ex.Reason, ex.Parameter));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void Search_LimitOutOfRange_IsInvalid(int limit)
    {
        var backend = new FileCraftStore([new StoreBuilder(_temp.Path).Folder]);

        Assert.Equal("/limit", Assert.Throws<CraftStoreException>(() => backend.Search(new CraftSearchRequest { Limit = limit })).Parameter);
    }

    [Fact]
    public void TamperedDocument_FailsFetchAndListAndIsReportedBySearch()
    {
        var good = new StoreBuilder(_temp.Sub("good"));
        var digest = good.Revision(_b, StoreBuilder.Metadata(_b, "good-craft", "Fine."));
        good.WriteIndex(_b, StoreBuilder.Index(_b, digest));
        var bad = new StoreBuilder(_temp.Sub("bad"));
        var badDigest = bad.Revision(_a, StoreBuilder.Metadata(_a, "bad-craft", "Fine."));
        bad.WriteIndex(_a, StoreBuilder.Index(_a, badDigest));
        var document = bad.PathOf($"crafts/{_a}/revisions/{badDigest.Hex}/CRAFT.md");
        var bytes = File.ReadAllBytes(document);
        bytes[^2] ^= 0x20;
        File.WriteAllBytes(document, bytes);
        var backend = new FileCraftStore([good.Folder, bad.Folder]);
        var badStore = backend.Stores[1];

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.Fetch(CraftUri.Parse($"{badStore}#{_a}"))).Code);
        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.List(badStore)).Code);
        var result = backend.Search(new CraftSearchRequest { Query = new CraftSearchQuery("craft") });
        Assert.Equal(["good-craft"], result.Hits.Select(h => h.Craft.Metadata.Name));
        var error = Assert.Single(result.Errors);
        Assert.Equal((badStore, (CraftId?)_a, CraftStoreErrorCode.InvalidStoredData), (error.Store, error.Craft, error.Code));
        Assert.False(result.IsComplete);
    }

    [Fact]
    public void CorruptCraftNextToGoodOnes_IsReportedAloneAndGoodOnesAreKept()
    {
        var store = new StoreBuilder(_temp.Path);
        var good1 = store.Revision(_a, StoreBuilder.Metadata(_a, "good-one", "Fine craft."));
        store.WriteIndex(_a, StoreBuilder.Index(_a, good1));
        var good2 = store.Revision(SampleStore.Deploy, StoreBuilder.Metadata(SampleStore.Deploy, "good-two", "Fine craft."));
        store.WriteIndex(SampleStore.Deploy, StoreBuilder.Index(SampleStore.Deploy, good2));
        var corrupt = store.Revision(_b, StoreBuilder.Metadata(_b, "corrupt-one", "Fine craft."));
        store.WriteIndex(_b, StoreBuilder.Index(_b, corrupt));
        var manifest = store.PathOf($"crafts/{_b}/revisions/{corrupt.Hex}/craft_manifest.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"size\":", "\"size\": ", StringComparison.Ordinal));
        var backend = new FileCraftStore([store.Folder]);

        var browse = backend.Search(new CraftSearchRequest());
        var query = backend.Search(new CraftSearchRequest { Query = new CraftSearchQuery("craft") });

        foreach (var result in new[] { browse, query })
        {
            Assert.Equal(["good-one", "good-two"], result.Hits.Select(h => h.Craft.Metadata.Name).Order(StringComparer.Ordinal));
            var error = Assert.Single(result.Errors);
            Assert.Equal((backend.Stores[0], (CraftId?)_b, CraftStoreErrorCode.InvalidStoredData), (error.Store, error.Craft, error.Code));
            Assert.Contains("verification failed", error.Message, StringComparison.Ordinal);
            Assert.False(result.IsComplete);
        }

        var list = Assert.Throws<CraftStoreException>(() => backend.List(backend.Stores[0]));
        Assert.Contains(_b.Value, list.Message, StringComparison.Ordinal);
        Assert.Equal("good-one", backend.Fetch(CraftUri.Parse($"{backend.Stores[0]}#{_a}")).Revision.Metadata.Name);
    }

    [Fact]
    public void OversizedDocument_IsRejectedBeforeParsing()
    {
        var store = new StoreBuilder(_temp.Path);
        var digest = store.Revision(_a, StoreBuilder.Metadata(_a, "craft-a", "Fine."));
        store.WriteIndex(_a, StoreBuilder.Index(_a, digest));
        File.AppendAllText(store.PathOf($"crafts/{_a}/revisions/{digest.Hex}/CRAFT.md"), "extra");
        var backend = new FileCraftStore([store.Folder]);

        var ex = Assert.Throws<CraftStoreException>(() => backend.Fetch(CraftUri.Parse($"{backend.Stores[0]}#{_a}")));

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, ex.Code);
    }

    [Fact]
    public void IndexInWrongDirectory_IsInvalidStoredData()
    {
        var store = new StoreBuilder(_temp.Path);
        var digest = store.Revision(_b, StoreBuilder.Metadata(_b, "craft-b", "Fine."));
        store.WriteJson($"crafts/{_b}/craft_index.json", StoreBuilder.Index(_a, digest));
        var backend = new FileCraftStore([store.Folder]);

        var ex = Assert.Throws<CraftStoreException>(() => backend.List(backend.Stores[0]));

        Assert.Contains("directory name", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MetadataOfAnotherCraft_IsInvalidStoredData()
    {
        var store = new StoreBuilder(_temp.Path);
        var digest = store.Revision(_a, StoreBuilder.Metadata(_b, "craft-b", "Fine."));
        store.WriteIndex(_a, StoreBuilder.Index(_a, digest));
        var backend = new FileCraftStore([store.Folder]);

        var ex = Assert.Throws<CraftStoreException>(() => backend.Fetch(CraftUri.Parse($"{backend.Stores[0]}#{_a}")));

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, ex.Code);
    }

    [Fact]
    public void Fetch_IndexRollback_IsRejected()
    {
        var store = new StoreBuilder(_temp.Path);
        var digest = store.Revision(_a, StoreBuilder.Metadata(_a, "craft-a", "Fine."));
        store.WriteIndex(_a, StoreBuilder.Index(_a, digest, StoreBuilder.Day2));
        var state = new InMemoryConsumerStateStore();
        var backend = new FileCraftStore([store.Folder], state);
        var uri = CraftUri.Parse($"{backend.Stores[0]}#{_a}");
        backend.Fetch(uri);

        store.WriteIndex(_a, StoreBuilder.Index(_a, digest, StoreBuilder.Day1));
        var ex = Assert.Throws<CraftStoreException>(() => backend.Fetch(uri));

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, ex.Code);
        Assert.Contains(nameof(ConsumerStateFault.Rollback), ex.Message, StringComparison.Ordinal);
        Assert.Equal(StoreBuilder.Day2, state.Find(backend.Stores[0], _a)!.Index!.UpdatedAt.ToString());
    }

    [Fact]
    public void Fetch_TombstoneAfterIndex_IsAcceptedAndRefused()
    {
        var store = new StoreBuilder(_temp.Path);
        var digest = store.Revision(_a, StoreBuilder.Metadata(_a, "craft-a", "Fine."));
        store.WriteIndex(_a, StoreBuilder.Index(_a, digest));
        var state = new InMemoryConsumerStateStore();
        var backend = new FileCraftStore([store.Folder], state);
        var uri = CraftUri.Parse($"{backend.Stores[0]}#{_a}");
        backend.Fetch(uri);

        store.WriteIndex(_a, StoreBuilder.Tombstone(_a));

        Assert.Equal(CraftStoreErrorCode.Refused, Assert.Throws<CraftStoreException>(() => backend.Fetch(uri)).Code);
        Assert.NotNull(state.Find(backend.Stores[0], _a)!.Tombstone);
    }

    [Fact]
    public void MalformedIndex_IsInvalidStoredData()
    {
        var store = new StoreBuilder(_temp.Path);
        store.WriteBytes($"crafts/{_a}/craft_index.json", Encoding.UTF8.GetBytes("{\"id\":1,\"id\":2}"));
        var backend = new FileCraftStore([store.Folder]);

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.List(backend.Stores[0])).Code);
    }

    [Fact]
    public void LinkedIndex_IsNotFollowed()
    {
        var store = new StoreBuilder(_temp.Path);
        var digest = store.Revision(_a, StoreBuilder.Metadata(_a, "craft-a", "Fine."));
        var outside = Path.Combine(_temp.Path, "outside.json");
        File.WriteAllText(outside, StoreBuilder.Index(_a, digest).ToJsonString());
        try
        {
            File.CreateSymbolicLink(store.PathOf($"crafts/{_a}/craft_index.json"), outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Creating symbolic links needs a privilege here.");
        }

        var backend = new FileCraftStore([store.Folder]);

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.List(backend.Stores[0])).Code);
    }

    [Fact]
    public void GetStoreUri_UsesFileUriOfStoreFolder()
    {
        var uri = FileCraftStore.GetStoreUri(Path.Combine(_temp.Path, "my store"));

        Assert.StartsWith("csp+file:///", uri.Value, StringComparison.Ordinal);
        Assert.EndsWith("/my%20store", uri.Value, StringComparison.Ordinal);
        Assert.Equal(uri, FileCraftStore.GetStoreUri(Path.Combine(_temp.Path, "my store", ".csp_store")));
    }
}
