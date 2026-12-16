using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.State;

/// <summary>The last accepted entry for one craft in one store: a Craft index or a tombstone.</summary>
public sealed class ConsumerCraftState
{
    internal ConsumerCraftState(CraftIndex? index, CraftTombstone? tombstone)
    {
        Index = index;
        Tombstone = tombstone;
    }

    /// <summary>The last accepted Craft index, or <see langword="null"/> when the craft is deleted.</summary>
    public CraftIndex? Index { get; }

    /// <summary>The accepted tombstone, or <see langword="null"/> when the craft is not deleted.</summary>
    public CraftTombstone? Tombstone { get; }

    /// <summary>The <c>updated_at</c> of the accepted entry.</summary>
    public Timestamp UpdatedAt => Index?.UpdatedAt ?? Tombstone!.UpdatedAt;
}
