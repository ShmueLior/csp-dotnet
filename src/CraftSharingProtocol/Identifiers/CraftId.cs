using System.Diagnostics.CodeAnalysis;

namespace CraftSharingProtocol.Identifiers;

/// <summary>
/// A stable Craft identifier: a TypeID 0.3.0 with prefix <c>craft</c> whose suffix encodes a UUIDv4,
/// for example <c>craft_4z3gq4mysx9j79mr9dby5grfgq</c> (data-model 2.4).
/// </summary>
public readonly record struct CraftId
{
    /// <summary>The TypeID prefix including the separator, <c>craft_</c>.</summary>
    public const string Prefix = "craft_";

    private const int SuffixLength = 26;
    private const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    private readonly string? _value;

    private CraftId(string value) => _value = value;

    /// <summary>The identifier text. Empty for <see langword="default"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>Parses a Craft ID.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The Craft ID.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not a <c>craft</c> TypeID with a UUIDv4 suffix.</exception>
    public static CraftId Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var result)
            ? result
            : throw new FormatException("A Craft ID must be a TypeID with prefix 'craft' and a UUIDv4 suffix.");
    }

    /// <summary>Tries to parse a Craft ID.</summary>
    /// <param name="value">The text.</param>
    /// <param name="result">The Craft ID, or <see langword="default"/> on failure.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid Craft ID.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out CraftId result)
    {
        result = default;
        if (value is null || value.Length != Prefix.Length + SuffixLength || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        // TypeID: 26 Crockford base32 characters encode 130 bits; the first character carries
        // the top 3 bits, so it must be 0-7 for the value to fit in 128 bits.
        UInt128 uuid = 0;
        var suffix = value.AsSpan(Prefix.Length);
        for (var i = 0; i < suffix.Length; i++)
        {
            var digit = Alphabet.IndexOf(suffix[i], StringComparison.Ordinal);
            if (digit < 0 || (i == 0 && digit > 7))
            {
                return false;
            }

            uuid = (uuid << 5) | (uint)digit;
        }

        // RFC 9562: version 4 in bits 48-51 and variant 0b10 in bits 64-65, counted from the most significant bit.
        var version = (uint)(uuid >> 76) & 0xF;
        var variant = (uint)(uuid >> 62) & 0x3;
        if (version != 4 || variant != 2)
        {
            return false;
        }

        result = new CraftId(value);
        return true;
    }

    /// <summary>Returns <see cref="Value"/>.</summary>
    /// <returns>The identifier text.</returns>
    public override string ToString() => Value;
}
