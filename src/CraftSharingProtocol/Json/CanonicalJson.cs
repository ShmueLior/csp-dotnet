using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Json;

/// <summary>
/// RFC 8785 JSON Canonicalization Scheme (JCS) serializer.
/// </summary>
public static class CanonicalJson
{
    private const double MaxExactInteger = 9_007_199_254_740_991; // 2^53 - 1

    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Serializes <paramref name="value"/> to its RFC 8785 canonical UTF-8 bytes.
    /// </summary>
    /// <param name="value">The value. A <see langword="null"/> node is JSON <c>null</c>.</param>
    /// <returns>The canonical bytes.</returns>
    /// <exception cref="ArgumentException">
    /// The value contains an unpaired surrogate, a non-finite number, an integer beyond
    /// 2^53 - 1 that binary64 cannot represent exactly, or a value that is not JSON.
    /// </exception>
    public static byte[] Serialize(JsonNode? value)
    {
        var builder = new StringBuilder();
        Write(builder, value);
        return _strictUtf8.GetBytes(builder.ToString());
    }

    /// <summary>
    /// Computes the SHA-256 digest of the canonical bytes of <paramref name="value"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The digest, <c>sha256:</c> followed by 64 lowercase hex digits.</returns>
    /// <exception cref="ArgumentException">The value cannot be canonicalized; see <see cref="Serialize"/>.</exception>
    public static RevisionDigest Sha256Digest(JsonNode? value) =>
        RevisionDigest.FromSha256(SHA256.HashData(Serialize(value)));

    /// <summary>
    /// Formats <paramref name="value"/> with the ECMAScript <c>Number::toString</c> layout used by RFC 8785.
    /// </summary>
    /// <param name="value">A finite number.</param>
    /// <returns>The canonical number text.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is NaN or infinite.</exception>
    internal static string FormatNumber(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentException("NaN and Infinity are not JSON numbers.", nameof(value));
        }

        if (value == 0)
        {
            return "0"; // also -0
        }

        var sign = value < 0 ? "-" : string.Empty;

        // .NET Core 3.0 and later give the shortest round-trip digits.
        var text = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        var exponent = 0;
        var e = text.IndexOf('E', StringComparison.Ordinal);
        if (e >= 0)
        {
            exponent = int.Parse(text.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            text = text[..e];
        }

        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var point = dot >= 0 ? dot : text.Length;
        var digits = dot >= 0 ? text.Remove(dot, 1) : text;
        var leading = digits.Length - digits.TrimStart('0').Length;
        digits = digits.Trim('0');
        point -= leading;

        // ECMAScript: value = 0.digits * 10^n, with k digits.
        var k = digits.Length;
        var n = point + exponent;

        string body;
        if (k <= n && n <= 21)
        {
            body = digits + new string('0', n - k);
        }
        else if (0 < n && n <= 21)
        {
            body = digits[..n] + "." + digits[n..];
        }
        else if (-6 < n && n <= 0)
        {
            body = "0." + new string('0', -n) + digits;
        }
        else
        {
            var exp = n - 1;
            var mantissa = k == 1 ? digits : digits[..1] + "." + digits[1..];
            body = mantissa + (exp < 0 ? "e-" : "e+") + Math.Abs(exp).ToString(CultureInfo.InvariantCulture);
        }

        return sign + body;
    }

    private static void Write(StringBuilder builder, JsonNode? node)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;
            case JsonObject obj:
                WriteObject(builder, obj);
                break;
            case JsonArray array:
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    Write(builder, array[i]);
                }

                builder.Append(']');
                break;
            case JsonValue value:
                WriteValue(builder, value);
                break;
            default:
                throw new ArgumentException($"Unsupported JSON node {node.GetType().Name}.", nameof(node));
        }
    }

    private static void WriteObject(StringBuilder builder, JsonObject obj)
    {
        List<KeyValuePair<string, JsonNode?>> members;
        try
        {
            members = [.. obj];
        }
        catch (InvalidOperationException ex)
        {
            throw new ArgumentException("A member name is not valid UTF-16.", ex);
        }

        members.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));

        builder.Append('{');
        for (var i = 0; i < members.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            WriteString(builder, members[i].Key);
            builder.Append(':');
            Write(builder, members[i].Value);
        }

        builder.Append('}');
    }

    private static void WriteValue(StringBuilder builder, JsonValue value)
    {
        switch (value.GetValueKind())
        {
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            case JsonValueKind.Null:
                builder.Append("null");
                break;
            case JsonValueKind.String:
                string text;
                try
                {
                    text = value.GetValue<string>();
                }
                catch (InvalidOperationException ex)
                {
                    throw new ArgumentException("A string is not valid UTF-16.", ex);
                }

                WriteString(builder, text);
                break;
            case JsonValueKind.Number:
                builder.Append(FormatNumber(ToDouble(value)));
                break;
            default:
                throw new ArgumentException($"Unsupported JSON value kind {value.GetValueKind()}.", nameof(value));
        }
    }

    private static double ToDouble(JsonValue value)
    {
        // Raw text first: values from StrictJson are JsonElement-backed and keep the exact digits.
        string raw;
        if (value.TryGetValue<JsonElement>(out var element))
        {
            raw = element.GetRawText();
        }
        else if (value.TryGetValue<double>(out var number))
        {
            return number;
        }
        else
        {
            try
            {
                raw = value.ToJsonString();
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException("NaN and Infinity are not JSON numbers.", ex);
            }
        }

        return ParseNumber(raw);
    }

    private static double ParseNumber(string raw)
    {
        // .NET Core 3.0 and later parse with correct IEEE rounding and return Infinity on overflow.
        var number = double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(number))
        {
            throw new ArgumentException($"The number {raw} is outside the binary64 range.");
        }

        var isInteger = raw.AsSpan().IndexOfAny('.', 'e', 'E') < 0;
        if (isInteger && Math.Abs(number) > MaxExactInteger
            && BigInteger.Parse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) != new BigInteger(number))
        {
            throw new ArgumentException($"The integer {raw} is not exactly representable as binary64.");
        }

        return number;
    }

    private static void WriteString(StringBuilder builder, string text)
    {
        builder.Append('"');
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case < ' ':
                    builder.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                    break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        builder.Append(c).Append(text[++i]);
                    }
                    else if (char.IsSurrogate(c))
                    {
                        throw new ArgumentException($"Unpaired surrogate U+{(int)c:X4} at index {i}.");
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
    }
}
