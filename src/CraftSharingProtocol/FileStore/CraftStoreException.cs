using CraftSharingProtocol.Lifecycle;

namespace CraftSharingProtocol.FileStore;

/// <summary>Why a store operation failed, named after the protocol error codes.</summary>
public enum CraftStoreErrorCode
{
    /// <summary>A request parameter is invalid, or the store is not a trusted registration.</summary>
    InvalidParameter,

    /// <summary>The store, Craft or revision does not exist.</summary>
    NotFound,

    /// <summary>A stored object is malformed, fails verification or contradicts another object.</summary>
    InvalidStoredData,

    /// <summary>The operating system refused access.</summary>
    PermissionDenied,

    /// <summary>The store could not be read.</summary>
    Unavailable,

    /// <summary>The lifecycle policy refuses the Craft or revision. See <see cref="CraftStoreException.Lifecycle"/>.</summary>
    Refused,
}

/// <summary>A store operation failed. No partial or unverified result is returned.</summary>
public sealed class CraftStoreException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="code">The error code.</param>
    /// <param name="message">A short description.</param>
    /// <param name="parameter">The JSON Pointer of the rejected parameter, if any.</param>
    /// <param name="reason">A protocol reason such as <c>invalid_choice</c>, if any.</param>
    /// <param name="lifecycle">The lifecycle verdict for <see cref="CraftStoreErrorCode.Refused"/>.</param>
    /// <param name="innerException">The cause, if any.</param>
    public CraftStoreException(CraftStoreErrorCode code, string message, string? parameter = null, string? reason = null, LifecycleVerdict? lifecycle = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        Parameter = parameter;
        Reason = reason;
        Lifecycle = lifecycle;
    }

    /// <summary>The error code.</summary>
    public CraftStoreErrorCode Code { get; }

    /// <summary>The JSON Pointer of the rejected parameter, for example <c>/store_uris/1</c>.</summary>
    public string? Parameter { get; }

    /// <summary>A protocol reason such as <c>invalid_choice</c>.</summary>
    public string? Reason { get; }

    /// <summary>The lifecycle verdict that refused the request.</summary>
    public LifecycleVerdict? Lifecycle { get; }
}
