using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Backends;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Tests.FileStore;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Tests.Backends;

/// <summary>
/// End-to-end tests against the upstream Python file backend (implementations/backends/file at
/// spec/0.19.0/SPEC_COMMIT), and search parity between it and <see cref="FileCraftStore"/> on the same store.
/// Set <see cref="BackendVariable"/> to the <c>csp-backend-file</c> executable to run them; the CI interop job does.
/// </summary>
public sealed class PythonBackendTests : IAsyncLifetime
{
    public const string BackendVariable = "CRAFT_SHARING_PYTHON_BACKEND";

    private static readonly CraftId _retry = CraftId.Parse("craft_1j9evw7s108eqsv26dtghb6qm7");
    private static readonly CraftId _logger = CraftId.Parse("craft_4a2dfdg1zf8z0bc41zhyx5e31n");
    private static readonly CraftId _leaky = CraftId.Parse("craft_6mv7feb8178ap9hxny3ck4skvj");
    private static readonly CraftId _deploy = CraftId.Parse("craft_4h68bg04h78m095y1p3809b8zn");
    private static readonly CraftId _missing = CraftId.Parse("craft_0fr1tvga338grr8xd0dz0zh6gz");

    private readonly TempFolder _temp = new();
    private readonly byte[] _asset = Encoding.UTF8.GetBytes("#!/bin/sh\necho retry\n");
    private string _root = string.Empty;
    private StoreUri _store;
    private FileCraftStore _native = null!;
    private RevisionDigest _assetDigest;
    private StdioCraftStore? _python;

    private static string? Executable => Environment.GetEnvironmentVariable(BackendVariable) is { Length: > 0 } path ? path : null;

    public async ValueTask InitializeAsync()
    {
        if (Executable is null)
        {
            return;
        }

        _root = RealPath(_temp.Sub("root"));
        var builder = new StoreBuilder(Path.Combine(_root, "team"));
        WriteCrafts(builder);
        if (!OperatingSystem.IsWindows())
        {
            // The Python backend refuses a .csp_store that grants access beyond its owner and group.
            File.SetUnixFileMode(builder.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        _native = new FileCraftStore([builder.Folder]);
        _store = _native.Stores[0];

        // Configure both backends through the registry, as a host application would.
        var registry = new BackendRegistry(
        [
            StdioBackendRegistration.FromJson(new JsonObject
            {
                ["uri_prefixes"] = new JsonArray(FileCraftStore.GetStoreUri(_root).Value + "/"),
                ["transport"] = "stdio",
                ["command"] = new JsonArray(Executable, "serve", "--stdio", "--root", _root),
            }),
            new FileBackendRegistration([Path.Combine(_temp.Path, "unused-native-store")]),
        ]);
        _python = (StdioCraftStore)await registry.Select(_store).CreateBackendAsync(cancellationToken: TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_python is not null)
        {
            await _python.DisposeAsync();
        }

        _temp.Dispose();
    }

    [Fact]
    public void Discover_IsTheImplementedMinor()
    {
        var python = Python();

        Assert.StartsWith("0.19.", python.BackendVersion, StringComparison.Ordinal);
        Assert.All(StdioCraftStore.RequiredMethods, m => Assert.Contains(m, python.Methods));
    }

    [Fact]
    public void Resolve_MatchesNativeReader()
    {
        var metadata = Python().Resolve(_store);

        Assert.Equal(_store.Value, metadata.Uri.Value);
        Assert.Equal(_native.Resolve(_store).Digest, metadata.Digest);
    }

    [Fact]
    public void List_MatchesNativeReader()
    {
        var python = Python().List(_store);
        var native = _native.List(_store);

        Assert.Equal(native.Select(e => e.PinnedUri), python.Select(e => e.PinnedUri));
        Assert.Equal(native.Select(e => e.Deprecated), python.Select(e => e.Deprecated));
        Assert.Equal(native.Select(e => string.Join(',', e.Authors)), python.Select(e => string.Join(',', e.Authors)));
        Assert.DoesNotContain(python, e => e.Uri.Id == _leaky);
    }

    [Fact]
    public void Fetch_VerifiesEveryListedCraft()
    {
        var backend = Python();
        foreach (var entry in _native.List(_store))
        {
            var python = backend.Fetch(entry.Uri);
            var native = _native.Fetch(entry.Uri);

            Assert.Equal(native.Digest, python.Digest);
            Assert.Equal(native.Revision.Body, python.Revision.Body);
            Assert.Equal(native.Lifecycle.Decision, python.Lifecycle.Decision);
        }
    }

    [Fact]
    public void Fetch_LifecycleAndErrors()
    {
        var python = Python();

        Assert.Equal(LifecycleDecision.AllowedWithWarning, python.Fetch(CraftUri.Parse($"{_store}#{_logger}")).Lifecycle.Decision);
        var revoked = Assert.Throws<CraftStoreException>(() => python.Fetch(CraftUri.Parse($"{_store}#{_leaky}")));
        Assert.Equal(CraftStoreErrorCode.Refused, revoked.Code);
        Assert.Equal(LifecycleState.Revoked, revoked.Lifecycle!.State);
        Assert.Equal(CraftStoreErrorCode.NotFound, Assert.Throws<CraftStoreException>(() => python.Fetch(CraftUri.Parse($"{_store}#{_missing}"))).Code);
        Assert.Equal(_assetDigest, python.Fetch(CraftUri.Parse($"{_store}#{_retry}@{_assetDigest}")).Digest);
    }

    [Fact]
    public void FetchAsset_ReturnsVerifiedInlineBytes()
    {
        var bytes = Python().FetchAsset(CraftUri.Parse($"{_store}#{_retry}@{_assetDigest}"), "scripts/run.sh");

        Assert.Equal(_asset, bytes);
    }

    [Fact]
    public void Scope_IsCheckedBeforeDispatch()
    {
        var outside = FileCraftStore.GetStoreUri(Path.Combine(_temp.Path, "elsewhere"));

        Assert.Equal("backend_scope_mismatch", Assert.Throws<CraftStoreException>(() => Python().Resolve(outside)).Reason);
    }

    [Fact]
    public void Search_HasParityWithNativeReader()
    {
        var backend = Python();
        var requests = new List<CraftSearchRequest>
        {
            new(),
            new() { Limit = 2 },
            new() { Query = new CraftSearchQuery("helper") },
            new() { Query = new CraftSearchQuery("retry helper") },
            new() { Query = new CraftSearchQuery("RETRY") },
            new() { Query = new CraftSearchQuery("RETRY", caseSensitive: true) },
            new() { Query = new CraftSearchQuery("HTTP clients", CraftSearchMatchMode.Phrase) },
            new() { Query = new CraftSearchQuery("logs deploy") },
            new() { Query = new CraftSearchQuery("helper"), Limit = 1 },
            new() { Query = new CraftSearchQuery("nothing-matches-this") },
            new() { Filters = new CraftSearchFilters { Tag = "reliability" } },
            new() { Filters = new CraftSearchFilters { Author = "github.com/bob" } },
            new() { Filters = new CraftSearchFilters { Kind = "insight" } },
            new() { Filters = new CraftSearchFilters { Id = _deploy } },
            new() { Query = new CraftSearchQuery("helper"), Filters = new CraftSearchFilters { Kind = "procedure" } },
        };

        foreach (var request in requests)
        {
            var scoped = new CraftSearchRequest { Query = request.Query, Filters = request.Filters, Limit = request.Limit, StoreUris = [_store] };
            var native = _native.Search(scoped);
            var python = backend.Search(scoped);
            var label = $"query '{request.Query?.Text}' filters {request.Filters is not null} limit {request.Limit}";

            Assert.True(native.Errors.Count == 0, label);
            Assert.True(python.Errors.Count == 0, $"{label}: {string.Join("; ", python.Errors.Select(e => e.Message))}");
            Assert.Equal(Summary(native), Summary(python));
        }
    }

    private static string Summary(CraftSearchResult result) =>
        string.Join('\n', result.Hits.Select(h => $"{h.Craft.PinnedUri} {string.Join('|', h.Matches.Select(m => m.Field))}"))
        + "\nskipped: " + string.Join(',', result.Skipped);

    private static string RealPath(string path)
    {
        // macOS temp folders live under /var and /tmp, which link to /private; the Python backend reports real paths.
        if (OperatingSystem.IsMacOS() && (path.StartsWith("/var/", StringComparison.Ordinal) || path.StartsWith("/tmp/", StringComparison.Ordinal)))
        {
            return "/private" + path;
        }

        return path;
    }

    private StdioCraftStore Python()
    {
        Assert.SkipWhen(_python is null, $"Set {BackendVariable} to the upstream csp-backend-file executable to run interop tests.");
        return _python!;
    }

    private void WriteCrafts(StoreBuilder builder)
    {
        var retry = builder.Revision(_retry, StoreBuilder.Metadata(
            _retry, "retry-helper", "Bound retries with exponential backoff.", ["Transient failures in HTTP clients"], ["reliability", "http"]),
            "Retry at most three times.\n");
        _assetDigest = AssetRevision(builder, _retry);
        builder.WriteIndex(_retry, StoreBuilder.Index(_retry, retry, StoreBuilder.Day1, _assetDigest));

        var logger = builder.Revision(_logger, StoreBuilder.Metadata(
            _logger, "log-helper", "Structured logs for services.", ["Service logging"], ["observability"], by: ["github.com/bob", "github.com/alice"], kind: "insight"));
        var loggerIndex = StoreBuilder.Index(_logger, logger, StoreBuilder.Day2);
        loggerIndex["deprecated"] = StoreBuilder.Marker("Superseded by platform logging");
        builder.WriteIndex(_logger, loggerIndex);

        var leaky = builder.Revision(_leaky, StoreBuilder.Metadata(_leaky, "leaky-helper", "Prints tokens. Do not use."));
        var leakyIndex = StoreBuilder.Index(_leaky, leaky);
        ((JsonObject)leakyIndex["revisions"]![leaky.Value]!)["revoked"] = StoreBuilder.Marker("Leaked a token");
        builder.WriteIndex(_leaky, leakyIndex);

        var deploy = builder.Revision(_deploy, StoreBuilder.Metadata(
            _deploy, "deploy-checklist", "Steps before a production deploy, with retry guidance.", ["Production deploys"], ["release"]));
        builder.WriteIndex(_deploy, StoreBuilder.Index(_deploy, deploy, StoreBuilder.Day3));
    }

    private RevisionDigest AssetRevision(StoreBuilder builder, CraftId id)
    {
        var metadata = StoreBuilder.Metadata(id, "retry-helper", "Bound retries with exponential backoff.", ["Transient failures in HTTP clients"], ["reliability", "http"]);
        var document = CanonicalCraftDocument.Encode(metadata, "Run the script.\n");
        var manifest = CanonicalJson.Serialize(new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["craft_document"] = new JsonObject { ["sha256"] = Hex(document), ["size"] = document.Length },
            ["assets"] = new JsonObject
            {
                ["scripts/run.sh"] = new JsonObject { ["sha256"] = Hex(_asset), ["size"] = _asset.Length, ["media_type"] = "text/x-shellscript", ["executable"] = false },
            },
        });
        var digest = RevisionDigest.Parse("sha256:" + Hex(manifest));
        var prefix = $"crafts/{id}/revisions/{digest.Hex}/";
        builder.WriteBytes(prefix + "craft_manifest.json", manifest);
        builder.WriteBytes(prefix + "CRAFT.md", document);
        builder.WriteBytes(prefix + "scripts/run.sh", _asset);
        return digest;
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
