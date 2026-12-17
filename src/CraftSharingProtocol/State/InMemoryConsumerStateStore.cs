using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.State;

/// <summary>A consumer state store that lives in memory only. Safe to use from several threads.</summary>
public sealed class InMemoryConsumerStateStore : IConsumerStateStore
{
    private readonly ConsumerStateEngine _engine = new();
    private readonly object _gate = new();

    /// <inheritdoc />
    public ConsumerStateResult ObserveIndex(StoreUri store, CraftIndex index)
    {
        lock (_gate)
        {
            return _engine.ObserveIndex(store, index);
        }
    }

    /// <inheritdoc />
    public ConsumerStateResult ObserveTombstone(StoreUri store, CraftTombstone tombstone)
    {
        lock (_gate)
        {
            return _engine.ObserveTombstone(store, tombstone);
        }
    }

    /// <inheritdoc />
    public ConsumerCraftState? Find(StoreUri store, CraftId id)
    {
        lock (_gate)
        {
            return _engine.Find(store, id);
        }
    }
}
