using System.Security.Cryptography;
using System.Text;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Mcp.Config;
using CraftSharingProtocol.State;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Mcp.Backend;

/// <summary>
/// Adapts the library's <see cref="FileCraftStore"/> (C8) to the MCP tools' backend interface. Only <c>csp+file</c>
/// stores from the config are registered; every result is already validated and verified by the library.
/// </summary>
internal sealed class FileStoreBackend(FileCraftStore reader) : ICraftStoreBackend
{
    /// <summary>Registers the config's <c>csp+file</c> stores. Stores that cannot be registered fail on use.</summary>
    internal static FileStoreBackend Create(McpConfig config)
    {
        var paths = new List<string>();
        var seen = new HashSet<StoreUri>();
        foreach (var configured in config.Stores)
        {
            if (FileStoreLocation.TryGetPath(configured, out var path))
            {
                try
                {
                    if (seen.Add(FileCraftStore.GetStoreUri(path)))
                    {
                        paths.Add(path);
                    }
                }
                catch (ArgumentException)
                {
                    // Not usable as a store path; calls for this store report "not a registered store".
                }
            }
        }

        IConsumerStateStore? state = config.StatePath is null ? null : new JsonFileConsumerStateStore(config.StatePath);
        return new FileStoreBackend(new FileCraftStore(paths, state));
    }

    public Task<StoreDescription> DescribeStoreAsync(StoreUri store, CancellationToken cancellationToken)
    {
        var metadata = reader.Resolve(store);
        return Task.FromResult(new StoreDescription(metadata.Uri, metadata.Name, metadata.Description));
    }

    public Task<StoreSearchResult> SearchAsync(StoreUri store, StoreSearchQuery query, CancellationToken cancellationToken)
    {
        var filters = query.Kind is null && query.Tag is null ? null : new CraftSearchFilters { Kind = query.Kind, Tag = query.Tag };
        var result = reader.Search(new CraftSearchRequest
        {
            Query = query.Text is null ? null : new CraftSearchQuery(query.Text),
            StoreUris = [store],
            Filters = filters,
            Limit = query.Limit,
        });

        var hits = result.Hits.Select(h => new CraftHit(
            h.Craft.PinnedUri,
            h.Craft.Metadata.Name,
            h.Craft.Metadata.Kinds,
            h.Craft.Deprecated,
            h.Craft.Metadata.Description,
            [.. h.Matches.Select(m => new MatchEvidence("metadata", m.Field, m.Text))],
            Labels(h.Craft.Lifecycle))).ToList();

        // result_limit only says more hits exist than were asked for; the tool applies its own limit, so it is not a
        // coverage gap. Store failures are.
        var errors = result.Errors.Select(e => new CoverageIssue(e.Store.Value, $"{e.Code}: {e.Message}")).ToList();
        return Task.FromResult(new StoreSearchResult(hits, [], errors));
    }

    public Task<FetchedCraft> FetchAsync(CraftUri craft, CancellationToken cancellationToken)
    {
        CraftFetchResult fetched;
        try
        {
            fetched = reader.Fetch(craft);
        }
        catch (CraftStoreException e) when (e.Code == CraftStoreErrorCode.Refused && e.Lifecycle is { } verdict)
        {
            throw new CraftRefusedException(
                verdict.State.ToString().ToLowerInvariant(),
                verdict.Label ?? e.Message,
                verdict.UntrustedReason,
                verdict.SuccessorLabels);
        }

        var revision = fetched.Revision;
        var metadata = revision.Metadata;
        var manifest = revision.Manifest.Manifest;
        var document = CanonicalCraftDocument.Encode(metadata.ToJsonObject(), revision.Body);
        var exact = string.Equals(Convert.ToHexString(SHA256.HashData(document)), manifest.CraftDocumentSha256, StringComparison.OrdinalIgnoreCase);

        var details = new CraftDetails(
            metadata.Name,
            metadata.Description,
            metadata.Kinds,
            metadata.ApplicabilityContexts,
            metadata.ExclusionContexts,
            metadata.Tags,
            [.. metadata.Provenance.Select(p => p.By).Distinct(StringComparer.Ordinal)],
            metadata.UnknownKeyCount);

        return Task.FromResult(new FetchedCraft(
            craft.Pin(fetched.Digest),
            fetched.Digest,
            fetched.Lifecycle.State.ToString().ToLowerInvariant(),
            Labels(fetched.Lifecycle),
            fetched.Lifecycle.UntrustedReason,
            details,
            Encoding.UTF8.GetString(document),
            exact,
            manifest.CraftDocumentSize,
            revision.Body,
            [.. manifest.Assets.Keys.Order(StringComparer.Ordinal)]));
    }

    private static List<string> Labels(LifecycleVerdict verdict) =>
        verdict.Label is null ? [.. verdict.SuccessorLabels] : [verdict.Label, .. verdict.SuccessorLabels];
}
