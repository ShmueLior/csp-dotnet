using System.Globalization;
using System.Text;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.FileStore;

/// <summary>Metadata matching and ranking for <c>crafts/search</c> (protocol 3.3.2).</summary>
internal static class MetadataSearch
{
    public const int MaxQueryLength = 1024;
    public const int MaxMatches = 3;
    public const int MaxMatchText = 2048;
    public const int MaxLimit = 1000;

    /// <summary>A validated query with its case policy applied.</summary>
    internal sealed class Prepared
    {
        public required CraftSearchQuery Query { get; init; }

        public required string Text { get; init; }

        public required IReadOnlyList<string> Terms { get; init; }

        public required HashSet<string> Tokens { get; init; }

        public string Apply(string value) => Query.CaseSensitive ? value : UnicodeCaseFolding.Fold(value);
    }

    /// <summary>A hit with its ranking keys.</summary>
    internal sealed record Scored(CraftSearchHit Hit, int Overlap, bool ExactName, int NameOrTagOverlap);

    public static Prepared Prepare(CraftSearchQuery query)
    {
        const string Parameter = "/query/text";
        var text = query.Text;
        if (text.Length == 0 || CodePoints(text) > MaxQueryLength || text.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0)
        {
            throw Invalid("The query text must have 1 to 1024 code points and no CR, LF or NUL.", Parameter);
        }

        var applied = query.CaseSensitive ? text : UnicodeCaseFolding.Fold(text);
        if (CodePoints(applied) > MaxQueryLength)
        {
            throw Invalid("The case folded query exceeds 1024 code points.", Parameter);
        }

        List<string> terms = query.Match == CraftSearchMatchMode.Phrase ? [applied] : SplitWhitespace(applied);
        if (terms.Count == 0)
        {
            throw Invalid("A keywords query needs at least one term.", Parameter);
        }

        return new Prepared { Query = query, Text = applied, Terms = terms, Tokens = Tokenize(applied) };
    }

    public static void ValidateFilters(CraftSearchFilters? filters)
    {
        if (filters is null)
        {
            return;
        }

        if (filters.Id is { } id && id.Value.Length == 0)
        {
            throw Invalid("The id filter is empty.", "/filters/id");
        }

        if (filters.Author is { } author && !Lexical.IsUserUri(author))
        {
            throw Invalid("The author filter is not a UserUri.", "/filters/author");
        }

        if (filters.Kind is { Length: 0 })
        {
            throw Invalid("The kind filter is empty.", "/filters/kind");
        }

        if (filters.Tag is { } tag && !Lexical.IsTag(tag))
        {
            throw Invalid("The tag filter is not a valid tag.", "/filters/tag");
        }
    }

    public static bool PassesFilters(CraftListEntry entry, CraftSearchFilters? filters) =>
        filters is null
        || ((filters.Id is not { } id || entry.Uri.Id == id)
            && (filters.Author is not { } author || entry.Authors.Contains(author, StringComparer.Ordinal))
            && (filters.Kind is not { } kind || entry.Metadata.Kinds.Contains(kind, StringComparer.Ordinal))
            && (filters.Tag is not { } tag || entry.Metadata.Tags.Contains(tag, StringComparer.Ordinal)));

    /// <summary>The searchable values in field order. Exclusion contexts are not searchable.</summary>
    public static IEnumerable<(string Field, string Value)> Values(CraftMetadata metadata)
    {
        yield return ("name", metadata.Name);
        yield return ("description", metadata.Description);
        foreach (var context in metadata.ApplicabilityContexts)
        {
            yield return ("applicability_contexts", context);
        }

        foreach (var tag in metadata.Tags)
        {
            yield return ("tags", tag);
        }
    }

    /// <summary>Matches one entry. Returns <see langword="null"/> when no value matches.</summary>
    public static Scored? Match(Prepared? query, CraftListEntry entry)
    {
        if (query is null)
        {
            return new Scored(new CraftSearchHit(entry, [], matchesTruncated: false), 0, false, 0);
        }

        var matches = new List<CraftMetadataMatch>();
        var truncated = false;
        var all = new HashSet<string>(StringComparer.Ordinal);
        var nameOrTags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (field, value) in Values(entry.Metadata))
        {
            var applied = query.Apply(value);
            var tokens = Tokenize(applied);
            all.UnionWith(tokens);
            if (field is "name" or "tags")
            {
                nameOrTags.UnionWith(tokens);
            }

            var at = FirstMatch(applied, query.Terms, out var length);
            if (at < 0)
            {
                continue;
            }

            if (matches.Count == MaxMatches)
            {
                truncated = true;
                continue;
            }

            matches.Add(new CraftMetadataMatch(field, Clip(value, applied, at, length)));
        }

        if (matches.Count == 0)
        {
            return null;
        }

        var exact = string.Equals(query.Apply(entry.Metadata.Name), query.Text, StringComparison.Ordinal);
        return new Scored(
            new CraftSearchHit(entry, matches, truncated),
            query.Tokens.Count(all.Contains),
            exact,
            query.Tokens.Count(nameOrTags.Contains));
    }

    /// <summary>Orders hits by the ranking keys. Browsing uses only "active first" and the canonical URI.</summary>
    public static int Compare(Scored a, Scored b, bool browse)
    {
        var result = a.Hit.Craft.Deprecated.CompareTo(b.Hit.Craft.Deprecated);
        if (result == 0 && !browse)
        {
            result = b.Overlap.CompareTo(a.Overlap);
            result = result != 0 ? result : b.ExactName.CompareTo(a.ExactName);
            result = result != 0 ? result : b.NameOrTagOverlap.CompareTo(a.NameOrTagOverlap);
        }

        return result != 0 ? result : CompareCodePoints(a.Hit.Craft.Uri.Value, b.Hit.Craft.Uri.Value);
    }

    /// <summary>Maximal runs of Unicode letters and numbers, distinct.</summary>
    public static HashSet<string> Tokenize(string text)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        var start = -1;
        var i = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            var word = category <= UnicodeCategory.OtherLetter || category is >= UnicodeCategory.DecimalDigitNumber and <= UnicodeCategory.OtherNumber;
            if (word && start < 0)
            {
                start = i;
            }
            else if (!word && start >= 0)
            {
                tokens.Add(text[start..i]);
                start = -1;
            }

            i += rune.Utf16SequenceLength;
        }

        if (start >= 0)
        {
            tokens.Add(text[start..]);
        }

        return tokens;
    }

    /// <summary>Compares by Unicode code point order (ordinal UTF-16 order differs above U+D7FF).</summary>
    public static int CompareCodePoints(string a, string b)
    {
        var x = a.EnumerateRunes();
        var y = b.EnumerateRunes();
        while (true)
        {
            var hasX = x.MoveNext();
            var hasY = y.MoveNext();
            if (!hasX || !hasY)
            {
                return hasX.CompareTo(hasY);
            }

            var result = x.Current.Value.CompareTo(y.Current.Value);
            if (result != 0)
            {
                return result;
            }
        }
    }

    private static List<string> SplitWhitespace(string text)
    {
        var terms = new List<string>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var space = i == text.Length || char.IsWhiteSpace(text[i]);
            if (!space && start < 0)
            {
                start = i;
            }
            else if (space && start >= 0)
            {
                terms.Add(text[start..i]);
                start = -1;
            }
        }

        return terms;
    }

    private static int FirstMatch(string value, IReadOnlyList<string> terms, out int length)
    {
        var best = -1;
        length = 0;
        foreach (var term in terms)
        {
            var at = value.IndexOf(term, StringComparison.Ordinal);
            if (at >= 0 && (best < 0 || at < best))
            {
                best = at;
                length = term.Length;
            }
        }

        return best;
    }

    // The evidence is the original value. A value longer than the bound is clipped to a window that keeps a match;
    // folding can change lengths, so the window is taken from the folded text only when lengths agree.
    private static string Clip(string value, string applied, int at, int length)
    {
        if (value.Length <= MaxMatchText)
        {
            return value;
        }

        var source = value.Length == applied.Length ? value : applied;
        var start = Math.Max(0, Math.Min(at - ((MaxMatchText - length) / 2), source.Length - MaxMatchText));
        if (start > 0 && char.IsLowSurrogate(source[start]))
        {
            start--;
        }

        var end = Math.Min(source.Length, start + MaxMatchText);
        if (end < source.Length && char.IsHighSurrogate(source[end - 1]))
        {
            end--;
        }

        return source[start..end];
    }

    private static int CodePoints(string text)
    {
        var count = 0;
        foreach (var _ in text.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    private static CraftStoreException Invalid(string message, string parameter) =>
        new(CraftStoreErrorCode.InvalidParameter, message, parameter);
}
