namespace CraftSharingProtocol.Transport;

/// <summary>
/// Why a <see cref="TransportException"/> was thrown.
/// </summary>
public enum TransportFailure
{
    /// <summary>The backend process could not be started.</summary>
    StartFailed,

    /// <summary>An outgoing message would exceed the local message limit. Nothing was sent and the connection stays usable.</summary>
    OutgoingMessageTooLarge,

    /// <summary>An incoming frame exceeded the message limit. The connection was closed.</summary>
    IncomingMessageTooLarge,

    /// <summary>The backend output ended inside a frame. The connection was closed.</summary>
    UnterminatedFrame,

    /// <summary>The backend process exited.</summary>
    ProcessExited,

    /// <summary>The backend output ended while the process kept running, or the stream had no process.</summary>
    OutputClosed,

    /// <summary>Reading from or writing to the backend failed.</summary>
    IOError,

    /// <summary>The transport was closed locally.</summary>
    Closed,
}
