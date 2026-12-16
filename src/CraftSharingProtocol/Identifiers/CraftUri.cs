using System.Diagnostics.CodeAnalysis;

namespace CraftSharingProtocol.Identifiers;

/// <summary>
/// The address of a Craft: <c>store_uri "#" craft_id [ "@" revision-digest ]</c> (data-model 2.2).
/// </summary>
/// <remarks>
/// A pinned CraftUri carries a revision digest and selects one exact revision. The StoreUri part is
/// normalized on parse, so two CraftUris are equal when their canonical StoreUris, Craft IDs and digests match.
/// </remarks>
public readonly record struct CraftUri
{
    private CraftUri(StoreUri store, CraftId id, RevisionDigest? revision)
    {
        Store = store;
        Id = id;
        Revision = revision;
    }

    /// <summary>The normalized StoreUri.</summary>
    public StoreUri Store { get; }

    /// <summary>The Craft ID.</summary>
    public CraftId Id { get; }

    /// <summary>The revision digest of a pinned CraftUri, otherwise <see langword="null"/>.</summary>
    public RevisionDigest? Revision { get; }

    /// <summary><see langword="true"/> when the CraftUri carries a revision digest.</summary>
    public bool IsPinned => Revision.HasValue;

    /// <summary>The normalized URI text. Empty for <see langword="default"/>.</summary>
    public string Value => Store.Value.Length == 0
        ? string.Empty
        : Revision is { } revision ? $"{Store}#{Id}@{revision}" : $"{Store}#{Id}";

    /// <summary>Returns this CraftUri pinned to <paramref name="revision"/>, replacing any existing digest.</summary>
    /// <param name="revision">The revision digest.</param>
    /// <returns>The pinned CraftUri.</returns>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is <see langword="default"/>.</exception>
    public CraftUri Pin(RevisionDigest revision)
    {
        if (revision.Value.Length == 0)
        {
            throw new ArgumentException("The revision digest is empty.", nameof(revision));
        }

        return new CraftUri(Store, Id, revision);
    }

    /// <summary>Parses a CraftUri and normalizes its StoreUri.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The CraftUri.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not a valid CraftUri.</exception>
    public static CraftUri Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var result)
            ? result
            : throw new FormatException($"'{value}' is not a valid CraftUri.");
    }

    /// <summary>Tries to parse a CraftUri and normalize its StoreUri.</summary>
    /// <param name="value">The text.</param>
    /// <param name="result">The CraftUri, or <see langword="default"/> on failure.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid CraftUri.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out CraftUri result)
    {
        result = default;
        var hash = value?.IndexOf('#', StringComparison.Ordinal) ?? -1;
        if (value is null || hash < 0 || !StoreUri.TryParse(value[..hash], out var store))
        {
            return false;
        }

        var fragment = value[(hash + 1)..];
        var at = fragment.IndexOf('@', StringComparison.Ordinal);
        RevisionDigest? revision = null;
        if (at >= 0)
        {
            if (!RevisionDigest.TryParse(fragment[(at + 1)..], out var digest))
            {
                return false;
            }

            revision = digest;
            fragment = fragment[..at];
        }

        if (!CraftId.TryParse(fragment, out var id))
        {
            return false;
        }

        result = new CraftUri(store, id, revision);
        return true;
    }

    /// <summary>Returns <see cref="Value"/>.</summary>
    /// <returns>The normalized URI text.</returns>
    public override string ToString() => Value;
}
