using System.Text.Json.Serialization;

namespace CraftSharingProtocol.Mcp.Tools;

// Output shapes of the tools. Every field marked untrusted holds store-provided text that was sanitized
// (controls and invisible formatting removed, 1,024 code points at most). As JSON it is always a string literal.

internal sealed record ListStoresOutput(
    [property: JsonPropertyName("untrustedNotice")] string UntrustedNotice,
    [property: JsonPropertyName("stores")] IReadOnlyList<StoreEntry> Stores);

internal sealed record StoreEntry(
    [property: JsonPropertyName("configuredUri")] string ConfiguredUri,
    [property: JsonPropertyName("canonicalUri")] string? CanonicalUri,
    [property: JsonPropertyName("available")] bool Available,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("error")] string? Error);

internal sealed record SearchOutput(
    [property: JsonPropertyName("untrustedNotice")] string UntrustedNotice,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("searchedStores")] IReadOnlyList<string> SearchedStores,
    [property: JsonPropertyName("hits")] IReadOnlyList<HitEntry> Hits,
    [property: JsonPropertyName("coverage")] CoverageEntry Coverage);

internal sealed record HitEntry(
    [property: JsonPropertyName("craft")] string Craft,
    [property: JsonPropertyName("store")] string Store,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kinds")] IReadOnlyList<string> Kinds,
    [property: JsonPropertyName("deprecated")] bool Deprecated,
    [property: JsonPropertyName("lifecycleLabels")] IReadOnlyList<string> LifecycleLabels,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("matches")] IReadOnlyList<MatchEntry> Matches);

internal sealed record MatchEntry(
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("location")] string Location,
    [property: JsonPropertyName("preview")] string Preview);

internal sealed record CoverageEntry(
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("skipped")] IReadOnlyList<CoverageItem> Skipped,
    [property: JsonPropertyName("errors")] IReadOnlyList<CoverageItem> Errors);

internal sealed record CoverageItem(
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("reason")] string Reason);

// csp_get_craft. status is approved, refused, not_approved or approval_required. Metadata, labels, reason and asset
// paths are untrusted and sanitized. body is the approved CRAFT.md body and is only set when status is approved.
internal sealed record GetCraftOutput(
    [property: JsonPropertyName("untrustedNotice")] string UntrustedNotice,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("craft")] string Craft,
    [property: JsonPropertyName("store")] string Store,
    [property: JsonPropertyName("digest")] string Digest,
    [property: JsonPropertyName("verified")] bool Verified,
    [property: JsonPropertyName("lifecycle")] string Lifecycle,
    [property: JsonPropertyName("lifecycleLabels")] IReadOnlyList<string> LifecycleLabels,
    [property: JsonPropertyName("untrustedReason")] string? UntrustedReason,
    [property: JsonPropertyName("approval")] ApprovalEntry? Approval,
    [property: JsonPropertyName("reviewCommand")] string? ReviewCommand,
    [property: JsonPropertyName("metadata")] CraftMetadataEntry? Metadata,
    [property: JsonPropertyName("unknownKeysWithheld")] int? UnknownKeysWithheld,
    [property: JsonPropertyName("assets")] IReadOnlyList<string>? Assets,
    [property: JsonPropertyName("body")] string? Body);

internal sealed record ApprovalEntry(
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("scope")] string Scope,
    [property: JsonPropertyName("at")] DateTimeOffset At,
    [property: JsonPropertyName("reviewer")] string Reviewer);

internal sealed record CraftMetadataEntry(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("kinds")] IReadOnlyList<string> Kinds,
    [property: JsonPropertyName("applicabilityContexts")] IReadOnlyList<string> ApplicabilityContexts,
    [property: JsonPropertyName("exclusionContexts")] IReadOnlyList<string> ExclusionContexts,
    [property: JsonPropertyName("tags")] IReadOnlyList<string> Tags,
    [property: JsonPropertyName("authors")] IReadOnlyList<string> Authors);
