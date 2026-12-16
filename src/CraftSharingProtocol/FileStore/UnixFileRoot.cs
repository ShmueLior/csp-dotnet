using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CraftSharingProtocol.FileStore;

/// <summary>Linux and macOS: <c>openat</c> with <c>O_NOFOLLOW</c> per component, <c>statx</c>/<c>fstat</c> on the same descriptor.</summary>
[UnsupportedOSPlatform("windows")]
internal sealed class UnixFileRoot : SafeFileRoot
{
    private const int EINTR = 4;
    private const int ENOENT = 2;
    private const uint S_IFMT = 0xF000;
    private const uint S_IFREG = 0x8000;

    private static readonly bool _isMac = OperatingSystem.IsMacOS();
    private static readonly OpenFlags _flags = OpenFlags.ForCurrentPlatform();

    private readonly SafeFileHandle _root;

    private UnixFileRoot(SafeFileHandle root) => _root = root;

    /// <summary>The <c>O_NOFOLLOW</c> and <c>O_DIRECTORY</c> values in use, exposed for tests.</summary>
    internal static (int NoFollow, int Directory) FlagValues => (_flags.NoFollow, _flags.Directory);

    internal static UnixFileRoot OpenRoot(string root)
    {
        string resolved = RealPath(Path.GetFullPath(root));
        int fd = OpenAt(_isMac ? -2 : -100, "/", directory: true, root);
        foreach (string part in resolved.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            fd = OpenChild(fd, part, directory: true, root);
        }

        return new UnixFileRoot(new SafeFileHandle(fd, ownsHandle: true));
    }

    public override void Dispose() => _root.Dispose();

    private protected override SafeFileContent ReadCore(string[] parts, string path, long maxBytes)
    {
        bool added = false;
        _root.DangerousAddRef(ref added);
        try
        {
            int fd = OpenAt(_root.DangerousGetHandle().ToInt32(), ".", directory: true, path);
            for (int i = 0; i < parts.Length - 1; i++)
            {
                fd = OpenChild(fd, parts[i], directory: true, path);
                AfterDirectoryOpened?.Invoke(string.Join('/', parts, 0, i + 1));
            }

            fd = OpenChild(fd, parts[^1], directory: false, path);
            using var file = new SafeFileHandle(fd, ownsHandle: true);
            Stat before = Fstat(file, path);
            if ((before.Mode & S_IFMT) != S_IFREG)
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, "not a regular file");
            }

            if (before.Links != 1)
            {
                throw new SafeFileAccessException(SafeFileError.Rejected, path, "file has more than one hard link");
            }

            byte[] bytes = ReadAll(file, before.Size, path, maxBytes);
            if (Fstat(file, path) is var after && (after.Inode, after.Size, after.MtimeSec, after.MtimeNsec) != (before.Inode, before.Size, before.MtimeSec, before.MtimeNsec))
            {
                throw Changed(path);
            }

            return new SafeFileContent(bytes, (before.Mode & 0x49) != 0);
        }
        finally
        {
            if (added)
            {
                _root.DangerousRelease();
            }
        }
    }

    /// <summary>Opens <paramref name="name"/> below <paramref name="parent"/> and always closes the parent.</summary>
    private static int OpenChild(int parent, string name, bool directory, string path)
    {
        try
        {
            return OpenAt(parent, name, directory, path);
        }
        finally
        {
            _ = close(parent);
        }
    }

    private static int OpenAt(int dirFd, string name, bool directory, string path)
    {
        int flags = _flags.NoFollow | _flags.CloseOnExec | _flags.NonBlock | (directory ? _flags.Directory : 0);
        byte[] bytes = Utf8Z(name);
        int fd;
        do
        {
            fd = openat(dirFd, bytes, flags);
        }
        while (fd < 0 && Marshal.GetLastPInvokeError() == EINTR);

        return fd >= 0 ? fd : throw Error(path, $"cannot open '{name}'");
    }

    private static string RealPath(string path)
    {
        nint resolved = realpath(Utf8Z(path), 0);
        if (resolved == 0)
        {
            throw Error(path, "cannot resolve the root");
        }

        try
        {
            return Marshal.PtrToStringUTF8(resolved)!;
        }
        finally
        {
            free(resolved);
        }
    }

    private static Stat Fstat(SafeFileHandle handle, string path)
    {
        byte[] buffer = new byte[256];
        int fd = handle.DangerousGetHandle().ToInt32();
        int result = !_isMac ? statx(fd, [0], 0x1000 /* AT_EMPTY_PATH */, 0x7FF /* STATX_BASIC_STATS */, buffer)
            : RuntimeInformation.ProcessArchitecture == Architecture.X64 ? fstat_x64(fd, buffer) : fstat(fd, buffer);
        if (result != 0)
        {
            throw Error(path, "cannot stat the opened file");
        }

        ReadOnlySpan<byte> b = buffer;
        return _isMac
            ? new Stat(BinaryPrimitives.ReadUInt16LittleEndian(b[4..]), BinaryPrimitives.ReadUInt16LittleEndian(b[6..]),
                BinaryPrimitives.ReadInt64LittleEndian(b[96..]), BinaryPrimitives.ReadUInt64LittleEndian(b[8..]),
                BinaryPrimitives.ReadInt64LittleEndian(b[48..]), BinaryPrimitives.ReadInt64LittleEndian(b[56..]),
                BinaryPrimitives.ReadInt64LittleEndian(b[64..]), BinaryPrimitives.ReadInt64LittleEndian(b[72..]))
            : new Stat(BinaryPrimitives.ReadUInt16LittleEndian(b[28..]), BinaryPrimitives.ReadUInt32LittleEndian(b[16..]),
                BinaryPrimitives.ReadInt64LittleEndian(b[40..]), BinaryPrimitives.ReadUInt64LittleEndian(b[32..]),
                BinaryPrimitives.ReadInt64LittleEndian(b[112..]), BinaryPrimitives.ReadUInt32LittleEndian(b[120..]),
                BinaryPrimitives.ReadInt64LittleEndian(b[96..]), BinaryPrimitives.ReadUInt32LittleEndian(b[104..]));
    }

    private static SafeFileAccessException Error(string path, string what)
    {
        int errno = Marshal.GetLastPInvokeError();
        int eloop = _isMac ? 62 : 40;
        int enametoolong = _isMac ? 63 : 36;
        int eopnotsupp = _isMac ? 102 : 95; // macOS refuses to open a socket with EOPNOTSUPP
        SafeFileError kind = errno switch
        {
            ENOENT => SafeFileError.NotFound,
            20 /* ENOTDIR */ or 31 /* EMLINK */ or 6 /* ENXIO */ => SafeFileError.Rejected,
            _ when errno == eloop || errno == enametoolong || errno == eopnotsupp => SafeFileError.Rejected,
            _ => SafeFileError.Unavailable,
        };
        return new SafeFileAccessException(kind, path, $"{what} (errno {errno})");
    }

    private static byte[] Utf8Z(string value)
    {
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(value) + 1];
        Encoding.UTF8.GetBytes(value, bytes);
        return bytes;
    }

    private readonly record struct Stat(uint Mode, ulong Links, long Size, ulong Inode, long MtimeSec, long MtimeNsec, long CtimeSec, long CtimeNsec);

    private readonly record struct OpenFlags(int NoFollow, int Directory, int CloseOnExec, int NonBlock)
    {
        public static OpenFlags ForCurrentPlatform()
        {
            if (OperatingSystem.IsMacOS())
            {
                return new OpenFlags(0x100, 0x100000, 0x1000000, 0x4);
            }

            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 or Architecture.X86 => new OpenFlags(0x20000, 0x10000, 0x80000, 0x800),
                Architecture.Arm64 or Architecture.Arm => new OpenFlags(0x8000, 0x4000, 0x80000, 0x800),
                _ => throw new PlatformNotSupportedException($"Safe file access does not know the open flags for linux-{RuntimeInformation.ProcessArchitecture}."),
            };
        }
    }

#pragma warning disable SYSLIB1054 // LibraryImport needs AllowUnsafeBlocks; every signature here is blittable.
    [DllImport("libc", SetLastError = true)]
    private static extern int openat(int dirfd, byte[] pathname, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern nint realpath(byte[] path, nint resolved);

    [DllImport("libc")]
    private static extern void free(nint ptr);

    [DllImport("libc", SetLastError = true)]
    private static extern int statx(int dirfd, byte[] pathname, int flags, uint mask, [Out] byte[] buffer);

    [DllImport("libc", SetLastError = true)]
    private static extern int fstat(int fd, [Out] byte[] buffer);

    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    private static extern int fstat_x64(int fd, [Out] byte[] buffer);
#pragma warning restore SYSLIB1054
}
