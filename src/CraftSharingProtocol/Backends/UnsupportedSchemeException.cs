using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Backends;

/// <summary>
/// The client error <c>UnsupportedScheme</c> (protocol-errors.md, client errors): no trusted backend registration
/// matches the requested StoreUri. Raised before anything is sent to a backend.
/// </summary>
public sealed class UnsupportedSchemeException : Exception
{
    /// <summary>The error name, <c>UnsupportedScheme</c>.</summary>
    public const string ErrorName = "UnsupportedScheme";

    /// <summary>Creates the exception.</summary>
    /// <param name="store">The StoreUri that no registration covers.</param>
    public UnsupportedSchemeException(StoreUri store)
        : base($"No trusted backend registration covers {store}.")
    {
        Store = store;
    }

    /// <summary>The StoreUri that no registration covers.</summary>
    public StoreUri Store { get; }

    /// <summary>The client action, <c>configure_backend</c>.</summary>
    public const string ClientAction = "configure_backend";

    /// <summary>The error reason, <c>backend_scope_mismatch</c>.</summary>
    public const string Reason = "backend_scope_mismatch";

    /// <summary>The resource kind, <c>store</c>.</summary>
    public const string ResourceKind = "store";
}
