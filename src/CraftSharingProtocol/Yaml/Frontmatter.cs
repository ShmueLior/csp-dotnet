using System.Text;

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
    /// has no closing <c>---</c> line, or its frontmatter exceeds <see cref="MaxBytes"/>.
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

            if (content.SequenceEqual("---"u8))
            {
                var length = lineStart - start;
                CheckSize(length);
                var bodyStart = newline < 0 ? bytes.Length : lineStart + newline + 1;
                return new FrontmatterSplit(document.Slice(start, length), document[bodyStart..]);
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
