using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Integrity;

/// <summary>
/// A Craft revision whose manifest, <c>CRAFT.md</c> and included assets passed every check of data-model 7.2.
/// </summary>
public sealed class VerifiedRevision
{
    internal VerifiedRevision(VerifiedManifest manifest, CraftMetadata metadata, string body, bool isComplete, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> assets)
    {
        Manifest = manifest;
        Metadata = metadata;
        Body = body;
        IsComplete = isComplete;
        Assets = assets;
    }

    /// <summary>The verified manifest and revision digest. Verify further assets with <see cref="VerifiedManifest.VerifyAsset"/>.</summary>
    public VerifiedManifest Manifest { get; }

    /// <summary>The validated Craft metadata from the <c>CRAFT.md</c> frontmatter.</summary>
    public CraftMetadata Metadata { get; }

    /// <summary>The exact Markdown body after the closing frontmatter delimiter.</summary>
    public string Body { get; }

    /// <summary>
    /// <see langword="true"/> when every listed file was included and verified. A partial retrieval is never complete:
    /// assets it did not include remain unverified.
    /// </summary>
    public bool IsComplete { get; }

    /// <summary>The included assets, verified, keyed by path.</summary>
    public IReadOnlyDictionary<string, ReadOnlyMemory<byte>> Assets { get; }
}
