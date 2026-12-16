using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.FileStore;

/// <summary>
/// The read operations of a CSP backend: <c>stores/resolve</c>, <c>crafts/list</c>, <c>crafts/search</c> and
/// <c>crafts/fetch</c>. Implementations return only validated and verified results and fail with
/// <see cref="CraftStoreException"/>.
/// </summary>
public interface ICraftStoreBackend
{
    /// <summary>The canonical StoreUris of the trusted registered stores.</summary>
    IReadOnlyList<StoreUri> Stores { get; }

    /// <summary>Reads and validates the store metadata and checks that its <c>uri</c> is the canonical location.</summary>
    /// <param name="store">A registered StoreUri.</param>
    /// <returns>The store metadata, with its digest.</returns>
    StoreMetadata Resolve(StoreUri store);

    /// <summary>Lists eligible Crafts by name in code point order, ties by Craft ID.</summary>
    /// <param name="store">A registered StoreUri.</param>
    /// <returns>The catalog entries.</returns>
    IReadOnlyList<CraftListEntry> List(StoreUri store);

    /// <summary>Searches or browses metadata across registered stores.</summary>
    /// <param name="request">The request.</param>
    /// <returns>Ranked hits with coverage.</returns>
    CraftSearchResult Search(CraftSearchRequest request);

    /// <summary>Fetches and verifies the default or pinned revision and applies the lifecycle policy.</summary>
    /// <param name="craft">The CraftUri.</param>
    /// <returns>The verified revision.</returns>
    CraftFetchResult Fetch(CraftUri craft);
}
