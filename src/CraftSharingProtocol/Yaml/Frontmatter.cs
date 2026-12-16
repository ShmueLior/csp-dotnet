using System.Text;
using System.Text.Json.Nodes;
using YamlDotNet.Core;

namespace CraftSharingProtocol.Yaml;

/// <summary>
/// Reads the YAML frontmatter of a <c>CRAFT.md</c> document.
/// </summary>
public static class Frontmatter
{
    /// <summary>
    /// The largest frontmatter, in bytes and excluding its delimiter lines, that a <c>CRAFT.md</c> document may hold.
    /// </summary>
    public const int MaxBytes = 65_536;

    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Splits a <c>CRAFT.md</c> document into its frontmatter and its Markdown body.
    /// </summary>
    /// <param name="document">The exact bytes of the document.</param>
    /// <returns>The frontmatter bytes between the delimiter lines and the exact remaining body bytes.</returns>
    /// <exception cref="FormatException">
    /// The document is not UTF-8 without a byte order mark, does not start with a <c>---</c> line,
    /// has no closing <c>---</c> line ending in LF or CRLF, or its frontmatter exceeds <see cref="MaxBytes"/>.
    /// </exception>
    public static FrontmatterSplit Split(ReadOnlyMemory<byte> document)
    {
        var bytes = document.Span;
        if (bytes.StartsWith("﻿"u8))
        {
            throw new FormatException("CRAFT.md must not start with a byte order mark.");
        }

        try
        {
            _ = s_strictUtf8.GetCharCount(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new FormatException("CRAFT.md is not valid UTF-8.", ex);
        }

        var start = OpeningLineLength(bytes);
        if (start < 0)
        {
            throw new FormatException("CRAFT.md must start with a '---' line.");
        }

        var lineStart = start;
        while (lineStart < bytes.Length)
        {
            var rest = bytes[lineStart..];
            var newline = rest.IndexOf((byte)'\n');
            var lineEnd = newline < 0 ? rest.Length : newline;
            var content = rest[..lineEnd];
            if (newline >= 0 && content.EndsWith("\r"u8))
            {
                content = content[..^1];
            }

            // Delimiters occupy complete LF or CRLF lines (data-model 3.2), so a closing '---' at end of input does not count.
            if (newline >= 0 && content.SequenceEqual("---"u8))
            {
                var length = lineStart - start;
                CheckSize(length);
                return new FrontmatterSplit(document.Slice(start, length), document[(lineStart + newline + 1)..]);
            }

            CheckSize(lineStart + lineEnd - start);
            if (newline < 0)
            {
                break;
            }

            lineStart += newline + 1;
        }

        throw new FormatException("CRAFT.md frontmatter has no closing '---' line.");
    }

    /// <summary>
    /// Parses frontmatter bytes as one strict YAML 1.2.2 mapping with the Core schema, limited to <see cref="MaxBytes"/>.
    /// </summary>
    /// <param name="yaml">The UTF-8 frontmatter bytes, without delimiter lines.</param>
    /// <returns>The mapping in the JSON data model.</returns>
    /// <exception cref="FormatException">The bytes are not a strict frontmatter mapping.</exception>
    public static JsonObject ParseMapping(ReadOnlySpan<byte> yaml) => ParseMapping(yaml, MaxBytes);

    /// <summary>
    /// Parses frontmatter bytes as one strict YAML 1.2.2 mapping with the Core schema.
    /// </summary>
    /// <remarks>
    /// Directives, anchors, aliases, explicit tags, <c>&lt;&lt;</c> merge keys, keys that are not plain strings,
    /// duplicate keys and multiple documents are rejected. Plain scalars resolve to null, booleans and numbers
    /// only in their YAML 1.2.2 Core schema spellings; every other scalar is a string.
    /// </remarks>
    /// <param name="yaml">The UTF-8 frontmatter bytes, without delimiter lines.</param>
    /// <param name="maxBytes">The largest accepted input, checked before parsing.</param>
    /// <returns>The mapping in the JSON data model.</returns>
    /// <exception cref="FormatException">The bytes are not a strict frontmatter mapping.</exception>
    public static JsonObject ParseMapping(ReadOnlySpan<byte> yaml, int maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        if (yaml.Length > maxBytes)
        {
            throw new FormatException($"The frontmatter exceeds {maxBytes} bytes.");
        }

        if (yaml.StartsWith("\uFEFF"u8))
        {
            throw new FormatException("The frontmatter must not start with a byte order mark.");
        }

        string text;
        try
        {
            text = s_strictUtf8.GetString(yaml);
        }
        catch (DecoderFallbackException ex)
        {
            throw new FormatException("The frontmatter is not valid UTF-8.", ex);
        }

        try
        {
            return FrontmatterReader.Read(text);
        }
        catch (YamlException ex)
        {
            throw new FormatException("The frontmatter is not valid YAML: " + ex.Message, ex);
        }
    }

    private static int OpeningLineLength(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("---\n"u8))
        {
            return 4;
        }

        return bytes.StartsWith("---\r\n"u8) ? 5 : -1;
    }

    private static void CheckSize(int length)
    {
        if (length > MaxBytes)
        {
            throw new FormatException($"CRAFT.md frontmatter exceeds {MaxBytes} bytes.");
        }
    }
}
