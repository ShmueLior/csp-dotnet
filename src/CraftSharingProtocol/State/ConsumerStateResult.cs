namespace CraftSharingProtocol.State;

/// <summary>Why a store entry was rejected.</summary>
public enum ConsumerStateFault
{
    /// <summary>The entry was accepted.</summary>
    None,

    /// <summary>The entry has an older <c>updated_at</c> than the accepted one.</summary>
    Rollback,

    /// <summary>A different entry has the same <c>updated_at</c> as the accepted one.</summary>
    ConflictingEntry,

    /// <summary>A known revision is missing or its publication facts changed.</summary>
    PublicationRewritten,

    /// <summary>A known deletion was cleared.</summary>
    DeletionCleared,

    /// <summary>A known revocation was removed without the record being deleted.</summary>
    RevocationCleared,

    /// <summary>The craft is deleted and a tombstone is terminal.</summary>
    TombstoneTerminal,

    /// <summary>A deprecation names the craft itself as its replacement.</summary>
    SelfReplacement,
}

/// <summary>The outcome of observing a store entry.</summary>
public sealed class ConsumerStateResult
{
    internal static readonly ConsumerStateResult Ok = new(ConsumerStateFault.None, string.Empty);

    internal ConsumerStateResult(ConsumerStateFault fault, string message)
    {
        Fault = fault;
        Message = message;
    }

    /// <summary>True when the entry was accepted and is now the remembered state.</summary>
    public bool Accepted => Fault == ConsumerStateFault.None;

    /// <summary>The fault, or <see cref="ConsumerStateFault.None"/>. A fault is a store fault; the last accepted entry is kept.</summary>
    public ConsumerStateFault Fault { get; }

    /// <summary>A short description of the fault, empty when accepted.</summary>
    public string Message { get; }
}
