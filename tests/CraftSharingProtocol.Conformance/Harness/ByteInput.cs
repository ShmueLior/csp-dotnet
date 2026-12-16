using System.Globalization;
using System.Text.Json;

namespace CraftSharingProtocol.Conformance.Harness;

/// <summary>
/// Resolves a conformance byte input: exactly one of <c>{"source": "fixtures/..."}</c>
/// (raw file bytes, never re-encoded) or <c>{"hex": "ff 00"}</c> (at most 32 bytes).
/// The accepted forms follow the <c>Bytes</c> definition in <c>conformance/suite.schema.json</c>.
/// </summary>
internal static class ByteInput
{
    /// <summary>The largest byte count the hex form may carry.</summary>
    public const int MaxHexBytes = 32;

    private const string SourcePrefix = "fixtures/";

    /// <summary>Returns the bytes <paramref name="value"/> describes.</summary>
    public static byte[] Resolve(JsonElement value, string conformanceDirectory)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException($"A byte input must be an object with 'source' or 'hex', found {value.ValueKind}.");
        }

        string? key = null;
        string? text = null;
        foreach (var property in value.EnumerateObject())
        {
            if (key is not null)
            {
                throw new FormatException("A byte input must have exactly one of 'source' or 'hex'.");
            }

            if (property.Name is not ("source" or "hex") || property.Value.ValueKind != JsonValueKind.String)
            {
                throw new FormatException($"Unknown byte input member '{property.Name}'. Expected a string 'source' or 'hex'.");
            }

            key = property.Name;
            text = property.Value.GetString();
        }

        return key switch
        {
            "source" => ReadSource(text!, conformanceDirectory),
            "hex" => DecodeHex(text!),
            _ => throw new FormatException("A byte input must have exactly one of 'source' or 'hex'."),
        };
    }

    /// <summary>
    /// Reads a fixture relative to <paramref name="conformanceDirectory"/> as raw bytes.
    /// The path must start with <c>fixtures/</c>, use forward slashes and stay inside the directory.
    /// </summary>
    public static byte[] ReadSource(string source, string conformanceDirectory)
    {
        if (!source.StartsWith(SourcePrefix, StringComparison.Ordinal) || source.Length == SourcePrefix.Length)
        {
            throw new FormatException($"Byte source '{source}' must name a file under '{SourcePrefix}'.");
        }

        if (source.Contains('\\', StringComparison.Ordinal) || source.Contains("..", StringComparison.Ordinal))
        {
            throw new FormatException($"Byte source '{source}' must not contain backslashes or '..'.");
        }

        if (source.Split('/').Any(segment => segment.Length == 0 || segment == "."))
        {
            throw new FormatException($"Byte source '{source}' must not contain empty or '.' segments.");
        }

        var root = Path.GetFullPath(conformanceDirectory);
        var full = Path.GetFullPath(Path.Combine(root, source));
        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new FormatException($"Byte source '{source}' resolves outside the conformance directory.");
        }

        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"Byte source '{source}' not found under '{root}'.", full);
        }

        return File.ReadAllBytes(full);
    }

    /// <summary>
    /// Decodes lowercase hexadecimal byte pairs separated by single spaces, for example <c>ef bb bf</c>.
    /// </summary>
    public static byte[] DecodeHex(string hex)
    {
        // "ab" plus " ab" per extra byte: length is 3n - 1.
        if (hex.Length == 0 || (hex.Length + 1) % 3 != 0)
        {
            throw new FormatException($"Hex input '{hex}' must be lowercase byte pairs separated by single spaces.");
        }

        var count = (hex.Length + 1) / 3;
        if (count > MaxHexBytes)
        {
            throw new FormatException($"Hex input has {count} bytes; the case format allows at most {MaxHexBytes}. Use a fixture file.");
        }

        var bytes = new byte[count];
        for (var i = 0; i < count; i++)
        {
            var offset = i * 3;
            if (!IsLowerHex(hex[offset]) || !IsLowerHex(hex[offset + 1]) || (i < count - 1 && hex[offset + 2] != ' '))
            {
                throw new FormatException($"Hex input '{hex}' must be lowercase byte pairs separated by single spaces.");
            }

            bytes[i] = byte.Parse(hex.AsSpan(offset, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }

        return bytes;
    }

    private static bool IsLowerHex(char c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'f');
}
