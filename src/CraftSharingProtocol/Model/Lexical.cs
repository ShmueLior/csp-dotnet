using System.Text.RegularExpressions;

namespace CraftSharingProtocol.Model;

/// <summary>
/// Lexical checks for string values defined by the CSP schemas. Lengths count Unicode code points, as JSON Schema does.
/// </summary>
internal static partial class Lexical
{
    /// <summary>Number of Unicode code points, or -1 when the string has an unpaired surrogate.</summary>
    public static int CodePointLength(string value)
    {
        var count = 0;
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(value[i]))
            {
                return -1;
            }

            count++;
        }

        return count;
    }

    /// <summary>A string of <paramref name="min"/> to <paramref name="max"/> code points without unpaired surrogates.</summary>
    public static bool HasLength(string value, int min, int max)
    {
        var length = CodePointLength(value);
        return length >= min && length <= max;
    }

    /// <summary><c>common.schema.json#/$defs/UserUri</c>: <c>host/username</c> without white space or controls.</summary>
    public static bool IsUserUri(string value)
    {
        var slash = value.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == value.Length - 1 || value.IndexOf('/', slash + 1) >= 0)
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

        return true;
    }

    /// <summary><c>tags.schema.json#/$defs/Tag</c>: 1 to 50 code points, no controls, no surrounding white space.</summary>
    public static bool IsTag(string value)
    {
        if (!HasLength(value, 1, 50))
        {
            return false;
        }

        var runes = value.EnumerateRunes().ToList();
        for (var i = 0; i < runes.Count; i++)
        {
            var c = runes[i].Value;
            if (c <= 0x1f || c is (>= 0x7f and <= 0x9f) or 0x2028 or 0x2029)
            {
                return false;
            }

            var edge = i == 0 || i == runes.Count - 1;
            if (edge && (c == 0x20 || (c <= 0xffff && IsUnicodeSpace((char)c))))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The values are unique under ordinal comparison.</summary>
    public static bool AreUnique(IReadOnlyList<string> values) => values.Distinct(StringComparer.Ordinal).Count() == values.Count;

    /// <summary><c>craft-name</c> (data-model 2.4).</summary>
    public static bool IsCraftName(string value) => CraftNameRegex().IsMatch(value);

    /// <summary><c>craft_metadata.schema.json#/properties/description</c>: one line of 1 to 1024 code points.</summary>
    public static bool IsDescription(string value)
    {
        if (!HasLength(value, 1, 1024))
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is '\n' or '\v' or '\f' or '\r' or (char)0x1c or (char)0x1d or (char)0x1e or (char)0x85 or (char)0x2028 or (char)0x2029)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary><c>extension-key</c> (data-model 2.4).</summary>
    public static bool IsExtensionKey(string value) => ExtensionKeyRegex().IsMatch(value);

    /// <summary><c>integrity_manifest.schema.json#/$defs/FileEntry/properties/sha256</c>: 64 lowercase hex digits.</summary>
    public static bool IsSha256Hex(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigitLower);

    /// <summary><c>integrity_manifest.schema.json#/$defs/MediaType</c>.</summary>
    public static bool IsMediaType(string value) => MediaTypeRegex().IsMatch(value);

    /// <summary><c>store_metadata.schema.json#/$defs/Curator/properties/url</c>: an absolute <c>https://</c> URI on one line.</summary>
    public static bool IsCuratorUrl(string value)
    {
        const string Https = "https://";
        if (!value.StartsWith(Https, StringComparison.Ordinal) || value.Length == Https.Length)
        {
            return false;
        }

        // [^/\s]+ right after the scheme; the ECMAScript "." in the pattern stops at line terminators.
        var first = value[Https.Length];
        if (first == '/' || IsEcmaWhiteSpace(first))
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is '\n' or '\r' or (char)0x2028 or (char)0x2029)
            {
                return false;
            }
        }

        return Uri.TryCreate(value, UriKind.Absolute, out _);
    }

    /// <summary>
    /// The structural part of <c>integrity_manifest.schema.json#/$defs/FilePath</c>. NFC, byte limits, case-fold
    /// uniqueness and reserved paths are semantic checks outside this method.
    /// </summary>
    public static bool IsFilePath(string value)
    {
        if (!HasLength(value, 1, 1024))
        {
            return false;
        }

        foreach (var segment in value.Split('/'))
        {
            if (!HasLength(segment, 1, 255) || segment[0] == '.' || segment[^1] is '.' or ' ' || IsReservedDeviceName(segment))
            {
                return false;
            }

            foreach (var c in segment)
            {
                if (c is '\\' or '<' or '>' or ':' or '"' or '|' or '?' or '*' || IsForbiddenPathChar(c))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // C0 and C1 controls, DEL, and invisible direction and format controls.
    private static bool IsForbiddenPathChar(char c) =>
        c <= 0x1f || c is (>= (char)0x7f and <= (char)0x9f) or (char)0x061c or (>= (char)0x200b and <= (char)0x200f)
            or (>= (char)0x2028 and <= (char)0x202e) or (char)0x2060 or (>= (char)0x2066 and <= (char)0x2069) or (char)0xfeff;

    private static bool IsReservedDeviceName(string segment)
    {
        var stem = segment.Split('.')[0].TrimEnd(' ');
        if (stem.Length == 3)
        {
            return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
                || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase);
        }

        return stem.Length == 4
            && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            && stem[3] is (>= '1' and <= '9') or (char)0xb9 or (char)0xb2 or (char)0xb3;
    }

    // Unicode space separators outside ASCII that the schemas forbid: NEL, NBSP, OGHAM SPACE MARK, EN QUAD to
    // HAIR SPACE, LINE and PARAGRAPH SEPARATOR, NARROW NBSP, MEDIUM MATHEMATICAL SPACE and IDEOGRAPHIC SPACE.
    private static bool IsUnicodeSpace(char c) =>
        c is (char)0x85 or (char)0xa0 or (char)0x1680 or (>= (char)0x2000 and <= (char)0x200a) or (char)0x2028 or (char)0x2029
            or (char)0x202f or (char)0x205f or (char)0x3000;

    private static bool IsEcmaWhiteSpace(char c) =>
        c is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or (char)0xfeff || (c != 0x85 && IsUnicodeSpace(c));

    [GeneratedRegex(@"\A[a-z][a-z0-9]*(-[a-z0-9]+)*(__[a-z][a-z0-9]*(-[a-z0-9]+)*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex CraftNameRegex();

    [GeneratedRegex(@"\A(?=[^/]{1,253}/)(?=[^/]+/[^/]{1,63}\z)[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)*/[A-Za-z0-9](?:[-A-Za-z0-9_.]*[A-Za-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionKeyRegex();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]{0,126}/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]{0,126}\z", RegexOptions.CultureInvariant)]
    private static partial Regex MediaTypeRegex();
}
