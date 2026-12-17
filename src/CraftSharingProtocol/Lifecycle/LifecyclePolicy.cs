using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Lifecycle;

/// <summary>
/// Decides what a consumer may show, adopt or use for a craft in each lifecycle state.
/// Precedence: deleted, then revoked, then deprecated.
/// </summary>
public static class LifecyclePolicy
{
    /// <summary>Checks a craft for search and discovery. A null <paramref name="revision"/> means the default revision.</summary>
    /// <param name="store">The store the index came from.</param>
    /// <param name="index">The craft index.</param>
    /// <param name="revision">The revision shown, or <see langword="null"/> for the default revision.</param>
    /// <param name="includeRevoked">True when the user asked for revoked revisions. A craft whose default revision is revoked is never shown.</param>
    public static LifecycleVerdict ForDiscovery(StoreUri store, CraftIndex index, RevisionDigest? revision = null, bool includeRevoked = false)
    {
        var (publication, isDefault) = Select(index, revision);
        var verdict = Evaluate(store, index, publication, LifecycleDecision.Refused);
        if (verdict.State == LifecycleState.Revoked && includeRevoked && !isDefault)
        {
            return Rebuild(verdict, LifecycleDecision.AllowedWithWarning);
        }

        return verdict;
    }

    /// <summary>Checks a craft for adoption. A null <paramref name="revision"/> means the default revision.</summary>
    public static LifecycleVerdict ForAdoption(StoreUri store, CraftIndex index, RevisionDigest? revision = null) =>
        Evaluate(store, index, Select(index, revision).Publication, LifecycleDecision.Refused);

    /// <summary>Checks a revision the user already holds, including a pinned one.</summary>
    public static LifecycleVerdict ForHeld(StoreUri store, CraftIndex index, RevisionDigest revision) =>
        Evaluate(store, index, Select(index, revision).Publication, LifecycleDecision.Disabled);

    /// <summary>Checks a deleted craft for search and discovery. Always refused.</summary>
    public static LifecycleVerdict ForDiscovery(CraftTombstone tombstone) => Tombstone(tombstone);

    /// <summary>Checks a deleted craft for adoption. Always refused.</summary>
    public static LifecycleVerdict ForAdoption(CraftTombstone tombstone) => Tombstone(tombstone);

    /// <summary>Checks a deleted craft that is held. Always refused, never an archival override.</summary>
    public static LifecycleVerdict ForHeld(CraftTombstone tombstone) => Tombstone(tombstone);

    private static LifecycleVerdict Tombstone(CraftTombstone tombstone)
    {
        ArgumentNullException.ThrowIfNull(tombstone);
        return Deleted(tombstone.Deleted);
    }

    private static LifecycleVerdict Deleted(CraftDeletion deleted) =>
        new(LifecycleDecision.Refused, LifecycleState.Deleted, deleted.Reason, [], LifecycleLabels.Deleted, [], rankBelowActive: false);

    private static (CraftPublication Publication, bool IsDefault) Select(CraftIndex index, RevisionDigest? revision)
    {
        ArgumentNullException.ThrowIfNull(index);
        var digest = revision ?? index.DefaultRevisionDigest;
        return index.Revisions.TryGetValue(digest, out var publication)
            ? (publication, digest == index.DefaultRevisionDigest)
            : throw new ArgumentException("The revision is not listed in the Craft index.", nameof(revision));
    }

    // revokedDecision is the moment's answer for a revoked revision: Refused for discovery and adoption, Disabled when held.
    private static LifecycleVerdict Evaluate(StoreUri store, CraftIndex index, CraftPublication publication, LifecycleDecision revokedDecision)
    {
        if (publication.Deleted is { } deleted)
        {
            return Deleted(deleted);
        }

        var successors = index.Deprecated?.ReplacedBy ?? [];
        var successorLabels = successors.Select(s => IsOtherStore(store, s)
            ? LifecycleLabels.SuccessorInOtherStore(s)
            : LifecycleLabels.Successor(s)).ToArray();

        if (publication.Revoked is { } revoked)
        {
            return new(revokedDecision, LifecycleState.Revoked, revoked.Reason, successors, LifecycleLabels.Revoked, successorLabels, rankBelowActive: false);
        }

        return index.Deprecated is { } deprecated
            ? new(LifecycleDecision.AllowedWithWarning, LifecycleState.Deprecated, deprecated.Reason, successors, LifecycleLabels.Deprecated, successorLabels, rankBelowActive: true)
            : new(LifecycleDecision.Allowed, LifecycleState.Active, null, [], null, [], rankBelowActive: false);
    }

    private static bool IsOtherStore(StoreUri store, CraftUri successor) =>
        successor.Store.Value.Length != 0 && !string.Equals(successor.Store.Value, store.Value, StringComparison.Ordinal);

    private static LifecycleVerdict Rebuild(LifecycleVerdict v, LifecycleDecision decision) =>
        new(decision, v.State, v.UntrustedReason, v.Successors, v.Label, v.SuccessorLabels, v.RankBelowActive);
}
