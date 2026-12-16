namespace CraftSharingProtocol.FileStore;

/// <summary>Why a safe file read failed.</summary>
internal enum SafeFileError
{
    /// <summary>A path component does not exist.</summary>
    NotFound,

    /// <summary>A link, reparse point, special file, hard link, invalid name or path outside the root.</summary>
    Rejected,

    /// <summary>The file is larger than the allowed size.</summary>
    TooLarge,

    /// <summary>The file changed during the read, or the file system refused or failed the operation.</summary>
    Unavailable,
}

/// <summary>A safe file read failed. No partial content is ever returned.</summary>
internal sealed class SafeFileAccessException : IOException
{
    public SafeFileAccessException(SafeFileError error, string path, string reason, Exception? inner = null)
        : base($"{path}: {reason}", inner)
    {
        Error = error;
        Path = path;
    }

    public SafeFileError Error { get; }

    public string Path { get; }
}
