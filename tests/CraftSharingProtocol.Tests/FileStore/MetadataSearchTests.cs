using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests.FileStore;

/// <summary>Matching and ranking rules of <c>crafts/search</c> on in-memory catalog entries.</summary>
public sealed class MetadataSearchTests
{
    // Craft IDs in ascending order, so the URI tie-break alone would put Low first.
    private static readonly CraftId _low = SampleStore.Gone;
    private static readonly CraftId _high = SampleStore.Retry;
    private static readonly StoreUri _store = StoreUri.Parse("csp+file:///srv/crafts");
    private static readonly RevisionDigest _digest = RevisionDigest.Parse("sha256:" + new string('a', 64));

    [Fact]
    public void Rank_Key1_ActiveBeforeDeprecated()
    {
        var deprecated = Entry(_low, "retry-backoff", "retry backoff", deprecated: true);
        var active = Entry(_high, "other", "retry");

        Assert.Equal([active, deprecated], Rank("retry backoff", deprecated, active));
    }

    [Fact]
    public void Rank_Key2_MoreQueryTokensAcrossMetadata()
    {
        var fewer = Entry(_low, "tool", "retry");
        var more = Entry(_high, "tool", "retry", contexts: ["Backoff needed"]);

        Assert.Equal([more, fewer], Rank("retry backoff", fewer, more));
    }

    [Fact]
    public void Rank_Key3_ExactFullNameFirst()
    {
        var partial = Entry(_low, "retry-helper-x", "d");
        var exact = Entry(_high, "retry-helper", "d");

        Assert.Equal([exact, partial], Rank("retry-helper", partial, exact));
    }

    [Fact]
    public void Rank_Key3_ExactNameUsesCasePolicy()
    {
        var partial = Entry(_low, "retry-helper-x", "d");
        var exact = Entry(_high, "retry-helper", "d");

        Assert.Equal([exact, partial], Rank("RETRY-HELPER", partial, exact));
    }

    [Fact]
    public void Rank_Key4_MoreQueryTokensInNameOrTags()
    {
        var description = Entry(_low, "tool", "cache and redis");
        var nameAndTags = Entry(_high, "cache-tool", "x", tags: ["redis"]);

        Assert.Equal([nameAndTags, description], Rank("cache redis", description, nameAndTags));
    }

    [Fact]
    public void Rank_Key5_CanonicalUriBreaksTies()
    {
        var high = Entry(_high, "tool", "retry");
        var low = Entry(_low, "tool", "retry");

        Assert.Equal([low, high], Rank("retry", high, low));
    }

    [Fact]
    public void Rank_PhraseWithoutTokenOverlap_StillMatches()
    {
        var entry = Entry(_low, "tool", "uses -- as separator");

        Assert.Equal([entry], Rank(new CraftSearchQuery("--", CraftSearchMatchMode.Phrase), entry));
    }

    [Fact]
    public void Browse_UsesOnlyActiveFirstAndUri()
    {
        var deprecated = Entry(_low, "a", "d", deprecated: true);
        var high = Entry(_high, "a", "d");
        var low = Entry(_low, "z", "d");

        var ranked = Order(null, deprecated, high, low);

        Assert.Equal([low, high, deprecated], ranked);
    }

    [Theory]
    [InlineData("zzz retri", CraftSearchMatchMode.Keywords, true)]
    [InlineData("zzz\u3000retri", CraftSearchMatchMode.Keywords, true)]
    [InlineData("zzz\u00A0retri", CraftSearchMatchMode.Keywords, true)]
    [InlineData("zzz qqq", CraftSearchMatchMode.Keywords, false)]
    [InlineData("bound retries", CraftSearchMatchMode.Phrase, true)]
    [InlineData("bound  retries", CraftSearchMatchMode.Phrase, false)]
    [InlineData("zzz retries", CraftSearchMatchMode.Phrase, false)]
    [InlineData("retr.*", CraftSearchMatchMode.Keywords, false)]
    [InlineData("\"retry\"", CraftSearchMatchMode.Keywords, false)]
    [InlineData("name:retry", CraftSearchMatchMode.Keywords, false)]
    [InlineData("retry OR zzz", CraftSearchMatchMode.Phrase, false)]
    [InlineData("STRASSE", CraftSearchMatchMode.Keywords, true)]
    [InlineData("ΣΊΣΥΦΟΣ", CraftSearchMatchMode.Keywords, true)]
    public void Match_Rules(string text, CraftSearchMatchMode mode, bool expected)
    {
        var entry = Entry(_low, "tool", "Bound retries for the straße of σίσυφος");

        Assert.Equal(expected, Matches(new CraftSearchQuery(text, mode), entry));
    }

    [Fact]
    public void Match_CaseSensitive_ComparesExactCase()
    {
        var entry = Entry(_low, "tool", "Bound retries");

        Assert.True(Matches(new CraftSearchQuery("Bound", caseSensitive: true), entry));
        Assert.False(Matches(new CraftSearchQuery("bound", caseSensitive: true), entry));
    }

    [Fact]
    public void Match_ExclusionContextsAreNotSearchable()
    {
        var entry = Entry(_low, "tool", "d", exclusions: ["Never for payments"]);

        Assert.False(Matches(new CraftSearchQuery("payments"), entry));
    }

    [Fact]
    public void Match_Evidence_IsOriginalValueBoundedToThree()
    {
        var entry = Entry(_low, "retry-tool", "Retry it", contexts: ["retry a", "retry b"], tags: ["retry"]);

        var hit = MetadataSearch.Match(MetadataSearch.Prepare(new CraftSearchQuery("RETRY")), entry)!.Hit;

        Assert.Equal(["name", "description", "applicability_contexts"], hit.Matches.Select(m => m.Field));
        Assert.Equal("Retry it", hit.Matches[1].Text);
        Assert.True(hit.MatchesTruncated);
    }

    [Fact]
    public void Match_Evidence_NotTruncatedWhenAllShown()
    {
        var entry = Entry(_low, "tool", "Retry it", tags: ["retry"]);

        var hit = MetadataSearch.Match(MetadataSearch.Prepare(new CraftSearchQuery("retry")), entry)!.Hit;

        Assert.Equal(["description", "tags"], hit.Matches.Select(m => m.Field));
        Assert.False(hit.MatchesTruncated);
    }

    [Theory]
    [InlineData(" \t\u3000")]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("a\0b")]
    [InlineData("")]
    public void Prepare_InvalidText_IsInvalidParameter(string text)
    {
        var ex = Assert.Throws<CraftStoreException>(() => MetadataSearch.Prepare(new CraftSearchQuery(text)));

        Assert.Equal(("/query/text", CraftStoreErrorCode.InvalidParameter), (ex.Parameter, ex.Code));
    }

    [Fact]
    public void Prepare_FoldedTextOverBound_IsInvalid()
    {
        var text = new string('ß', 1000);

        Assert.Throws<CraftStoreException>(() => MetadataSearch.Prepare(new CraftSearchQuery(text)));
        Assert.NotNull(MetadataSearch.Prepare(new CraftSearchQuery(text, caseSensitive: true)));
        Assert.NotNull(MetadataSearch.Prepare(new CraftSearchQuery(string.Concat(Enumerable.Repeat("\U0001F600", 1024)))));
    }

    [Fact]
    public void Prepare_WhitespaceOnlyPhrase_IsAllowed()
    {
        Assert.NotNull(MetadataSearch.Prepare(new CraftSearchQuery("  ", CraftSearchMatchMode.Phrase)));
    }

    [Fact]
    public void Filters_IntersectByExactMembership()
    {
        var entry = Entry(_low, "tool", "d", tags: ["Go"], by: ["github.com/alice", "github.com/bob"], kind: "procedure");

        Assert.True(MetadataSearch.PassesFilters(entry, new CraftSearchFilters { Id = _low, Author = "github.com/bob", Kind = "procedure", Tag = "Go" }));
        Assert.False(MetadataSearch.PassesFilters(entry, new CraftSearchFilters { Id = _high }));
        Assert.False(MetadataSearch.PassesFilters(entry, new CraftSearchFilters { Author = "github.com/carol" }));
        Assert.False(MetadataSearch.PassesFilters(entry, new CraftSearchFilters { Kind = "reference" }));
        Assert.False(MetadataSearch.PassesFilters(entry, new CraftSearchFilters { Tag = "go" }));
        Assert.False(MetadataSearch.PassesFilters(entry, new CraftSearchFilters { Tag = "Go", Kind = "reference" }));
    }

    [Theory]
    [InlineData("not a user uri", null, null, "/filters/author")]
    [InlineData(null, "", null, "/filters/kind")]
    [InlineData(null, null, " bad tag ", "/filters/tag")]
    public void Filters_Invalid_AreRejected(string? author, string? kind, string? tag, string parameter)
    {
        var ex = Assert.Throws<CraftStoreException>(() => MetadataSearch.ValidateFilters(new CraftSearchFilters { Author = author, Kind = kind, Tag = tag }));

        Assert.Equal(parameter, ex.Parameter);
    }

    [Fact]
    public void Tokenize_UsesLetterAndNumberRuns()
    {
        Assert.Equal(["retry", "v2", "naïve", "über", "日本語", "x²"], MetadataSearch.Tokenize("retry-v2 naïve über/日本語 x²"));
        Assert.Empty(MetadataSearch.Tokenize("-- ** !!"));
    }

    [Fact]
    public void CompareCodePoints_OrdersSupplementaryAfterBmp()
    {
        Assert.True(MetadataSearch.CompareCodePoints("～", "\U0001F600") < 0);
        Assert.True(string.CompareOrdinal("～", "\U0001F600") > 0);
        Assert.True(MetadataSearch.CompareCodePoints("a", "ab") < 0);
        Assert.Equal(0, MetadataSearch.CompareCodePoints("ab", "ab"));
    }

    private static CraftListEntry Entry(CraftId id, string name, string description, string[]? contexts = null, string[]? tags = null, bool deprecated = false, string[]? exclusions = null, string[]? by = null, string kind = "procedure")
    {
        var metadata = CraftMetadata.Parse(StoreBuilder.Metadata(id, name, description, contexts, tags, by, kind, exclusions));
        var json = StoreBuilder.Index(id, _digest);
        if (deprecated)
        {
            json["deprecated"] = StoreBuilder.Marker("Old");
        }

        var index = CraftIndex.Parse(json);
        var authors = metadata.Provenance.Select(p => p.By).Distinct().ToArray();
        return new CraftListEntry(CraftUri.Parse($"{_store}#{id}"), _digest, metadata, authors, index.UpdatedAt, LifecyclePolicy.ForDiscovery(_store, index));
    }

    private static bool Matches(CraftSearchQuery query, CraftListEntry entry) =>
        MetadataSearch.Match(MetadataSearch.Prepare(query), entry) is not null;

    private static List<CraftListEntry> Rank(string text, params CraftListEntry[] entries) => Rank(new CraftSearchQuery(text), entries);

    private static List<CraftListEntry> Rank(CraftSearchQuery query, params CraftListEntry[] entries) => Order(MetadataSearch.Prepare(query), entries);

    private static List<CraftListEntry> Order(MetadataSearch.Prepared? query, params CraftListEntry[] entries)
    {
        var scored = entries.Select(e => MetadataSearch.Match(query, e)).OfType<MetadataSearch.Scored>().ToList();
        scored.Sort((a, b) => MetadataSearch.Compare(a, b, browse: query is null));
        return [.. scored.Select(s => s.Hit.Craft)];
    }
}
