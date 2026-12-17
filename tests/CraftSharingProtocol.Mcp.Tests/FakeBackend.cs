using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Mcp.Backend;

namespace CraftSharingProtocol.Mcp.Tests;

internal sealed class FakeBackend : ICraftStoreBackend
{
    internal const string Id1 = "craft_4z3gq4mysx9j79mr9dby5grfgq";
    internal const string Digest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    internal Dictionary<StoreUri, StoreDescription> Stores { get; } = [];

    internal Dictionary<StoreUri, StoreSearchResult> Results { get; } = [];

    internal HashSet<StoreUri> Failing { get; } = [];

    internal List<StoreUri> Touched { get; } = [];

    internal List<StoreSearchQuery> Queries { get; } = [];

    internal static StoreUri Store(string name) => StoreUri.Parse("csp+file:///srv/" + name);

    internal static CraftUri Pinned(StoreUri store, string id = Id1) => CraftUri.Parse(store.Value + "#" + id + "@" + Digest);

    internal static CraftHit Hit(StoreUri store, string name = "Review helper", string description = "Helps review.", bool deprecated = false) =>
        new(Pinned(store), name, ["skill"], deprecated, description, [new MatchEvidence("metadata", "name", name)]);

    internal FakeBackend With(StoreUri store, string name = "Store", params CraftHit[] hits)
    {
        Stores[store] = new StoreDescription(store, name, "A store.");
        Results[store] = new StoreSearchResult(hits, [], []);
        return this;
    }

    public Task<StoreDescription> DescribeStoreAsync(StoreUri store, CancellationToken cancellationToken)
    {
        Touched.Add(store);
        if (Failing.Contains(store) || !Stores.TryGetValue(store, out var info))
        {
            throw new InvalidOperationException("store unreadable");
        }

        return Task.FromResult(info);
    }

    public Task<StoreSearchResult> SearchAsync(StoreUri store, StoreSearchQuery query, CancellationToken cancellationToken)
    {
        Touched.Add(store);
        Queries.Add(query);
        if (Failing.Contains(store))
        {
            throw new InvalidOperationException("store unreadable");
        }

        return Task.FromResult(Results[store]);
    }
}
