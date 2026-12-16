using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Integrity;

/// <summary>The fields of a file declaration that differ between two manifests.</summary>
[Flags]
public enum ManifestFieldChanges
{
    /// <summary>No field differs.</summary>
    None = 0,

    /// <summary>The file was added.</summary>
    Added = 1,

    /// <summary>The file was removed.</summary>
    Removed = 2,

    /// <summary>The SHA-256 differs.</summary>
    Sha256 = 4,

    /// <summary>The size differs.</summary>
    Size = 8,

    /// <summary>The declared media type differs.</summary>
    MediaType = 16,

    /// <summary>The executable state (mode) differs.</summary>
    Executable = 32,
}

/// <summary>One differing file declaration.</summary>
/// <param name="Path">The path relative to the revision root; <c>CRAFT.md</c> for the Craft document.</param>
/// <param name="Changes">What differs.</param>
public sealed record ManifestChange(string Path, ManifestFieldChanges Changes);

/// <summary>
/// Compares two validated manifests for an update review (client-requirements "Adoption and updates").
/// </summary>
public static class ManifestDiff
{
    private const string DocumentMediaType = "text/markdown";

    /// <summary>Reports every path whose file declaration differs, including mode and media type changes.</summary>
    /// <param name="previous">The adopted revision's manifest.</param>
    /// <param name="current">The candidate revision's manifest.</param>
    /// <returns>The differing paths in ordinal order; empty when the inventories are identical.</returns>
    public static IReadOnlyList<ManifestChange> Compare(CraftManifest previous, CraftManifest current)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);

        var before = Inventory(previous);
        var after = Inventory(current);
        var paths = new SortedSet<string>(before.Keys, StringComparer.Ordinal);
        paths.UnionWith(after.Keys);

        var changes = new List<ManifestChange>();
        foreach (var path in paths)
        {
            var kind = (before.TryGetValue(path, out var a), after.TryGetValue(path, out var b)) switch
            {
                (false, _) => ManifestFieldChanges.Added,
                (_, false) => ManifestFieldChanges.Removed,
                _ => Fields(a, b),
            };

            if (kind != ManifestFieldChanges.None)
            {
                changes.Add(new ManifestChange(path, kind));
            }
        }

        return changes;
    }

    private static ManifestFieldChanges Fields((string Sha256, long Size, string MediaType, bool Executable) a, (string Sha256, long Size, string MediaType, bool Executable) b)
    {
        var changes = ManifestFieldChanges.None;
        if (!string.Equals(a.Sha256, b.Sha256, StringComparison.Ordinal))
        {
            changes |= ManifestFieldChanges.Sha256;
        }

        if (a.Size != b.Size)
        {
            changes |= ManifestFieldChanges.Size;
        }

        if (!string.Equals(a.MediaType, b.MediaType, StringComparison.Ordinal))
        {
            changes |= ManifestFieldChanges.MediaType;
        }

        if (a.Executable != b.Executable)
        {
            changes |= ManifestFieldChanges.Executable;
        }

        return changes;
    }

    private static Dictionary<string, (string Sha256, long Size, string MediaType, bool Executable)> Inventory(CraftManifest manifest)
    {
        var inventory = new Dictionary<string, (string, long, string, bool)>(StringComparer.Ordinal)
        {
            [RevisionVerifier.DocumentPath] = (manifest.CraftDocumentSha256, manifest.CraftDocumentSize, DocumentMediaType, false),
        };
        foreach (var (path, asset) in manifest.Assets)
        {
            inventory[path] = (asset.Sha256, asset.Size, asset.MediaType, asset.Executable);
        }

        return inventory;
    }
}
