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

    internal Dictionary<CraftUri, FetchedCraft> Crafts { get; } = [];

    internal Dictionary<CraftUri, CraftRefusedException> Refusals { get; } = [];

    internal List<CraftUri> Fetched { get; } = [];

    internal static StoreUri Store(string name) => StoreUri.Parse("csp+file:///srv/" + name);

    internal static CraftUri Pinned(StoreUri store, string id = Id1, string digest = Digest) => CraftUri.Parse(store.Value + "#" + id + "@" + digest);

    /// <summary>A verified craft whose CRAFT.md has <paramref name="unknownKeys"/> unknown keys and a body of the given size.</summary>
    internal static FetchedCraft Craft(CraftUri pinned, string body = "Do the thing.\n", int unknownKeys = 0, string lifecycle = "active", IReadOnlyList<string>? labels = null, string? reason = null)
    {
        var unknown = string.Concat(Enumerable.Range(0, unknownKeys).Select(i => $"x_secret_{i}: \"withheld value {i}\"\n"));
        var document = $"---\ncsp_spec: \"0.19.0\"\nid: \"{pinned.Id.Value}\"\nname: \"Review helper\"\n{unknown}---\n{body}";
        var details = new CraftDetails("Review helper", "Helps review.", ["procedure"], ["Code review"], [], ["review"], ["github.com/alice"], unknownKeys);
        return new FetchedCraft(pinned, pinned.Revision!.Value, lifecycle, labels ?? [], reason, details, document, true,
            System.Text.Encoding.UTF8.GetByteCount(document), body, ["scripts/check.sh"]);
    }

    internal FakeBackend WithCraft(FetchedCraft craft)
    {
        Crafts[craft.Craft] = craft;
        return this;
    }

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

    public Task<FetchedCraft> FetchAsync(CraftUri craft, CancellationToken cancellationToken)
    {
        Fetched.Add(craft);
        if (Refusals.TryGetValue(craft, out var refused))
        {
            throw refused;
        }

        return Crafts.TryGetValue(craft, out var fetched)
            ? Task.FromResult(fetched)
            : throw new InvalidOperationException("craft not found");
    }
}
