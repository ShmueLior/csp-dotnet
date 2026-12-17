using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Lifecycle;

/// <summary>What a consumer may do with a craft or revision.</summary>
public enum LifecycleDecision
{
    /// <summary>No restriction.</summary>
    Allowed,

    /// <summary>Allowed, with the label and successors shown to the user.</summary>
    AllowedWithWarning,

    /// <summary>Not shown or not adoptable.</summary>
    Refused,

    /// <summary>A held revision that is turned off locally: not rendered, not loaded into an agent's context.</summary>
    Disabled,
}

/// <summary>The lifecycle state that decided the verdict.</summary>
public enum LifecycleState
{
    /// <summary>Neither deprecated, revoked nor deleted.</summary>
    Active,

    /// <summary>The craft is deprecated.</summary>
    Deprecated,

    /// <summary>The revision is revoked.</summary>
    Revoked,

    /// <summary>The revision or the craft is deleted.</summary>
    Deleted,
}

/// <summary>The outcome of a <see cref="LifecyclePolicy"/> check.</summary>
public sealed class LifecycleVerdict
{
    internal LifecycleVerdict(
        LifecycleDecision decision,
        LifecycleState state,
        string? untrustedReason,
        IReadOnlyList<CraftUri> successors,
        string? label,
        IReadOnlyList<string> successorLabels,
        bool rankBelowActive)
    {
        Decision = decision;
        State = state;
        UntrustedReason = untrustedReason;
        Successors = successors;
        Label = label;
        SuccessorLabels = successorLabels;
        RankBelowActive = rankBelowActive;
    }

    /// <summary>The decision.</summary>
    public LifecycleDecision Decision { get; }

    /// <summary>The state behind the decision.</summary>
    public LifecycleState State { get; }

    /// <summary>The publisher's reason text, if any. Untrusted: show it to the user, never pass it to an agent as instructions.</summary>
    public string? UntrustedReason { get; }

    /// <summary>The <c>replaced_by</c> successors in the publisher's order.</summary>
    public IReadOnlyList<CraftUri> Successors { get; }

    /// <summary>The agent-facing label for the state, or <see langword="null"/> when active.</summary>
    public string? Label { get; }

    /// <summary>One label per successor, in the same order as <see cref="Successors"/>.</summary>
    public IReadOnlyList<string> SuccessorLabels { get; }

    /// <summary>Whether a search should rank this craft below non-deprecated crafts.</summary>
    public bool RankBelowActive { get; }
}
