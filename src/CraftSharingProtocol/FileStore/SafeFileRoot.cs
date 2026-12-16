using System.Buffers;
using Microsoft.Win32.SafeHandles;

namespace CraftSharingProtocol.FileStore;

/// <summary>File content read through <see cref="SafeFileRoot"/>.</summary>
/// <param name="Bytes">The whole file.</param>
/// <param name="UnixExecutable">The POSIX executable bit, or null where the file system has none (Windows).</param>
internal sealed record SafeFileContent(byte[] Bytes, bool? UnixExecutable);

/// <summary>
/// Read-only access to regular files below a trusted root directory (data-model 7.1.1).
/// Each component is opened relative to its held parent without following links, and every check
/// runs on the opened handle that is then read. The configured root itself is resolved once in
/// <see cref="Open"/>; links below it are never followed.
/// </summary>
internal abstract class SafeFileRoot : IDisposable
{
    private static readonly SearchValues<char> _reservedChars = SearchValues.Create("\\:*?\"<>|");

    private static readonly string[] _deviceNames =
    [
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    ];

    /// <summary>Test hook: runs after each directory below the root is opened, with its relative path.</summary>
    internal Action<string>? AfterDirectoryOpened { get; set; }

    /// <summary>Test hook: runs after the file passed its checks and before its content is read.</summary>
    internal Action<string>? BeforeRead { get; set; }

    /// <summary>Opens a trusted root directory. A root that is a link or junction is resolved once here.</summary>
    public static SafeFileRoot Open(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        if (OperatingSystem.IsWindows())
        {
            return WindowsFileRoot.OpenRoot(root);
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            return UnixFileRoot.OpenRoot(root);
        }

        throw new PlatformNotSupportedException("Safe file access supports Windows, Linux and macOS.");
    }

    /// <summary>Reads a regular file by its '/'-separated path relative to the root.</summary>
    public SafeFileContent ReadFile(string relativePath, long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBytes, Array.MaxLength);
        string[] parts = SplitPath(relativePath, OperatingSystem.IsWindows());
        return ReadCore(parts, relativePath, maxBytes);
    }

    public abstract void Dispose();

    /// <summary>Splits and validates a relative path. Windows rules reject names Win32 would alias.</summary>
    internal static string[] SplitPath(string relativePath, bool windowsRules)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        string[] parts = relativePath.Split('/');
        foreach (string part in parts)
        {
            string? reason = InvalidReason(part, windowsRules);
            if (reason is not null)
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, relativePath, reason);
            }
        }

        return parts;
    }

    private static string? InvalidReason(string name, bool windowsRules)
    {
        if (name.Length == 0 || name is "." or "..")
        {
            return "empty, '.' or '..' component";
        }

        if (name.Contains('\0', StringComparison.Ordinal))
        {
            return "NUL in component";
        }

        if (!windowsRules)
        {
            return null;
        }

        if (name.AsSpan().IndexOfAny(_reservedChars) >= 0 || name.Any(char.IsControl))
        {
            return "component contains a reserved character, separator or stream name";
        }

        if (name.EndsWith('.') || name.EndsWith(' '))
        {
            return "component ends with a dot or space";
        }

        string stem = name.Split('.')[0].TrimEnd(' ');
        return _deviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase) ? "component is a device name" : null;
    }

    private protected abstract SafeFileContent ReadCore(string[] parts, string path, long maxBytes);

    /// <summary>Reads exactly <paramref name="size"/> bytes and fails if the file is shorter or longer.</summary>
    private protected byte[] ReadAll(SafeFileHandle handle, long size, string path, long maxBytes)
    {
        if (size > maxBytes)
        {
            throw new SafeFileAccessException(SafeFileError.TooLarge, path, $"file has {size} bytes, limit is {maxBytes}");
        }

        BeforeRead?.Invoke(path);
        try
        {
            byte[] buffer = new byte[size];
            int offset = 0;
            while (offset < buffer.Length)
            {
                int read = RandomAccess.Read(handle, buffer.AsSpan(offset), offset);
                if (read == 0)
                {
                    throw Changed(path);
                }

                offset += read;
            }

            Span<byte> probe = stackalloc byte[1];
            if (RandomAccess.Read(handle, probe, size) != 0)
            {
                throw Changed(path);
            }

            return buffer;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException && ex is not SafeFileAccessException)
        {
            throw new SafeFileAccessException(SafeFileError.Unavailable, path, "read failed", ex);
        }
    }

    private protected static SafeFileAccessException Changed(string path) =>
        new(SafeFileError.Unavailable, path, "file changed during the read");
}
