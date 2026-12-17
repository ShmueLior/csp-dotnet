using System.Diagnostics.CodeAnalysis;

namespace CraftSharingProtocol.Identifiers;

/// <summary>
/// An identity claim of the form <c>host/username</c>, for example <c>example.com/alice</c> (data-model 2.3).
/// </summary>
/// <remarks>
/// A UserUri is not proof of authorship. Both parts are non-empty and contain no <c>/</c>, no ASCII control or
/// space and no Unicode space separator. The text is kept as given: no case folding or other normalization.
/// </remarks>
public readonly record struct UserUri
{
    private readonly string? _value;

    private UserUri(string value, int slash)
    {
        _value = value;
        Slash = slash;
    }

    /// <summary>The UserUri text. Empty for <see langword="default"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>The part before the slash. Empty for <see langword="default"/>.</summary>
    public string Host => _value is null ? string.Empty : _value[..Slash];

    /// <summary>The part after the slash. Empty for <see langword="default"/>.</summary>
    public string UserName => _value is null ? string.Empty : _value[(Slash + 1)..];

    private int Slash { get; }

    /// <summary>Parses a UserUri.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The UserUri.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not a valid UserUri.</exception>
    public static UserUri Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var result)
            ? result
            : throw new FormatException($"'{value}' is not a valid UserUri.");
    }

    /// <summary>Tries to parse a UserUri.</summary>
    /// <param name="value">The text.</param>
    /// <param name="result">The UserUri, or <see langword="default"/> on failure.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid UserUri.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out UserUri result)
    {
        result = default;
        var slash = value?.IndexOf('/', StringComparison.Ordinal) ?? -1;
        if (value is null || slash <= 0 || slash == value.Length - 1 || value.IndexOf('/', slash + 1) >= 0)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c <= 0x20 || c == 0x7f || IsUnicodeSpace(c))
            {
                return false;
            }
        }

        result = new UserUri(value, slash);
        return true;
    }

    /// <summary>Returns <see cref="Value"/>.</summary>
    /// <returns>The UserUri text.</returns>
    public override string ToString() => Value;

    // NEL, NBSP, OGHAM SPACE MARK, EN QUAD to HAIR SPACE, LINE and PARAGRAPH SEPARATOR, NARROW NBSP,
    // MEDIUM MATHEMATICAL SPACE and IDEOGRAPHIC SPACE, as listed in common.schema.json#/$defs/UserUri.
    private static bool IsUnicodeSpace(char c) =>
        c is (char)0x85 or (char)0xa0 or (char)0x1680 or (>= (char)0x2000 and <= (char)0x200a) or (char)0x2028 or (char)0x2029
            or (char)0x202f or (char)0x205f or (char)0x3000;
}
