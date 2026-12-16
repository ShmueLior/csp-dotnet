using CraftSharingProtocol.State;
using static CraftSharingProtocol.Tests.TestIndexes;

namespace CraftSharingProtocol.Tests.State;

public sealed class JsonFileConsumerStateStoreTests : ConsumerStateRuleTests, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "csp state " + Guid.NewGuid().ToString("N"));

    private string StatePath => Path.Combine(_root, "nested folder", "state.json");

    protected override IConsumerStateStore Create() => new JsonFileConsumerStateStore(StatePath);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void State_survives_a_reload_and_still_rejects_rollback()
    {
        var first = new JsonFileConsumerStateStore(StatePath);
        first.ObserveIndex(Store, Index(Day22, i => i.Revision(Digest1)["revoked"] = Marker(Day22)));
        first.ObserveTombstone(Store, Tombstone(Day23));

        var second = new JsonFileConsumerStateStore(StatePath);
        Assert.NotNull(second.Find(Store, Id)!.Tombstone);
        Assert.Equal(ConsumerStateFault.TombstoneTerminal, second.ObserveIndex(Store, Index(Day22)).Fault);
    }

    [Fact]
    public void Revocation_survives_a_reload()
    {
        new JsonFileConsumerStateStore(StatePath).ObserveIndex(Store, Index(Day22, i => i.Revision(Digest1)["revoked"] = Marker(Day22)));
        var reloaded = new JsonFileConsumerStateStore(StatePath);
        Assert.NotNull(reloaded.Find(Store, Id)!.Index!.Revisions[D1].Revoked);
        Assert.Equal(ConsumerStateFault.Rollback, reloaded.ObserveIndex(Store, Index(Day21)).Fault);
    }

    [Fact]
    public void Rejected_entry_does_not_write_and_no_temp_files_remain()
    {
        var store = new JsonFileConsumerStateStore(StatePath);
        store.ObserveIndex(Store, Index(Day22));
        var before = File.ReadAllBytes(StatePath);
        Assert.False(store.ObserveIndex(Store, Index(Day21)).Accepted);
        Assert.Equal(before, File.ReadAllBytes(StatePath));
        Assert.Equal([StatePath], Directory.GetFiles(Path.GetDirectoryName(StatePath)!));
    }

    [Fact]
    public async Task Concurrent_writers_on_one_path_are_serialized()
    {
        const int count = 24;
        var tasks = Enumerable.Range(0, count).Select(n => Task.Run(() =>
        {
            // A new instance per writer: the per-path lock and the reload keep every write.
            var store = new JsonFileConsumerStateStore(StatePath);
            return (store.ObserveIndex(StoreUriFor(n), Index(Day21)).Accepted, n);
        })).ToArray();

        var results = await Task.WhenAll(tasks);
        Assert.All(results, r => Assert.True(r.Item1));

        var reloaded = new JsonFileConsumerStateStore(StatePath);
        foreach (var (_, n) in results)
        {
            Assert.NotNull(reloaded.Find(StoreUriFor(n), Id));
        }

        Assert.Equal([StatePath], Directory.GetFiles(Path.GetDirectoryName(StatePath)!));
    }

    [Fact]
    public void Corrupt_file_is_reported()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        File.WriteAllText(StatePath, "{ not json");
        Assert.Throws<InvalidDataException>(() => new JsonFileConsumerStateStore(StatePath).Find(Store, Id));
    }

    [Fact]
    public void Missing_file_is_an_empty_state() =>
        Assert.Null(new JsonFileConsumerStateStore(StatePath).Find(Store, Id));

    [Fact]
    public void Default_path_is_under_local_application_data()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "csp-dotnet");
        Assert.StartsWith(expected, JsonFileConsumerStateStore.DefaultPath, StringComparison.Ordinal);
    }

    private static CraftSharingProtocol.Identifiers.StoreUri StoreUriFor(int n) =>
        CraftSharingProtocol.Identifiers.StoreUri.Parse($"csp+https://github.com/user{n}/work");
}
