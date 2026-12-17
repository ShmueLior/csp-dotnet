using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Mcp.Backend;

/// <summary>
/// What the MCP tools need from a store reader. Implemented by <see cref="FileStoreBackend"/> over the native reader (C8),
/// and later by stdio backends (C14). The tools only call it with stores from the configuration.
/// </summary>
internal interface ICraftStoreBackend
{
    /// <summary>Resolves a configured store and reads its metadata. Throws when the store cannot be read.</summary>
    Task<StoreDescription> DescribeStoreAsync(StoreUri store, CancellationToken cancellationToken);

    /// <summary>Searches one store. Per-craft problems go to <see cref="StoreSearchResult.Skipped"/>, per-store problems throw.</summary>
    Task<StoreSearchResult> SearchAsync(StoreUri store, StoreSearchQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches, verifies and applies the adoption lifecycle policy to a pinned craft. Throws
    /// <see cref="CraftRefusedException"/> for a revoked or deleted revision or craft, and other exceptions when the
    /// craft cannot be read or verified.
    /// </summary>
    Task<FetchedCraft> FetchAsync(CraftUri craft, CancellationToken cancellationToken);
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
    IReadOnlyList<MatchEvidence> Matches,
    IReadOnlyList<string>? LifecycleLabels = null);

/// <summary>Something the search could not cover: a skipped craft or file, or a failed store.</summary>
internal sealed record CoverageIssue(string Subject, string Reason);

/// <summary>The result of searching one store.</summary>
internal sealed record StoreSearchResult(
    IReadOnlyList<CraftHit> Hits,
    IReadOnlyList<CoverageIssue> Skipped,
    IReadOnlyList<CoverageIssue> Errors);

/// <summary>
/// A fetched and verified revision. <see cref="Document"/> is the full <c>CRAFT.md</c> for human review only;
/// <see cref="Body"/> and <see cref="Metadata"/> are what the agent may get after approval. All text is untrusted.
/// </summary>
internal sealed record FetchedCraft(
    CraftUri Craft,
    RevisionDigest Digest,
    string Lifecycle,
    IReadOnlyList<string> LifecycleLabels,
    string? UntrustedReason,
    CraftDetails Metadata,
    string Document,
    bool DocumentIsExact,
    long DocumentSize,
    string Body,
    IReadOnlyList<string> AssetPaths);

/// <summary>The defined metadata fields an agent may see. Unknown top-level keys are only counted.</summary>
internal sealed record CraftDetails(
    string Name,
    string Description,
    IReadOnlyList<string> Kinds,
    IReadOnlyList<string> ApplicabilityContexts,
    IReadOnlyList<string> ExclusionContexts,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Authors,
    int UnknownKeyCount);

/// <summary>The lifecycle policy refuses the revision (revoked or deleted). There is no override.</summary>
internal sealed class CraftRefusedException(string state, string label, string? untrustedReason, IReadOnlyList<string> successorLabels)
    : Exception(label)
{
    /// <summary>"revoked" or "deleted".</summary>
    internal string State { get; } = state;

    /// <summary>The C6 lifecycle label.</summary>
    internal string Label { get; } = label;

    /// <summary>The publisher's reason, untrusted.</summary>
    internal string? UntrustedReason { get; } = untrustedReason;

    /// <summary>C6 labels for publisher-suggested replacements.</summary>
    internal IReadOnlyList<string> SuccessorLabels { get; } = successorLabels;
}
