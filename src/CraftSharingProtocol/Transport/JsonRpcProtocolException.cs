namespace CraftSharingProtocol.Transport;

/// <summary>
/// Thrown when a backend breaks JSON-RPC 2.0: a malformed message, an unknown or duplicate response ID,
/// or a message the client does not accept. The connection is closed.
/// </summary>
public sealed class JsonRpcProtocolException : Exception
{
    internal JsonRpcProtocolException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
