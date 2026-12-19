using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Mcp.Backend;
using CraftSharingProtocol.Mcp.Config;

namespace CraftSharingProtocol.Mcp.Tests;

/// <summary>The adapter over the real file-store reader, on a copy of C8's checked-in sample store.</summary>
public sealed class FileStoreBackendTests : IDisposable
{
    private const string Retry = "craft_1j9evw7s108eqsv26dtghb6qm7";
    private const string Logger = "craft_4a2dfdg1zf8z0bc41zhyx5e31n";
    private const string Leaky = "craft_6mv7feb8178ap9hxny3ck4skvj";
    private const string Gone = "craft_0fr1tvga338grr8xd0dz0zh6gz";
    private const string Deploy = "craft_4h68bg04h78m095y1p3809b8zn";

    private readonly string _dir = Directory.CreateTempSubdirectory("csp-c10-").FullName;
    private readonly string _folder;
    private readonly StoreUri _store;
    private readonly FileStoreBackend _backend;

    public FileStoreBackendTests()
    {
        _folder = Path.Combine(_dir, "store");
        var source = Path.Combine(SampleStoreFolder(), ".csp_store");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(_folder, ".csp_store", Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        _store = FileCraftStore.GetStoreUri(_folder);
        var metadataPath = Path.Combine(_folder, ".csp_store", "csp_store.json");
        var metadata = File.ReadAllText(metadataPath).Replace("\"uri\":\"csp+file:///sample-store\"", "\"uri\":" + JsonSerializer.Serialize(_store.Value), StringComparison.Ordinal);
        File.WriteAllText(metadataPath, metadata);
        _backend = FileStoreBackend.Create(new McpConfig([_store], null, "test.json"));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string SampleStoreFolder()
    {
        // Source paths are mapped in CI builds, so find the repository from the test binaries instead.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CspDotnet.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("CspDotnet.slnx not found."),
            "tests", "CraftSharingProtocol.Tests", "FileStore", "SampleStore");
    }

    private CraftUri Pinned(string id, string? digest = null)
    {
        digest ??= JsonNode.Parse(File.ReadAllText(Path.Combine(_folder, ".csp_store", "crafts", id, "craft_index.json")))!["default_revision_digest"]!.GetValue<string>();
        return CraftUri.Parse(_store.Value + "#" + id + "@" + digest);
    }

    [Fact]
    public async Task Describe_ReturnsStoreMetadata()
    {
        var info = await _backend.DescribeStoreAsync(_store, TestContext.Current.CancellationToken);

        Assert.Equal(_store, info.Uri);
        Assert.Equal("sample-store", info.Name);
    }

    [Fact]
    public async Task Search_ReturnsPinnedHitsWithLifecycleLabels()
    {
        var result = await _backend.SearchAsync(_store, new StoreSearchQuery(null, null, null, 20), TestContext.Current.CancellationToken);

        Assert.Empty(result.Errors);
        Assert.All(result.Hits, h => Assert.True(h.Craft.IsPinned));
        Assert.DoesNotContain(result.Hits, h => h.Craft.Id.Value is Leaky or Gone);
        var logger = Assert.Single(result.Hits, h => h.Craft.Id.Value == Logger);
        Assert.True(logger.Deprecated);
        Assert.Contains("[Deprecated] The publisher marked this craft as deprecated.", logger.LifecycleLabels!);
        Assert.Empty(Assert.Single(result.Hits, h => h.Craft.Id.Value == Retry).LifecycleLabels!);
    }

    [Fact]
    public async Task Fetch_ActiveCraft_ReturnsVerifiedExactDocument()
    {
        var pinned = Pinned(Retry);

        var craft = await _backend.FetchAsync(pinned, TestContext.Current.CancellationToken);

        Assert.Equal(pinned, craft.Craft);
        Assert.Equal("active", craft.Lifecycle);
        Assert.Equal("Retry at most three times.\n", craft.Body);
        Assert.True(craft.DocumentIsExact);
        Assert.EndsWith("---\nRetry at most three times.\n", craft.Document, StringComparison.Ordinal);
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(craft.Document), craft.DocumentSize);
        Assert.Equal("retry-helper", craft.Metadata.Name);
    }

    [Fact]
    public async Task Fetch_Deprecated_HasLabels()
    {
        var craft = await _backend.FetchAsync(Pinned(Logger), TestContext.Current.CancellationToken);

        Assert.Equal("deprecated", craft.Lifecycle);
        Assert.Equal("Use structured logging instead.", craft.UntrustedReason);
    }

    [Fact]
    public async Task Fetch_Revoked_IsRefusedWithReason()
    {
        var e = await Assert.ThrowsAsync<CraftRefusedException>(() => _backend.FetchAsync(Pinned(Leaky), TestContext.Current.CancellationToken));

        Assert.Equal("revoked", e.State);
        Assert.Equal("Leaks memory.", e.UntrustedReason);
    }

    [Fact]
    public async Task Fetch_DeletedRevisionOrTombstone_IsRefused()
    {
        var deleted = await Assert.ThrowsAsync<CraftRefusedException>(() => _backend.FetchAsync(Pinned(Deploy, "sha256:" + new string('d', 64)), TestContext.Current.CancellationToken));
        Assert.Equal("deleted", deleted.State);

        var tombstone = await Assert.ThrowsAsync<CraftRefusedException>(() => _backend.FetchAsync(Pinned(Gone, "sha256:" + new string('a', 64)), TestContext.Current.CancellationToken));
        Assert.Equal("deleted", tombstone.State);
    }

    [Fact]
    public void Create_SkipsStoresThatAreNotLocalFiles()
    {
        var backend = FileStoreBackend.Create(new McpConfig([_store, StoreUri.Parse("csp+https://example.com/crafts")], null, "test.json"));

        Assert.NotNull(backend);
    }

    [Fact]
    public async Task Doctor_StoreMetadataWithDriveColon_ShowsPercentEncodedHint()
    {
        var metadataPath = Path.Combine(_folder, ".csp_store", "csp_store.json");
        var metadata = File.ReadAllText(metadataPath).Replace(JsonSerializer.Serialize(_store.Value), "\"csp+file:///C:/stores/sample\"", StringComparison.Ordinal);
        File.WriteAllText(metadataPath, metadata);
        var configPath = Path.Combine(_dir, "config.json");
        File.WriteAllText(configPath, JsonSerializer.Serialize(new { stores = new[] { _store.Value } }));
        using var output = new StringWriter();

        var errors = await Doctor.DoctorRunner.RunAsync(configPath, FileStoreBackend.Create, output, TestContext.Current.CancellationToken);

        Assert.Equal(1, errors);
        Assert.Contains("canonical spelling", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("'csp+file:///C%3A/stores/sample'", output.ToString(), StringComparison.Ordinal);
    }
}
