using System.Text.Json;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Mcp.Tests;

public sealed class DoctorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("csp-mcp-doctor").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static StoreUri UriFor(string path)
    {
        var normalized = path.Replace('\\', '/');
        return StoreUri.Parse("csp+file://" + (normalized.StartsWith('/') ? normalized : "/" + normalized));
    }

    private string WriteConfig(params StoreUri[] stores)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { stores = stores.Select(s => s.Value) }));
        return path;
    }

    private static async Task<(int Exit, string Out, string Err)> Run(FakeBackend backend, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await Program.RunAsync(args, new CliServices(_ => backend, () => throw new InvalidOperationException("doctor does not use the ledger"), TextReader.Null, () => false), output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Doctor_AllStoresResolve_ExitsZero()
    {
        var store = UriFor(Path.Combine(_dir, "store"));
        Directory.CreateDirectory(Path.Combine(_dir, "store"));
        var backend = new FakeBackend().With(store, "My store");

        var (exit, output, _) = await Run(backend, "doctor", "--config", WriteConfig(store));

        Assert.Equal(0, exit);
        Assert.Contains("OK    config", output, StringComparison.Ordinal);
        Assert.Contains("resolves to " + store.Value, output, StringComparison.Ordinal);
        Assert.Contains("0 error(s)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_UnresolvableStore_ExitsNonZero()
    {
        var store = UriFor(Path.Combine(_dir, "missing"));

        var (exit, output, _) = await Run(new FakeBackend(), "doctor", "--config", WriteConfig(store));

        Assert.NotEqual(0, exit);
        Assert.Contains("ERROR store", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_InvalidConfig_ExitsNonZeroWithClearMessage()
    {
        var path = Path.Combine(_dir, "bad.json");
        File.WriteAllText(path, "{\"stores\":[\"csp+file:///a\"],\"nope\":1}");

        var (exit, output, _) = await Run(new FakeBackend(), "doctor", "--config", path);

        Assert.NotEqual(0, exit);
        Assert.Contains("Unknown field 'nope'", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_MissingConfigFile_ExitsNonZero()
    {
        var (exit, output, _) = await Run(new FakeBackend(), "doctor", "--config", Path.Combine(_dir, "none.json"));

        Assert.NotEqual(0, exit);
        Assert.Contains("Cannot read config file", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_WarnsWhenStoreDirectoryIsOpenToOthers()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // POSIX modes only
        }

        var dir = Path.Combine(_dir, "open");
        Directory.CreateDirectory(dir);
        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        var store = UriFor(dir);

        var (exit, output, _) = await Run(new FakeBackend().With(store), "doctor", "--config", WriteConfig(store));

        Assert.Equal(0, exit);
        Assert.Contains("WARN  store", output, StringComparison.Ordinal);
        Assert.Contains("1 warning(s)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_NoWarningForPrivateDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var dir = Path.Combine(_dir, "private");
        Directory.CreateDirectory(dir);
        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var store = UriFor(dir);

        var (_, output, _) = await Run(new FakeBackend().With(store), "doctor", "--config", WriteConfig(store));

        Assert.Contains("0 warning(s)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_InvalidConfig_ExitsNonZeroAndWritesNothingToStdout()
    {
        var path = Path.Combine(_dir, "bad.json");
        File.WriteAllText(path, "{\"stores\":[\"nope\"]}");

        var (exit, output, error) = await Run(new FakeBackend(), "serve", "--config", path);

        Assert.NotEqual(0, exit);
        Assert.Equal(string.Empty, output);
        Assert.Contains("config error", error, StringComparison.Ordinal);
    }
}
