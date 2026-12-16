using System.Text;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Integrity;

/// <summary>
/// The semantic manifest path rules of data-model 7.1 that a schema cannot express.
/// </summary>
/// <remarks>
/// NFC uses <see cref="string.IsNormalized(NormalizationForm)"/>, which needs the platform's Unicode data (ICU or NLS).
/// Under <c>InvariantGlobalization</c> it reports every string as normalized, so the check fails closed instead: any
/// path outside ASCII (always NFC) is rejected because its normalization cannot be verified. The projects in this
/// repository do not enable <c>InvariantGlobalization</c>; applications that do cannot use non-ASCII asset paths.
/// </remarks>
internal static class ManifestPaths
{
    public const int MaxPathBytes = 1_024;
    public const int MaxSegmentBytes = 255;

    // False when normalization data is missing, for example under InvariantGlobalization.
    private static readonly bool s_normalizationAvailable = ProbeNormalization();

    /// <summary>Checks the form of one path: FilePath, well-formed UTF-16, NFC and UTF-8 byte limits.</summary>
    /// <returns>A message describing the first violation, or <see langword="null"/> when the path is valid.</returns>
    public static string? CheckForm(string path)
    {
        if (!IsWellFormedUtf16(path))
        {
            return "A path must be well-formed Unicode text.";
        }

        if (!Lexical.IsFilePath(path))
        {
            return "A path must be a portable POSIX relative path without dot-prefixed segments, trailing dots or spaces, reserved device names, or forbidden characters.";
        }

        if (!IsNfc(path))
        {
            return s_normalizationAvailable
                ? "A path must be in Unicode Normalization Form C."
                : "A path must be in Unicode Normalization Form C; it cannot be checked without Unicode data (InvariantGlobalization), so only ASCII paths are accepted.";
        }

        if (Encoding.UTF8.GetByteCount(path) > MaxPathBytes)
        {
            return $"A path must be at most {MaxPathBytes} UTF-8 bytes.";
        }

        foreach (var segment in path.Split('/'))
        {
            if (Encoding.UTF8.GetByteCount(segment) > MaxSegmentBytes)
            {
                return $"A path segment must be at most {MaxSegmentBytes} UTF-8 bytes.";
            }
        }

        return null;
    }

    /// <summary>
    /// Checks that file paths and their ancestor directories are unique under Unicode Default Case Folding
    /// and that no file path is also an ancestor directory of another file.
    /// </summary>
    /// <param name="files">The file paths, including the manifest and <c>CRAFT.md</c>.</param>
    /// <param name="rule">The rule reference for errors.</param>
    /// <param name="pointer">Builds the JSON Pointer of a path.</param>
    /// <param name="errors">Receives the violations.</param>
    public static void CheckCollisions(IEnumerable<string> files, string rule, Func<string, string> pointer, List<ValidationError> errors)
    {
        // Folded name -> (exact name, is a file).
        var names = new Dictionary<string, (string Exact, bool IsFile)>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var slash = file.IndexOf('/', StringComparison.Ordinal);
            while (slash >= 0)
            {
                Add(file[..slash], isFile: false, file);
                slash = file.IndexOf('/', slash + 1);
            }

            Add(file, isFile: true, file);
        }

        void Add(string name, bool isFile, string file)
        {
            var folded = UnicodeCaseFolding.Fold(name);
            if (!names.TryGetValue(folded, out var existing))
            {
                names.Add(folded, (name, isFile));
                return;
            }

            if (!string.Equals(existing.Exact, name, StringComparison.Ordinal))
            {
                errors.Add(new ValidationError(rule, pointer(file), $"'{name}' and '{existing.Exact}' collide under Unicode Default Case Folding."));
            }
            else if (existing.IsFile || isFile)
            {
                errors.Add(new ValidationError(rule, pointer(file), $"'{name}' is both a file and an ancestor directory of another file."));
            }
        }
    }

    private static bool IsWellFormedUtf16(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(value[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsNfc(string value)
    {
        if (Ascii.IsValid(value))
        {
            return true;
        }

        if (!s_normalizationAvailable)
        {
            return false;
        }

        try
        {
            return value.IsNormalized(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool ProbeNormalization()
    {
        try
        {
            return !"e\u0301".IsNormalized(NormalizationForm.FormC);
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
    }
}
