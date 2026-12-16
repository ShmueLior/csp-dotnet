using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace CraftSharingProtocol.FileStore;

/// <summary>
/// Windows: <c>CreateFileW</c> per component with <c>FILE_FLAG_OPEN_REPARSE_POINT</c>, ancestors held without
/// <c>FILE_SHARE_DELETE</c>, and type, link count and final path checked on each opened handle.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsFileRoot : SafeFileRoot
{
    private const uint GenericRead = 0x80000000;
    private const uint FileReadAttributes = 0x80;
    private const uint ShareRead = 1;
    private const uint ShareWrite = 2;
    private const uint OpenExisting = 3;
    private const uint FlagBackupSemantics = 0x02000000;
    private const uint FlagOpenReparsePoint = 0x00200000;
    private const uint AttributeDirectory = 0x10;
    private const uint AttributeDevice = 0x40;
    private const uint AttributeReparsePoint = 0x400;

    private readonly SafeFileHandle _root;
    private readonly string _rootPath;

    private WindowsFileRoot(SafeFileHandle root, string rootPath)
    {
        _root = root;
        _rootPath = rootPath;
    }

    /// <summary>The root as <c>GetFinalPathNameByHandleW</c> returns it, for example <c>\\?\C:\store</c>.</summary>
    internal string RootPath => _rootPath;

    internal static WindowsFileRoot OpenRoot(string root)
    {
        if (root.StartsWith(@"\\.\", StringComparison.Ordinal) || root.StartsWith("//./", StringComparison.Ordinal)
            || root.StartsWith(@"\\?\GLOBALROOT", StringComparison.OrdinalIgnoreCase))
        {
            throw new SafeFileAccessException(SafeFileError.Rejected, root, "device namespace paths are not allowed");
        }

        // Resolve the configured root once, following links, then pin and verify it without following.
        string resolved;
        using (SafeFileHandle follow = Create(Path.GetFullPath(root), FileReadAttributes, ShareRead | ShareWrite, FlagBackupSemantics, root))
        {
            resolved = FinalPath(follow, root);
        }

        SafeFileHandle handle = OpenChecked(resolved, directory: true, root, resolved);
        return new WindowsFileRoot(handle, resolved);
    }

    public override void Dispose() => _root.Dispose();

    private protected override SafeFileContent ReadCore(string[] parts, string path, long maxBytes)
    {
        ObjectDisposedException.ThrowIf(_root.IsClosed, this);
        var held = new List<SafeFileHandle>(parts.Length);
        try
        {
            string current = _rootPath;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                current += @"\" + parts[i];
                held.Add(OpenChecked(current, directory: true, path, _rootPath));
                AfterDirectoryOpened?.Invoke(string.Join('/', parts, 0, i + 1));
            }

            current += @"\" + parts[^1];
            using SafeFileHandle file = OpenChecked(current, directory: false, path, _rootPath);
            (long size, uint links, bool deletePending) = StandardInfo(file, path);
            if (links != 1)
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, "file has more than one hard link");
            }

            if (deletePending)
            {
                throw Changed(path);
            }

            byte[] bytes = ReadAll(file, size, path, maxBytes);
            return StandardInfo(file, path).Size == size ? new SafeFileContent(bytes, null) : throw Changed(path);
        }
        finally
        {
            foreach (SafeFileHandle handle in held)
            {
                handle.Dispose();
            }
        }
    }

    /// <summary>Opens one component without following it and verifies the handle before anyone uses it.</summary>
    private static SafeFileHandle OpenChecked(string fullPath, bool directory, string path, string rootPath)
    {
        // Directories share read and write but never delete, so a held ancestor cannot be renamed or replaced.
        // Files share only read, so nobody can write to them while they are read.
        uint share = directory ? ShareRead | ShareWrite : ShareRead;
        SafeFileHandle handle = Create(fullPath, GenericRead, share, FlagBackupSemantics | FlagOpenReparsePoint, path);
        try
        {
            byte[] tag = new byte[8];
            Query(handle, 9 /* FileAttributeTagInfo */, tag, path);
            uint attributes = BinaryPrimitives.ReadUInt32LittleEndian(tag);
            if ((attributes & (AttributeReparsePoint | AttributeDevice)) != 0)
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, "link, junction or other reparse point");
            }

            if (((attributes & AttributeDirectory) != 0) != directory)
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, directory ? "not a directory" : "not a regular file");
            }

            if (!directory && GetFileType(handle) != 1 /* FILE_TYPE_DISK */)
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, "not a disk file");
            }

            // The final path covers containment, 8.3 aliases and anything else Win32 might have rewritten.
            string final = FinalPath(handle, path);
            if (!string.Equals(final, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, "opened file is not the requested path below the root");
            }

            if (!final.AsSpan(rootPath.Length).SequenceEqual(fullPath.AsSpan(rootPath.Length)))
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, "name differs in case from the name on disk");
            }

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle Create(string fullPath, uint access, uint share, uint flags, string path)
    {
        string name = fullPath.StartsWith(@"\\", StringComparison.Ordinal) ? fullPath : @"\\?\" + fullPath;
        SafeFileHandle handle = CreateFileW(name, access, share, 0, OpenExisting, flags, 0);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw Error(error, path, "cannot open");
        }

        return handle;
    }

    private static string FinalPath(SafeFileHandle handle, string path)
    {
        char[] buffer = new char[512];
        while (true)
        {
            uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
            if (length == 0)
            {
                throw Error(Marshal.GetLastPInvokeError(), path, "cannot read the final path");
            }

            if (length < buffer.Length)
            {
                return new string(buffer, 0, (int)length);
            }

            buffer = new char[length];
        }
    }

    private static (long Size, uint Links, bool DeletePending) StandardInfo(SafeFileHandle handle, string path)
    {
        byte[] info = new byte[24];
        Query(handle, 1 /* FileStandardInfo */, info, path);
        return (BinaryPrimitives.ReadInt64LittleEndian(info.AsSpan(8)), BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(16)), info[20] != 0);
    }

    private static void Query(SafeFileHandle handle, int infoClass, byte[] buffer, string path)
    {
        if (!GetFileInformationByHandleEx(handle, infoClass, buffer, (uint)buffer.Length))
        {
            throw Error(Marshal.GetLastPInvokeError(), path, "cannot query the opened file");
        }
    }

    private static SafeFileAccessException Error(int error, string path, string what)
    {
        SafeFileError kind = error switch
        {
            2 or 3 => SafeFileError.NotFound, // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND
            123 or 161 or 206 or 267 or 1920 or 4390 => SafeFileError.Rejected, // bad name, too long, not a directory, reparse
            _ => SafeFileError.Unavailable,
        };
        return new SafeFileAccessException(kind, path, $"{what} (Win32 error {error})");
    }

#pragma warning disable SYSLIB1054 // LibraryImport needs AllowUnsafeBlocks; these signatures need no custom marshalling.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, [Out] byte[] info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetFileType(SafeFileHandle file);
#pragma warning restore SYSLIB1054
}
