using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using CraftSharingProtocol.FileStore;

namespace CraftSharingProtocol.Tests.FileStore;

// The comments "Checklist N" refer to the C7 Windows/Linux/macOS verification checklist.
public sealed class SafeFileRootTests : IDisposable
{
    private const long Limit = 1024;
    private readonly string _base;
    private readonly string _root;
    private readonly string _outside;

    public SafeFileRootTests()
    {
        _base = Directory.CreateTempSubdirectory("c7-").FullName;
        _root = Directory.CreateDirectory(Path.Combine(_base, "store")).FullName;
        _outside = Directory.CreateDirectory(Path.Combine(_base, "store2")).FullName;
        Write(_outside, "secret.txt", "secret");
        Write(_root, "file.txt", "hello");
        Write(_root, "a/b/file.txt", "nested");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_base, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows sometimes refuses to delete a dangling junction; a leftover temp folder is harmless.
        }
    }

    [Fact]
    public void ReadsFilesAtAnyDepth()
    {
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal("hello", Text(root.ReadFile("file.txt", Limit)));
        Assert.Equal("nested", Text(root.ReadFile("a/b/file.txt", Limit)));
    }

    [Fact]
    public void Missing_IsNotFound()
    {
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal(SafeFileError.NotFound, Fails(() => root.ReadFile("nope.txt", Limit)));
        Assert.Equal(SafeFileError.NotFound, Fails(() => root.ReadFile("a/nope/file.txt", Limit)));
        Assert.Equal(SafeFileError.NotFound, Fails(() => SafeFileRoot.Open(Path.Combine(_base, "nope"))));
    }

    [Fact]
    public void Oversize_IsRejectedBeforeTheRead_AndTheExactLimitWorks()
    {
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        bool read = false;
        root.BeforeRead = _ => read = true;

        Assert.Equal(SafeFileError.TooLarge, Fails(() => root.ReadFile("file.txt", 4)));
        Assert.False(read);
        Assert.Equal("hello", Text(root.ReadFile("file.txt", 5)));
    }

    [Fact]
    public void DirectoryAsFile_IsRejected()
    {
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("a", Limit)));
        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("file.txt/x", Limit)));
    }

    // Checklist 1 and 14.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Symlinks_AreRejectedAtEveryComponent(bool directory, bool pointsOutside)
    {
        string target = directory
            ? (pointsOutside ? _outside : Path.Combine(_root, "a"))
            : (pointsOutside ? Path.Combine(_outside, "secret.txt") : Path.Combine(_root, "file.txt"));
        Symlink(Path.Combine(_root, "a", "link"), target, directory);
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        string path = directory ? (pointsOutside ? "a/link/secret.txt" : "a/link/b/file.txt") : "a/link";
        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile(path, Limit)));
    }

    // Checklist 2.
    [Fact]
    public void Junctions_AreRejectedAtEveryComponent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions exist only on Windows.");
        Junction(Path.Combine(_root, "j-out"), _outside);
        Junction(Path.Combine(_root, "a", "j-in"), Path.Combine(_root, "a", "b"));
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("j-out/secret.txt", Limit)));
        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("a/j-in/file.txt", Limit)));
    }

    // Checklist 2 and 14: a configured root that is a link is resolved once up front.
    [Fact]
    public void RootThatIsALink_IsResolvedOnceUpFront()
    {
        string link = Path.Combine(_base, "root-link");
        if (OperatingSystem.IsWindows())
        {
            Junction(link, _root);
        }
        else
        {
            Symlink(link, _root, directory: true);
        }

        using SafeFileRoot root = SafeFileRoot.Open(link);
        if (OperatingSystem.IsWindows())
        {
            Directory.Delete(link);
        }
        else
        {
            File.Delete(link);
        }

        Junction(link, _outside, symlinkOnUnix: true);

        Assert.Equal("hello", Text(root.ReadFile("file.txt", Limit)));
        Assert.Equal(SafeFileError.NotFound, Fails(() => root.ReadFile("secret.txt", Limit)));
    }

    // Checklist 10 and 14: a directory not yet opened is swapped for a link to outside the root.
    [Fact]
    public void SwapDuringTraversal_IsRejected()
    {
        Directory.CreateDirectory(Path.Combine(_outside, "b"));
        Write(_outside, "b/file.txt", "outside");
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        root.AfterDirectoryOpened = opened =>
        {
            if (opened == "a")
            {
                Directory.Move(Path.Combine(_root, "a", "b"), Path.Combine(_root, "a", "old"));
                Junction(Path.Combine(_root, "a", "b"), Path.Combine(_outside, "b"), symlinkOnUnix: true);
            }
        };

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("a/b/file.txt", Limit)));
    }

    // Checklist 10 and 11: a held ancestor cannot be renamed on Windows; on Unix the read stays bound to it.
    [Fact]
    public void HeldAncestor_RenameFailsOrTheReadStaysInsideTheRoot()
    {
        Directory.CreateDirectory(Path.Combine(_outside, "b"));
        Write(_outside, "b/file.txt", "outside");
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        Exception? renameError = null;
        root.AfterDirectoryOpened = opened =>
        {
            if (opened == "a")
            {
                renameError = Record.Exception(() => Directory.Move(Path.Combine(_root, "a"), Path.Combine(_root, "moved")));
                if (renameError is null)
                {
                    Junction(Path.Combine(_root, "a"), _outside, symlinkOnUnix: true);
                }
            }
        };

        Assert.Equal("nested", Text(root.ReadFile("a/b/file.txt", Limit)));
        if (OperatingSystem.IsWindows())
        {
            Assert.True(IsDenied(renameError), renameError?.ToString());
        }
    }

    // Checklist 16.
    [Fact]
    public async Task Fifo_IsRejectedWithoutHanging()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "FIFOs are Unix only.");
        Run("mkfifo", Path.Combine(_root, "fifo"));
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        // A blocking open would never finish; WaitAsync fails with a TimeoutException instead.
        SafeFileError error = await Task.Run(() => Fails(() => root.ReadFile("fifo", Limit)), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Equal(SafeFileError.Rejected, error);
    }

    // Checklist 16.
    [Fact]
    public void Socket_IsRejected()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix domain socket files are a Unix special file.");
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(Path.Combine(_root, "sock")));
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("sock", Limit)));
    }

    // Checklist 16. Creating a device node needs root, so /dev/null stands in.
    [Fact]
    public void Device_IsRejected()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows device names are covered by the name validation tests.");
        using SafeFileRoot root = SafeFileRoot.Open("/dev");

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("null", Limit)));
    }

    // Checklist 19 and the Windows FILE_STANDARD_INFO link count.
    [Fact]
    public void HardLink_IsRejected()
    {
        string link = Path.Combine(_root, "hard.txt");
        if (OperatingSystem.IsWindows())
        {
            Run("cmd.exe", "/c", "mklink", "/H", link, Path.Combine(_root, "file.txt"));
        }
        else
        {
            Run("ln", Path.Combine(_root, "file.txt"), link);
        }

        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("hard.txt", Limit)));
        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("file.txt", Limit)));
    }

    // Checklist 20: truncation and growth during the read never return partial content.
    [Theory]
    [InlineData("truncate")]
    [InlineData("grow")]
    [InlineData("grow-past-limit")]
    public void ChangeDuringRead_IsUnavailable_OrPreventedOnWindows(string change)
    {
        string file = Path.Combine(_root, "file.txt");
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        Exception? writeError = null;
        root.BeforeRead = _ => writeError = Record.Exception(() =>
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            stream.SetLength(change == "truncate" ? 2 : change == "grow" ? 8 : Limit + 1);
        });

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("hello", Text(root.ReadFile("file.txt", Limit)));
            Assert.True(IsDenied(writeError), writeError?.ToString());
        }
        else
        {
            Assert.Null(writeError);
            Assert.Equal(SafeFileError.Unavailable, Fails(() => root.ReadFile("file.txt", Limit)));
        }
    }

    // Checklist 20: a file replaced by rename during the read is read whole from the handle that was checked.
    [Fact]
    public void ReplaceDuringRead_ReadsTheOpenedFile_OrIsPreventedOnWindows()
    {
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        Exception? moveError = null;
        root.BeforeRead = _ =>
        {
            Write(_root, "new.txt", "replaced content");
            moveError = Record.Exception(() => File.Move(Path.Combine(_root, "new.txt"), Path.Combine(_root, "file.txt"), overwrite: true));
        };

        Assert.Equal("hello", Text(root.ReadFile("file.txt", Limit)));
        Assert.Equal(OperatingSystem.IsWindows(), IsDenied(moveError));
    }

    // Checklist 5, 6, 7 and 8: names Win32 would alias are rejected before anything is opened.
    [Theory]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData("file.txt:stream")]
    [InlineData(":stream")]
    [InlineData("file.txt::$DATA")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("NUL.txt")]
    [InlineData("COM1")]
    [InlineData("lpt9.md")]
    [InlineData("PRN")]
    [InlineData("AUX .txt")]
    [InlineData("a\\b")]
    [InlineData("\\\\server\\share")]
    [InlineData("\\\\?\\C:\\x")]
    [InlineData("\\\\.\\C:")]
    [InlineData("C:")]
    [InlineData("a*")]
    [InlineData("tab\tname")]
    public void WindowsRules_RejectAliasingNames(string name)
    {
        var error = Assert.Throws<SafeFileAccessException>(() => SafeFileRoot.SplitPath("a/" + name, windowsRules: true));
        Assert.Equal(SafeFileError.Rejected, error.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/file.txt")]
    [InlineData("a//b")]
    [InlineData("a/")]
    [InlineData(".")]
    [InlineData("a/../b")]
    [InlineData("../store2/secret.txt")]
    public void AllRules_RejectEmptyDotAndDotDot(string path)
    {
        Assert.Throws<SafeFileAccessException>(() => SafeFileRoot.SplitPath(path, windowsRules: false));
        Assert.Throws<SafeFileAccessException>(() => SafeFileRoot.SplitPath(path, windowsRules: true));
    }

    [Theory]
    [InlineData("CONSOLE")]
    [InlineData("con1")]
    [InlineData("COM10")]
    [InlineData("name.md")]
    [InlineData(".hidden")]
    [InlineData("crafts/abc/SKILL.md")]
    public void WindowsRules_AcceptOrdinaryNames(string path)
    {
        Assert.NotEmpty(SafeFileRoot.SplitPath(path, windowsRules: true));
    }

    [Fact]
    public void UnixRules_AllowWhatWindowsRejects()
    {
        Assert.Equal(new[] { "a", "name.", "x:y" }, SafeFileRoot.SplitPath("a/name./x:y", windowsRules: false));
    }

    // Checklist 5 and 7 end to end: on Windows "file.txt." and "NUL" never reach CreateFileW.
    [Fact]
    public void WindowsAliases_AreRejectedByReadFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows name aliasing.");
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("file.txt.", Limit)));
        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("file.txt:stream", Limit)));
        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("NUL", Limit)));
    }

    // Checklist 8.
    [Fact]
    [SupportedOSPlatform("windows")]
    public void WindowsRootForms_AreNormalized_AndDeviceNamespaceIsRejected()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows root forms.");
        using var plain = (WindowsFileRoot)SafeFileRoot.Open(_root);
        using var prefixed = (WindowsFileRoot)SafeFileRoot.Open(@"\\?\" + _root);

        Assert.StartsWith(@"\\?\", plain.RootPath, StringComparison.Ordinal);
        Assert.Equal(plain.RootPath, prefixed.RootPath);
        Assert.Equal("hello", Text(prefixed.ReadFile("file.txt", Limit)));
        Assert.Equal(SafeFileError.Rejected, Fails(() => SafeFileRoot.Open(@"\\.\" + _root)));
    }

    // Checklist 3.
    [Fact]
    public void ShortName_IsRejected()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "8.3 names are Windows only.");
        Write(_root, "CraftLongName.md", "long");
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        Assert.SkipUnless(File.Exists(Path.Combine(_root, "CRAFTL~1.MD")), "8.3 name generation is disabled on this volume.");

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("CRAFTL~1.MD", Limit)));
    }

    // Checklist 4 and 17.
    [Fact]
    public void CaseVariants_AreRejectedOnWindows_AndFullyCheckedElsewhere()
    {
        Write(_root, "Readme.md", "readme");
        bool insensitive = File.Exists(Path.Combine(_root, "README.MD"));
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("README.MD", Limit)));
        }
        else if (insensitive)
        {
            Assert.Equal("readme", Text(root.ReadFile("README.MD", Limit)));
        }
        else
        {
            Assert.Equal(SafeFileError.NotFound, Fails(() => root.ReadFile("README.MD", Limit)));
        }

        if (TrySymlink(Path.Combine(_root, "Link"), Path.Combine(_root, "file.txt")))
        {
            Assert.Equal(insensitive ? SafeFileError.Rejected : SafeFileError.NotFound, Fails(() => root.ReadFile("LINK", Limit)));
        }
    }

    // Checklist 18: an NFC lookup of an NFD name may resolve on macOS, but a link is still never followed.
    [Fact]
    public void UnicodeNormalizationVariants_NeverBypassChecks()
    {
        string nfd = "e\u0301.md";
        string nfc = "\u00e9.md";
        Write(_root, nfd, "nfd");
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal("nfd", Text(root.ReadFile(nfd, Limit)));
        Exception? error = Record.Exception(() => Assert.Equal("nfd", Text(root.ReadFile(nfc, Limit))));
        Assert.True(error is null || error is SafeFileAccessException { Error: SafeFileError.NotFound }, error?.ToString());

        if (!TrySymlink(Path.Combine(_root, "l" + nfd), Path.Combine(_outside, "secret.txt")))
        {
            return;
        }

        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("l" + nfd, Limit)));
        Assert.Contains(Fails(() => root.ReadFile("l" + nfc, Limit)), new[] { SafeFileError.Rejected, SafeFileError.NotFound });
    }

    // Checklist 12.
    [Fact]
    public void LongPaths_Work_AndOverlongComponentsFailCleanly()
    {
        string relative = string.Join('/', Enumerable.Range(0, 12).Select(i => $"dir{i:D2}-" + new string('x', 30)));
        Write(_root, relative + "/deep.txt", "deep");
        Assert.True(Path.Combine(_root, relative).Length > 300);
        using SafeFileRoot root = SafeFileRoot.Open(_root);

        Assert.Equal("deep", Text(root.ReadFile(relative + "/deep.txt", Limit)));
        Assert.Contains(Fails(() => root.ReadFile(new string('y', 300), Limit)), new[] { SafeFileError.Rejected, SafeFileError.NotFound });
    }

    // Checklist 13: Windows has no executable bit, so none is inferred.
    [Fact]
    public void ExecutableBit_IsReportedOnUnix_AndNullOnWindows()
    {
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(root.ReadFile("file.txt", Limit).UnixExecutable);
            return;
        }

        Assert.False(root.ReadFile("file.txt", Limit).UnixExecutable);
        File.SetUnixFileMode(Path.Combine(_root, "file.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Assert.True(root.ReadFile("file.txt", Limit).UnixExecutable);
    }

    // Checklist 15: the flag values match the platform, and both flags change behaviour on this runner.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void UnixOpenFlags_MatchThePlatformAndWork()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix open flags.");
        (int noFollow, int directory) expected = OperatingSystem.IsMacOS() ? (0x100, 0x100000)
            : RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm ? (0x8000, 0x4000)
            : (0x20000, 0x10000);
        Assert.Equal(expected, UnixFileRoot.FlagValues);

        // O_DIRECTORY: a regular file cannot be opened as a root.
        Assert.Equal(SafeFileError.Rejected, Fails(() => SafeFileRoot.Open(Path.Combine(_root, "file.txt"))));

        // O_NOFOLLOW: a final-component link to a regular file is not followed.
        Symlink(Path.Combine(_root, "flag-link"), Path.Combine(_root, "file.txt"), directory: false);
        using SafeFileRoot root = SafeFileRoot.Open(_root);
        Assert.Equal(SafeFileError.Rejected, Fails(() => root.ReadFile("flag-link", Limit)));
    }

    private static bool IsDenied(Exception? error) => error is IOException or UnauthorizedAccessException;

    private static string Text(SafeFileContent content) => Encoding.UTF8.GetString(content.Bytes);

    private static SafeFileError Fails(Action action) => Assert.Throws<SafeFileAccessException>(action).Error;

    private static SafeFileError Fails(Func<object> action) => Assert.Throws<SafeFileAccessException>(() => action()).Error;

    private static void Write(string directory, string relative, string content)
    {
        string path = Path.Combine(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static void Symlink(string link, string target, bool directory)
    {
        try
        {
            if (directory)
            {
                Directory.CreateSymbolicLink(link, target);
            }
            else
            {
                File.CreateSymbolicLink(link, target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"Cannot create a symbolic link here: {ex.Message}");
        }
    }

    private static bool TrySymlink(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Junction(string link, string target, bool symlinkOnUnix = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(symlinkOnUnix);
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        Run("cmd.exe", "/c", "mklink", "/J", link, target);
    }

    private static void Run(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(start)!;
        string error = process.StandardError.ReadToEnd();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{file} failed: {error}");
    }
}
