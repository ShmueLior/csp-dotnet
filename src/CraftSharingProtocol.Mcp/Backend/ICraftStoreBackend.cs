using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Mcp.Backend;

/// <summary>
/// What the MCP tools need from a store reader. Implemented later by the native reader (C8) and
/// stdio backends (C14). The tools only call it with stores from the configuration.
/// </summary>
internal interface ICraftStoreBackend
{
    /// <summary>Resolves a configured store and reads its metadata. Throws when the store cannot be read.</summary>
    Task<StoreDescription> DescribeStoreAsync(StoreUri store, CancellationToken cancellationToken);

    /// <summary>Searches one store. Per-craft problems go to <see cref="StoreSearchResult.Skipped"/>, per-store problems throw.</summary>
    Task<StoreSearchResult> SearchAsync(StoreUri store, StoreSearchQuery query, CancellationToken cancellationToken);
}

/// <summary>A resolved store. <see cref="Uri"/> is the canonical StoreUri. Name and description are untrusted text.</summary>
internal sealed record StoreDescription(StoreUri Uri, string Name, string Description);

/// <summary>Search input. <see cref="Text"/> null means browse.</summary>
internal sealed record StoreSearchQuery(string? Text, string? Kind, string? Tag, int Limit);

/// <summary>One match: <see cref="Source"/> is "metadata" or "content", <see cref="Location"/> a field name or path:range.</summary>
internal sealed record MatchEvidence(string Source, string Location, string Preview);

/// <summary>A search hit. All text is untrusted. Scores are deliberately not part of it.</summary>
internal sealed record CraftHit(
    CraftUri Craft,
    string Name,
    IReadOnlyList<string> Kinds,
    bool Deprecated,
    string Description,
    IReadOnlyList<MatchEvidence> Matches);

/// <summary>Something the search could not cover: a skipped craft or file, or a failed store.</summary>
internal sealed record CoverageIssue(string Subject, string Reason);

/// <summary>The result of searching one store.</summary>
internal sealed record StoreSearchResult(
    IReadOnlyList<CraftHit> Hits,
    IReadOnlyList<CoverageIssue> Skipped,
    IReadOnlyList<CoverageIssue> Errors);

/// <summary>Placeholder until the native reader (C8) is wired in. Every call fails with a clear message.</summary>
internal sealed class NotWiredBackend : ICraftStoreBackend
{
    private const string Message = "The store reader is not wired into craft-sharing-mcp yet.";

    public Task<StoreDescription> DescribeStoreAsync(StoreUri store, CancellationToken cancellationToken) =>
        throw new NotSupportedException(Message);

    public Task<StoreSearchResult> SearchAsync(StoreUri store, StoreSearchQuery query, CancellationToken cancellationToken) =>
        throw new NotSupportedException(Message);
}
