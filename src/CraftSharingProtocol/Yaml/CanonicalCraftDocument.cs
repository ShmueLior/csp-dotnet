using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Yaml;

/// <summary>
/// Writes the canonical <c>CRAFT.md</c> bytes of a published revision (data-model 7.3).
/// </summary>
public static class CanonicalCraftDocument
{
    private const int MaxSimpleKeyBytes = 1_024;
    private const double MaxExactInteger = 9_007_199_254_740_991; // 2^53 - 1

    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Encodes craft metadata and a Markdown body as canonical <c>CRAFT.md</c> bytes.
    /// </summary>
    /// <remarks>
    /// The frontmatter is a block mapping with keys sorted recursively in RFC 8785 order and two spaces
    /// per level. Strings are RFC 8785 string literals that also escape U+007F to U+009F, U+2028, U+2029,
    /// U+FEFF, U+FFFE and U+FFFF. Numbers use RFC 8785 text, with <c>.0</c> added where YAML would
    /// otherwise read an integer outside the exact binary64 range or an exponent without a decimal point.
    /// </remarks>
    /// <param name="metadata">The craft metadata in the JSON data model.</param>
    /// <param name="body">The exact Markdown body.</param>
    /// <returns>The UTF-8 bytes of the document, without a byte order mark.</returns>
    /// <exception cref="ArgumentException">
    /// A string is not valid UTF-16, a number is not finite, or an integer beyond 2^53 - 1 is not exactly
    /// representable as binary64.
    /// </exception>
    public static byte[] Encode(JsonObject metadata, string body)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(body);

        var builder = new StringBuilder("---\n");
        WriteMapping(builder, metadata, 0);
        builder.Append("---\n").Append(body);
        try
        {
            return s_strictUtf8.GetBytes(builder.ToString());
        }
        catch (EncoderFallbackException ex)
        {
            throw new ArgumentException("The Markdown body is not valid UTF-16.", nameof(body), ex);
        }
    }

    private static void WriteMapping(StringBuilder builder, JsonObject mapping, int level)
    {
        List<KeyValuePair<string, JsonNode?>> members = [.. mapping];
        members.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
        foreach (var (name, value) in members)
        {
            var key = EncodeKey(name);
            Indent(builder, level);
            if (Encoding.UTF8.GetByteCount(key) > MaxSimpleKeyBytes)
            {
                builder.Append("? ").Append(key).Append('\n');
                Indent(builder, level);
                builder.Append(':');
            }
            else
            {
                builder.Append(key).Append(':');
            }

            WriteEntryValue(builder, value, level);
        }
    }

    private static void WriteSequence(StringBuilder builder, JsonArray sequence, int level)
    {
        foreach (var item in sequence)
        {
            Indent(builder, level);
            builder.Append('-');
            WriteEntryValue(builder, item, level);
        }
    }

    private static void WriteEntryValue(StringBuilder builder, JsonNode? value, int level)
    {
        switch (value)
        {
            case JsonObject { Count: > 0 } mapping:
                builder.Append('\n');
                WriteMapping(builder, mapping, level + 1);
                break;
            case JsonArray { Count: > 0 } sequence:
                builder.Append('\n');
                WriteSequence(builder, sequence, level + 1);
                break;
            default:
                builder.Append(' ').Append(EncodeScalar(value)).Append('\n');
                break;
        }
    }

    private static string EncodeScalar(JsonNode? value) => value switch
    {
        null => "null",
        JsonObject => "{}",
        JsonArray => "[]",
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => EscapeExtra(Canonical(v)),
            JsonValueKind.Number => EncodeNumber(Canonical(v)),
            _ => Canonical(v),
        },
        _ => throw new ArgumentException($"Unsupported JSON node {value.GetType().Name}.", nameof(value)),
    };

    private static string EncodeNumber(string text)
    {
        var e = text.IndexOf('e', StringComparison.Ordinal);
        if (e >= 0)
        {
            return text.AsSpan(0, e).Contains('.') ? text : text.Insert(e, ".0");
        }

        if (!text.Contains('.', StringComparison.Ordinal)
            && Math.Abs(double.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)) > MaxExactInteger)
        {
            return text + ".0";
        }

        return text;
    }

    private static string EncodeKey(string name) =>
        IsPlainKey(name) ? name : EscapeExtra(Canonical(JsonValue.Create(name)));

    private static bool IsPlainKey(string name)
    {
        if (name.Length == 0 || name[0] is < 'a' or > 'z')
        {
            return false;
        }

        foreach (var c in name)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '.' or '-'))
            {
                return false;
            }
        }

        return name is not ("false" or "true" or "null" or "y" or "n" or "yes" or "no" or "on" or "off");
    }

    private static string Canonical(JsonNode value) => Encoding.UTF8.GetString(CanonicalJson.Serialize(value));

    // RFC 8785 leaves these characters raw; the CRAFT.md encoding escapes them too.
    private static string EscapeExtra(string literal)
    {
        StringBuilder? builder = null;
        for (var i = 0; i < literal.Length; i++)
        {
            var c = literal[i];
            if (c is (>= '\u007F' and <= '\u009F') or '\u2028' or '\u2029' or '\uFEFF' or '\uFFFE' or '\uFFFF')
            {
                builder ??= new StringBuilder(literal, 0, i, literal.Length + 16);
                builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            }
            else
            {
                builder?.Append(c);
            }
        }

        return builder?.ToString() ?? literal;
    }

    private static void Indent(StringBuilder builder, int level) => builder.Append(' ', 2 * level);
}
