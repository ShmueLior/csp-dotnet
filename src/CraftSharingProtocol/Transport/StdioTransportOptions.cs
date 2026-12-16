namespace CraftSharingProtocol.Transport;

/// <summary>
/// How to start a stdio backend process.
/// </summary>
public sealed class StdioTransportOptions
{
    /// <summary>The default message limit in bytes, including the terminating newline.</summary>
    public const int DefaultMaxMessageBytes = 8 * 1024 * 1024;

    /// <summary>The default number of standard error bytes kept for diagnostics.</summary>
    public const int DefaultStderrTailBytes = 8 * 1024;

    /// <summary>Creates options for <paramref name="fileName"/>.</summary>
    /// <param name="fileName">The executable to start. It is started directly, never through a shell.</param>
    /// <exception cref="ArgumentException"><paramref name="fileName"/> is null or empty.</exception>
    public StdioTransportOptions(string fileName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        FileName = fileName;
    }

    /// <summary>The executable to start.</summary>
    public string FileName { get; }

    /// <summary>The arguments, passed one by one without shell parsing.</summary>
    public IList<string> Arguments { get; } = new List<string>();

    /// <summary>The working directory; <see langword="null"/> for the current one.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>Environment overrides for the child. A <see langword="null"/> value removes the variable.</summary>
    public IDictionary<string, string?> Environment { get; } = new Dictionary<string, string?>(StringComparer.Ordinal);

    /// <summary>The largest message accepted or sent, in bytes, including the terminating newline. At least 2.</summary>
    public int MaxMessageBytes { get; set; } = DefaultMaxMessageBytes;

    /// <summary>How many trailing standard error bytes to keep. Zero keeps none.</summary>
    public int StderrTailBytes { get; set; } = DefaultStderrTailBytes;
}
