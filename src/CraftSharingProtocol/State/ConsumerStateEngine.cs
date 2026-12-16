using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.State;

/// <summary>The acceptance rules, shared by the in-memory and the file store. Not thread safe: callers lock.</summary>
internal sealed class ConsumerStateEngine
{
    private readonly Dictionary<(string Store, string Craft), ConsumerCraftState> _entries = [];

    public IReadOnlyDictionary<(string Store, string Craft), ConsumerCraftState> Entries => _entries;

    public ConsumerCraftState? Find(StoreUri store, CraftId id) =>
        _entries.TryGetValue((store.Value, id.Value), out var state) ? state : null;

    public void Load(StoreUri store, ConsumerCraftState state)
    {
        var id = state.Index?.Id ?? state.Tombstone!.Id;
        _entries[(store.Value, id.Value)] = state;
    }

    public ConsumerStateResult ObserveIndex(StoreUri store, CraftIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (SelfReplacement(store, index))
        {
            return Fault(ConsumerStateFault.SelfReplacement, "A deprecation cannot name the deprecated craft as its replacement.");
        }

        var result = Check(Find(store, index.Id), index.UpdatedAt, () => Json(index), index, null);
        if (result.Accepted)
        {
            _entries[(store.Value, index.Id.Value)] = new ConsumerCraftState(index, null);
        }

        return result;
    }

    public ConsumerStateResult ObserveTombstone(StoreUri store, CraftTombstone tombstone)
    {
        ArgumentNullException.ThrowIfNull(tombstone);
        var result = Check(Find(store, tombstone.Id), tombstone.UpdatedAt, () => Json(tombstone), null, tombstone);
        if (result.Accepted)
        {
            _entries[(store.Value, tombstone.Id.Value)] = new ConsumerCraftState(null, tombstone);
        }

        return result;
    }

    private static ConsumerStateResult Check(ConsumerCraftState? previous, Timestamp updatedAt, Func<byte[]> newBytes, CraftIndex? index, CraftTombstone? tombstone)
    {
        if (previous is null)
        {
            return ConsumerStateResult.Ok;
        }

        var same = previous.UpdatedAt == updatedAt;
        var identical = same && Json(previous).AsSpan().SequenceEqual(newBytes());
        if (previous.Tombstone is not null)
        {
            return identical
                ? ConsumerStateResult.Ok
                : Fault(ConsumerStateFault.TombstoneTerminal, "The craft is deleted; a tombstone is terminal.");
        }

        if (updatedAt.Instant < previous.UpdatedAt.Instant)
        {
            return Fault(ConsumerStateFault.Rollback, "The entry is older than the accepted one.");
        }

        if (same)
        {
            return identical ? ConsumerStateResult.Ok : Fault(ConsumerStateFault.ConflictingEntry, "A different entry has the same updated_at.");
        }

        // A tombstone replaces any older index. Nothing is left to compare.
        return tombstone is not null ? ConsumerStateResult.Ok : CheckHistory(previous.Index!, index!);
    }

    private static ConsumerStateResult CheckHistory(CraftIndex previous, CraftIndex next)
    {
        foreach (var (digest, old) in previous.Revisions)
        {
            if (!next.Revisions.TryGetValue(digest, out var current))
            {
                return Fault(ConsumerStateFault.PublicationRewritten, "A known revision was removed.");
            }

            if (old.PublishedAt != current.PublishedAt || old.By != current.By || old.Source != current.Source)
            {
                return Fault(ConsumerStateFault.PublicationRewritten, "The publication facts of a known revision changed.");
            }

            if (old.Deleted is not null && current.Deleted is null)
            {
                return Fault(ConsumerStateFault.DeletionCleared, "A known deletion was cleared.");
            }

            if (old.Revoked is not null && current.Revoked is null && current.Deleted is null)
            {
                return Fault(ConsumerStateFault.RevocationCleared, "A known revocation was removed from a record that is not deleted.");
            }
        }

        return ConsumerStateResult.Ok;
    }

    private static bool SelfReplacement(StoreUri store, CraftIndex index) =>
        index.Deprecated?.ReplacedBy.Any(r => r.Id == index.Id
            && (r.Store.Value.Length == 0 || string.Equals(r.Store.Value, store.Value, StringComparison.Ordinal))) == true;

    private static ConsumerStateResult Fault(ConsumerStateFault fault, string message) => new(fault, message);

    internal static byte[] Json(ConsumerCraftState state) =>
        state.Index is { } index ? Json(index) : Json(state.Tombstone!);

    internal static byte[] Json(CraftIndex index) => CanonicalJson.Serialize(index.ToJsonObject());

    internal static byte[] Json(CraftTombstone tombstone) => CanonicalJson.Serialize(tombstone.ToJsonObject());
}
