using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.State;

/// <summary>
/// Remembers the newest accepted entry per (store, craft) so a store cannot roll back to an older state or clear a deletion.
/// A rejected entry never changes the remembered state.
/// </summary>
public interface IConsumerStateStore
{
    /// <summary>Checks a Craft index against the remembered state and remembers it when accepted.</summary>
    ConsumerStateResult ObserveIndex(StoreUri store, CraftIndex index);

    /// <summary>Checks a craft tombstone against the remembered state and remembers it when accepted.</summary>
    ConsumerStateResult ObserveTombstone(StoreUri store, CraftTombstone tombstone);

    /// <summary>Finds the last accepted entry, or <see langword="null"/> when the craft was never observed.</summary>
    ConsumerCraftState? Find(StoreUri store, CraftId id);
}
