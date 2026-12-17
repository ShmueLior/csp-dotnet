using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.FileStore;

/// <summary>How <see cref="CraftSearchQuery.Text"/> matches (<c>query.match</c>).</summary>
public enum CraftSearchMatchMode
{
    /// <summary>Any whitespace-separated term as a literal substring.</summary>
    Keywords,

    /// <summary>The whole text as a literal substring with exact spacing.</summary>
    Phrase,
}

/// <summary>The searched sources (<c>target</c>).</summary>
public enum CraftSearchTarget
{
    /// <summary>Metadata values. The only target this backend supports.</summary>
    Metadata,

    /// <summary>Craft documents and assets. Not supported: rejected with <c>invalid_choice</c>.</summary>
    Content,

    /// <summary>Metadata and content. Not supported: rejected with <c>invalid_choice</c>.</summary>
    All,
}

/// <summary>A text query (<c>CraftSearchQuery</c>).</summary>
/// <param name="text">The query text, 1 to 1024 code points without CR, LF or NUL.</param>
/// <param name="match">The match mode.</param>
/// <param name="caseSensitive"><see langword="false"/> to compare Unicode case folded text.</param>
public sealed class CraftSearchQuery(string text, CraftSearchMatchMode match = CraftSearchMatchMode.Keywords, bool caseSensitive = false)
{
    /// <summary>The query text.</summary>
    public string Text { get; } = text ?? throw new ArgumentNullException(nameof(text));

    /// <summary>The match mode.</summary>
    public CraftSearchMatchMode Match { get; } = match;

    /// <summary><see langword="true"/> for exact case.</summary>
    public bool CaseSensitive { get; } = caseSensitive;
}

/// <summary>Exact catalog filters combined by intersection (<c>CraftSearchFilters</c>).</summary>
public sealed class CraftSearchFilters
{
    /// <summary>A complete Craft ID.</summary>
    public CraftId? Id { get; init; }

    /// <summary>A UserUri that must be in the authors list.</summary>
    public string? Author { get; init; }

    /// <summary>A kind that must be in the kinds list.</summary>
    public string? Kind { get; init; }

    /// <summary>A tag that must be in the tags list, compared by exact code points.</summary>
    public string? Tag { get; init; }
}

/// <summary>A <c>crafts/search</c> request. Omit <see cref="Query"/> to browse.</summary>
public sealed class CraftSearchRequest
{
    /// <summary>The text query, or <see langword="null"/> to browse.</summary>
    public CraftSearchQuery? Query { get; init; }

    /// <summary>The stores to search, or <see langword="null"/> for every registered store.</summary>
    public IReadOnlyList<StoreUri>? StoreUris { get; init; }

    /// <summary>The searched sources. Only <see cref="CraftSearchTarget.Metadata"/> is supported.</summary>
    public CraftSearchTarget Target { get; init; } = CraftSearchTarget.Metadata;

    /// <summary>The filters, or <see langword="null"/>.</summary>
    public CraftSearchFilters? Filters { get; init; }

    /// <summary>The largest number of hits, 1 to 1000.</summary>
    public int Limit { get; init; } = 100;
}

/// <summary>One matching metadata value (<c>CraftMetadataMatch</c>).</summary>
public sealed class CraftMetadataMatch
{
    internal CraftMetadataMatch(string field, string text)
    {
        Field = field;
        Text = text;
    }

    /// <summary><c>name</c>, <c>description</c>, <c>applicability_contexts</c> or <c>tags</c>.</summary>
    public string Field { get; }

    /// <summary>The matching value, clipped to 2048 characters around a match.</summary>
    public string Text { get; }
}

/// <summary>A search hit with its match evidence (<c>CraftSearchHit</c>).</summary>
public sealed class CraftSearchHit
{
    internal CraftSearchHit(CraftListEntry craft, IReadOnlyList<CraftMetadataMatch> matches, bool matchesTruncated)
    {
        Craft = craft;
        Matches = matches;
        MatchesTruncated = matchesTruncated;
    }

    /// <summary>The catalog entry.</summary>
    public CraftListEntry Craft { get; }

    /// <summary>Up to three matching values. Empty when browsing.</summary>
    public IReadOnlyList<CraftMetadataMatch> Matches { get; }

    /// <summary><see langword="true"/> when matching values were omitted.</summary>
    public bool MatchesTruncated { get; }
}

/// <summary>
/// A store or a single Craft that failed during search. A failed store's hits are discarded; a failed Craft is
/// skipped and the store's other Crafts are kept.
/// </summary>
public sealed class CraftSearchFailure
{
    internal CraftSearchFailure(StoreUri store, CraftStoreErrorCode code, string message, CraftId? craft = null)
    {
        Store = store;
        Code = code;
        Message = message;
        Craft = craft;
    }

    /// <summary>The store.</summary>
    public StoreUri Store { get; }

    /// <summary>The failed Craft (its <c>crafts/&lt;id&gt;/</c> directory), or <see langword="null"/> when the whole store failed.</summary>
    public CraftId? Craft { get; }

    /// <summary>The error code.</summary>
    public CraftStoreErrorCode Code { get; }

    /// <summary>A short description.</summary>
    public string Message { get; }
}

/// <summary>A <c>crafts/search</c> result with explicit coverage.</summary>
public sealed class CraftSearchResult
{
    /// <summary>The <c>skipped</c> reason reported when the limit omitted matching Crafts.</summary>
    public const string ResultLimit = "result_limit";

    internal CraftSearchResult(IReadOnlyList<CraftSearchHit> hits, IReadOnlyList<string> skipped, IReadOnlyList<CraftSearchFailure> errors)
    {
        Hits = hits;
        Skipped = skipped;
        Errors = errors;
    }

    /// <summary>The ranked hits, at most the request limit.</summary>
    public IReadOnlyList<CraftSearchHit> Hits { get; }

    /// <summary>Omission reasons: exactly one <see cref="ResultLimit"/> when the limit omitted matches.</summary>
    public IReadOnlyList<string> Skipped { get; }

    /// <summary>Failed stores and Crafts.</summary>
    public IReadOnlyList<CraftSearchFailure> Errors { get; }

    /// <summary><see langword="true"/> when nothing was omitted, so an empty <see cref="Hits"/> establishes absence within the scope.</summary>
    public bool IsComplete => Skipped.Count == 0 && Errors.Count == 0;
}
