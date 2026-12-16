using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace CraftSharingProtocol.Json;

/// <summary>
/// Strict JSON reader for CSP documents such as manifests and indices.
/// </summary>
/// <remarks>
/// The input must be UTF-8 without a byte order mark, have an object root, nest at most
/// <see cref="MaxDepth"/> levels and use each member name once per object. Numbers are kept
/// as their raw JSON text so <see cref="CanonicalJson"/> controls the conversion to binary64.
/// String escapes for unpaired surrogates are kept as is; <see cref="CanonicalJson"/> rejects them.
/// </remarks>
public static class StrictJson
{
    /// <summary>The byte limit for a craft manifest.</summary>
    public const int ManifestMaxBytes = 65_536;

    /// <summary>The maximum nesting depth of arrays and objects.</summary>
    public const int MaxDepth = 64;

    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Parses <paramref name="utf8"/> as a JSON object.
    /// </summary>
    /// <param name="utf8">The document bytes.</param>
    /// <param name="maxBytes">The byte limit, checked before parsing.</param>
    /// <returns>The parsed object.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is negative.</exception>
    /// <exception cref="JsonException">The bytes are not a strict JSON object within the limits.</exception>
    public static JsonObject ParseObject(ReadOnlySpan<byte> utf8, int maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);

        if (utf8.Length > maxBytes)
        {
            throw new JsonException($"The document is {utf8.Length} bytes, over the limit of {maxBytes}.");
        }

        if (utf8.StartsWith("﻿"u8))
        {
            throw new JsonException("The document starts with a UTF-8 byte order mark.");
        }

        if (!Utf8.IsValid(utf8))
        {
            throw new JsonException("The document is not valid UTF-8.");
        }

        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions
        {
            MaxDepth = MaxDepth,
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
        });

        if (!reader.Read())
        {
            throw new JsonException("The document is empty.");
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("The document root must be a JSON object.");
        }

        var root = ReadObject(ref reader);

        if (reader.Read())
        {
            throw new JsonException("Unexpected data after the root object.");
        }

        return root;
    }

    private static JsonObject ReadObject(ref Utf8JsonReader reader)
    {
        var result = new JsonObject();
        var names = new HashSet<string>(StringComparer.Ordinal);

        while (Next(ref reader) != JsonTokenType.EndObject)
        {
            var name = ReadString(ref reader);
            if (!names.Add(name))
            {
                throw new JsonException($"Duplicate member name '{name}'.");
            }

            Next(ref reader);
            result.Add(name, ReadValue(ref reader));
        }

        return result;
    }

    private static JsonArray ReadArray(ref Utf8JsonReader reader)
    {
        var result = new JsonArray();
        while (Next(ref reader) != JsonTokenType.EndArray)
        {
            result.Add(ReadValue(ref reader));
        }

        return result;
    }

    private static JsonNode? ReadValue(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.StartObject => ReadObject(ref reader),
        JsonTokenType.StartArray => ReadArray(ref reader),
        JsonTokenType.String => JsonValue.Create(ReadString(ref reader)),
        JsonTokenType.Number => JsonNode.Parse(reader.ValueSpan),
        JsonTokenType.True => JsonValue.Create(true),
        JsonTokenType.False => JsonValue.Create(false),
        JsonTokenType.Null => null,
        _ => throw new JsonException($"Unexpected token {reader.TokenType}."),
    };

    private static JsonTokenType Next(ref Utf8JsonReader reader)
    {
        if (!reader.Read())
        {
            throw new JsonException("Unexpected end of the document.");
        }

        return reader.TokenType;
    }

    // Utf8JsonReader.GetString rejects escaped unpaired surrogates, so escapes are decoded here.
    // The whole input is valid UTF-8 at this point and the reader has checked the escape syntax.
    private static string ReadString(ref Utf8JsonReader reader)
    {
        var span = reader.ValueSpan;
        if (!reader.ValueIsEscaped)
        {
            return _strictUtf8.GetString(span);
        }

        var builder = new StringBuilder(span.Length);
        var start = 0;
        var i = 0;
        while (i < span.Length)
        {
            if (span[i] != (byte)'\\')
            {
                i++;
                continue;
            }

            builder.Append(_strictUtf8.GetString(span[start..i]));
            var escape = (char)span[i + 1];
            if (escape == 'u')
            {
                var code = 0;
                for (var j = i + 2; j < i + 6; j++)
                {
                    code = (code << 4) | HexValue(span[j]);
                }

                builder.Append((char)code);
                i += 6;
            }
            else
            {
                builder.Append(escape switch
                {
                    'b' => '\b',
                    'f' => '\f',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => escape, // '"', '\\' and '/'
                });
                i += 2;
            }

            start = i;
        }

        builder.Append(_strictUtf8.GetString(span[start..]));
        return builder.ToString();
    }

    private static int HexValue(byte b) => b switch
    {
        >= (byte)'0' and <= (byte)'9' => b - '0',
        >= (byte)'a' and <= (byte)'f' => b - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => b - 'A' + 10,
        _ => throw new JsonException("Invalid \\u escape."),
    };
}
