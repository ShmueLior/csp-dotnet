using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.FileStore;

/// <summary>A Craft catalog entry: the verified metadata of an eligible default revision (protocol 3.3.1).</summary>
public sealed class CraftListEntry
{
    internal CraftListEntry(CraftUri uri, RevisionDigest revision, CraftMetadata metadata, IReadOnlyList<string> authors, Timestamp updatedAt, LifecycleVerdict lifecycle)
    {
        Uri = uri;
        Revision = revision;
        Metadata = metadata;
        Authors = authors;
        UpdatedAt = updatedAt;
        Lifecycle = lifecycle;
    }

    /// <summary>The unpinned CraftUri with the canonical StoreUri.</summary>
    public CraftUri Uri { get; }

    /// <summary>The default revision digest.</summary>
    public RevisionDigest Revision { get; }

    /// <summary>The CraftUri pinned to <see cref="Revision"/>.</summary>
    public CraftUri PinnedUri => Uri.Pin(Revision);

    /// <summary>The default revision's metadata, verified against its manifest digest.</summary>
    public CraftMetadata Metadata { get; }

    /// <summary>Unique <c>provenance[].by</c> credits in order of first appearance.</summary>
    public IReadOnlyList<string> Authors { get; }

    /// <summary>The Craft index <c>updated_at</c>.</summary>
    public Timestamp UpdatedAt { get; }

    /// <summary><see langword="true"/> when the Craft index carries a deprecation record.</summary>
    public bool Deprecated => Lifecycle.State == LifecycleState.Deprecated;

    /// <summary>The discovery verdict, with labels for a deprecated Craft.</summary>
    public LifecycleVerdict Lifecycle { get; }
}

/// <summary>A fetched and fully verified revision (protocol 3.3.3).</summary>
public sealed class CraftFetchResult
{
    internal CraftFetchResult(CraftUri uri, CraftIndex index, VerifiedRevision revision, LifecycleVerdict lifecycle)
    {
        Uri = uri;
        Index = index;
        Revision = revision;
        Lifecycle = lifecycle;
    }

    /// <summary>The requested CraftUri.</summary>
    public CraftUri Uri { get; }

    /// <summary>The accepted Craft index.</summary>
    public CraftIndex Index { get; }

    /// <summary>The selected revision digest: the pin, or the index default.</summary>
    public RevisionDigest Digest => Revision.Manifest.Digest;

    /// <summary>The verified manifest, metadata and <c>CRAFT.md</c> body. Assets are not read.</summary>
    public VerifiedRevision Revision { get; }

    /// <summary>The adoption verdict: allowed, or allowed with a warning for a deprecated Craft.</summary>
    public LifecycleVerdict Lifecycle { get; }
}
