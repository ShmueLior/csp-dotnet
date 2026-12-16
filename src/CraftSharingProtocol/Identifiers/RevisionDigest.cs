using System.Diagnostics.CodeAnalysis;

namespace CraftSharingProtocol.Identifiers;

/// <summary>
/// A SHA-256 digest in the form <c>sha256:</c> followed by 64 lowercase hex digits.
/// </summary>
/// <remarks>
/// Used for Craft revision digests (<c>revision-digest</c> in data-model 2.2) and other CSP digests
/// with the same lexical form, such as the store metadata digest.
/// </remarks>
public readonly record struct RevisionDigest
{
    /// <summary>The algorithm prefix, <c>sha256:</c>.</summary>
    public const string Prefix = "sha256:";

    private const int HexLength = 64;

    private readonly string? _value;

    private RevisionDigest(string value) => _value = value;

    /// <summary>The digest text, for example <c>sha256:0123...</c>. Empty for <see langword="default"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>The 64 lowercase hex digits without the prefix. Empty for <see langword="default"/>.</summary>
    public string Hex => _value is null ? string.Empty : _value[Prefix.Length..];

    /// <summary>Parses a digest.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The digest.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not <c>sha256:</c> followed by 64 lowercase hex digits.</exception>
    public static RevisionDigest Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var result)
            ? result
            : throw new FormatException("A digest must be 'sha256:' followed by 64 lowercase hex digits.");
    }

    /// <summary>Tries to parse a digest.</summary>
    /// <param name="value">The text.</param>
    /// <param name="result">The digest, or <see langword="default"/> on failure.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid digest.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out RevisionDigest result)
    {
        result = default;
        if (value is null || value.Length != Prefix.Length + HexLength || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var c in value.AsSpan(Prefix.Length))
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                return false;
            }
        }

        result = new RevisionDigest(value);
        return true;
    }

    /// <summary>Creates a digest from a 32-byte SHA-256 hash.</summary>
    internal static RevisionDigest FromSha256(ReadOnlySpan<byte> hash)
    {
        if (hash.Length != 32)
        {
            throw new ArgumentException("A SHA-256 hash is 32 bytes.", nameof(hash));
        }

        return new RevisionDigest(Prefix + Convert.ToHexString(hash).ToLowerInvariant());
    }

    /// <summary>Returns <see cref="Value"/>.</summary>
    /// <returns>The digest text.</returns>
    public override string ToString() => Value;
}
