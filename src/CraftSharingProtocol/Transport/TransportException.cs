namespace CraftSharingProtocol.Transport;

/// <summary>
/// Thrown when the stdio transport to a backend fails.
/// </summary>
/// <remarks>
/// The stderr tail is backend text kept only for diagnostics. It is not part of <see cref="Exception.Message"/>.
/// </remarks>
public sealed class TransportException : Exception
{
    internal TransportException(TransportFailure reason, string message, int? exitCode = null, string stderrTail = "", Exception? innerException = null)
        : base(exitCode is { } code ? $"{message} Backend exit code: {code}." : message, innerException)
    {
        Reason = reason;
        ExitCode = exitCode;
        StderrTail = stderrTail;
    }

    /// <summary>Why the transport failed.</summary>
    public TransportFailure Reason { get; }

    /// <summary>The backend exit code, when the process had exited.</summary>
    public int? ExitCode { get; }

    /// <summary>The last bytes the backend wrote to standard error, decoded as UTF-8; empty when none.</summary>
    public string StderrTail { get; }
}
