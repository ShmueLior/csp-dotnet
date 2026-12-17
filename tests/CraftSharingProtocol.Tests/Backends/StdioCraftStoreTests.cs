using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Backends;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Tests.FileStore;
using CraftSharingProtocol.Transport;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Tests.Backends;

public sealed class StdioCraftStoreTests : IDisposable
{
    private static readonly CraftId _retry = CraftId.Parse("craft_1j9evw7s108eqsv26dtghb6qm7");
    private static readonly CraftId _logger = CraftId.Parse("craft_4a2dfdg1zf8z0bc41zhyx5e31n");
    private static readonly CraftId _revoked = CraftId.Parse("craft_6mv7feb8178ap9hxny3ck4skvj");

    private readonly TempFolder _temp = new();
    private readonly StoreBuilder _builder;
    private readonly FileCraftStore _native;
    private readonly RevisionDigest _retryDigest;
    private readonly RevisionDigest _assetDigest;
    private readonly byte[] _asset = Encoding.UTF8.GetBytes("#!/bin/sh\necho retry\n");

    public StdioCraftStoreTests()
    {
        _builder = new StoreBuilder(_temp.Sub("store"));
        _retryDigest = _builder.Revision(_retry, StoreBuilder.Metadata(_retry, "retry-helper", "Bound retries with backoff.", ["Transient HTTP failures"], ["reliability"]));
        _assetDigest = AssetRevision(_retry);
        _builder.WriteIndex(_retry, StoreBuilder.Index(_retry, _retryDigest, StoreBuilder.Day1, _assetDigest));

        var logger = _builder.Revision(_logger, StoreBuilder.Metadata(_logger, "log-helper", "Structured logging.", ["Logging"], by: ["github.com/bob"]));
        var loggerIndex = StoreBuilder.Index(_logger, logger);
        loggerIndex["deprecated"] = StoreBuilder.Marker("Use something else");
        _builder.WriteIndex(_logger, loggerIndex);

        var revoked = _builder.Revision(_revoked, StoreBuilder.Metadata(_revoked, "leaky-helper", "Leaks secrets."));
        var revokedIndex = StoreBuilder.Index(_revoked, revoked);
        ((JsonObject)revokedIndex["revisions"]![revoked.Value]!)["revoked"] = StoreBuilder.Marker("Leaked a token");
        _builder.WriteIndex(_revoked, revokedIndex);

        _native = new FileCraftStore([_builder.Folder]);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StoreUri Store => _native.Stores[0];

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Start_ChecksDiscovery_AndExposesMethods()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync();

        Assert.Equal("0.19.0", backend.BackendVersion);
        Assert.Contains("crafts/fetch", backend.Methods);
        Assert.Equal(["rpc.discover"], server.Calls);
    }

    [Theory]
    [InlineData("0.18.3")]
    [InlineData("0.20.0")]
    [InlineData("1.19.0")]
    [InlineData("0.19")]
    public async Task Start_RefusesAnotherSpecMinor(string version)
    {
        await using var server = new FileStoreServer(_native, version);

        var ex = await Assert.ThrowsAsync<CraftStoreException>(() => server.ConnectAsync());

        Assert.Equal(CraftStoreErrorCode.Unavailable, ex.Code);
        Assert.Equal("unsupported_spec_version", ex.Reason);
    }

    [Fact]
    public async Task Start_AcceptsAnotherPatch()
    {
        await using var server = new FileStoreServer(_native, "0.19.7");
        await using var backend = await server.ConnectAsync();

        Assert.Equal("0.19.7", backend.BackendVersion);
    }

    [Fact]
    public async Task Start_RequiresTheReadMethods()
    {
        await using var server = new FileStoreServer(_native, methods: ["stores/resolve", "crafts/list", "crafts/fetch"]);

        var ex = await Assert.ThrowsAsync<CraftStoreException>(() => server.ConnectAsync());

        Assert.Contains("crafts/search", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_StoreOutsideRegistration_IsUnsupportedSchemeBeforeDispatch()
    {
        await using var server = new FileStoreServer(_native);

        var ex = await Assert.ThrowsAsync<UnsupportedSchemeException>(() =>
            server.ConnectAsync(FileStoreServer.Registration("csp+https://github.com/"), [Store]));

        Assert.Equal(Store, ex.Store);
        Assert.Empty(server.Calls);
    }

    [Fact]
    public async Task Resolve_ReturnsVerifiedMetadata()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync();

        var metadata = backend.Resolve(Store);

        Assert.Equal(_native.Resolve(Store).Digest, metadata.Digest);
        Assert.Equal(Store.Value, metadata.Uri.Value);
    }

    [Fact]
    public async Task Resolve_WrongDigest_IsInvalidStoredData()
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, _, response) =>
            {
                if (method == "stores/resolve")
                {
                    response["result"]!["store"]!["metadata_digest"] = "sha256:" + new string('0', 64);
                }

                return response;
            },
        };
        await using var backend = await server.ConnectAsync();

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.Resolve(Store)).Code);
    }

    [Fact]
    public async Task Resolve_UriOutsideScope_IsRejected()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync(FileStoreServer.Registration("csp+https://github.com/"));

        var ex = Assert.Throws<CraftStoreException>(() => backend.Resolve(Store));

        Assert.Equal(CraftStoreErrorCode.InvalidParameter, ex.Code);
        Assert.Equal("backend_scope_mismatch", ex.Reason);
        Assert.Equal(["rpc.discover"], server.Calls);
    }

    [Fact]
    public async Task Resolve_ChangedUri_IsConfirmedOnce()
    {
        var alias = StoreUri.Parse(Store.Value + "-alias");
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, p, response) =>
            {
                if (method == "stores/resolve" && p!["store_uri"]!.GetValue<string>() == alias.Value)
                {
                    return new JsonObject { ["result"] = Resolved(_native) };
                }

                return response;
            },
        };
        await using var backend = await server.ConnectAsync();

        var metadata = backend.Resolve(alias);

        Assert.Equal(Store, metadata.Uri);
        Assert.Equal(["rpc.discover", "stores/resolve", "stores/resolve"], server.Calls);
    }

    [Fact]
    public async Task Resolve_BackendError_KeepsCodeAndReason()
    {
        var missing = FileCraftStore.GetStoreUri(_temp.Sub("missing"));
        await using var server = new FileStoreServer(new FileCraftStore([Path.Combine(_temp.Path, "missing")]));
        await using var backend = await server.ConnectAsync();

        Assert.Equal(CraftStoreErrorCode.NotFound, Assert.Throws<CraftStoreException>(() => backend.Resolve(missing)).Code);
    }

    [Fact]
    public async Task List_MatchesNativeReader()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync();

        var entries = backend.List(Store);
        var expected = _native.List(Store);

        Assert.Equal(expected.Select(e => e.PinnedUri), entries.Select(e => e.PinnedUri));
        Assert.Equal(["log-helper", "retry-helper"], entries.Select(e => e.Metadata.Name));
        Assert.True(entries[0].Deprecated);
        Assert.Equal(["github.com/bob"], entries[0].Authors);
        Assert.Equal(LifecycleDecision.AllowedWithWarning, entries[0].Lifecycle.Decision);
    }

    [Fact]
    public async Task List_FollowsCursors()
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, p, response) =>
            {
                if (method != "crafts/list")
                {
                    return response;
                }

                var crafts = response["result"]!["crafts"]!.AsArray();
                var page = p!["cursor"] is null ? 0 : 1;
                var only = crafts[page]!.DeepClone();
                var result = new JsonObject { ["crafts"] = new JsonArray(only) };
                if (page == 0)
                {
                    result["next_cursor"] = "page-2";
                }

                return new JsonObject { ["result"] = result };
            },
        };
        await using var backend = await server.ConnectAsync();

        Assert.Equal(2, backend.List(Store).Count);
        Assert.Equal(2, server.Calls.Count(c => c == "crafts/list"));
    }

    [Fact]
    public async Task List_EntryFromAnotherStore_IsRejected()
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, _, response) =>
            {
                if (method == "crafts/list")
                {
                    var entry = response["result"]!["crafts"]![0]!;
                    entry["uri"] = entry["uri"]!.GetValue<string>().Replace("/store#", "/other#", StringComparison.Ordinal);
                }

                return response;
            },
        };
        await using var backend = await server.ConnectAsync();

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.List(Store)).Code);
    }

    [Fact]
    public async Task List_SkipsRevokedDefaults()
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, _, response) =>
            {
                if (method == "crafts/list")
                {
                    var entry = response["result"]!["crafts"]![0]!.DeepClone();
                    entry["default_revision_revoked"] = true;
                    entry["uri"] = $"{Store}#{_revoked}";
                    response["result"]!["crafts"]!.AsArray().Add(entry);
                }

                return response;
            },
        };
        await using var backend = await server.ConnectAsync();

        Assert.Equal(2, backend.List(Store).Count);
    }

    [Fact]
    public async Task Search_MatchesNativeReader()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync(stores: [Store]);

        foreach (var request in new[]
        {
            new CraftSearchRequest(),
            new CraftSearchRequest { Query = new CraftSearchQuery("helper") },
            new CraftSearchRequest { Query = new CraftSearchQuery("HTTP failures", CraftSearchMatchMode.Phrase) },
            new CraftSearchRequest { Query = new CraftSearchQuery("helper"), Limit = 1 },
            new CraftSearchRequest { Filters = new CraftSearchFilters { Author = "github.com/bob" } },
        })
        {
            var expected = _native.Search(request);
            var actual = backend.Search(request);

            Assert.Equal(expected.Hits.Select(h => h.Craft.PinnedUri), actual.Hits.Select(h => h.Craft.PinnedUri));
            Assert.Equal(expected.Hits.Select(h => h.Matches.Count), actual.Hits.Select(h => h.Matches.Count));
            Assert.Equal(expected.Skipped, actual.Skipped);
            Assert.Empty(actual.Errors);
        }
    }

    [Fact]
    public async Task Search_ValidatesScopeBeforeDispatch()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync(FileStoreServer.Registration(Store.Value + "/"));

        var ex = Assert.Throws<CraftStoreException>(() => backend.Search(new CraftSearchRequest
        {
            StoreUris = [Store, StoreUri.Parse("csp+https://github.com/example/crafts")],
        }));

        Assert.Equal("/store_uris/1", ex.Parameter);
        Assert.Equal(["rpc.discover"], server.Calls);
        Assert.Equal("invalid_choice", Assert.Throws<CraftStoreException>(() => backend.Search(new CraftSearchRequest { Target = CraftSearchTarget.Content })).Reason);
    }

    [Fact]
    public async Task Search_KeepsStoreErrors_AndDropsHitsThatFailVerification()
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, _, response) =>
            {
                if (method == "crafts/search")
                {
                    response["result"]!["hits"]![0]!["craft"]!["revision"]!["metadata"]!["name"] = "renamed";
                    response["result"]!["errors"]!.AsArray().Add(new JsonObject
                    {
                        ["store"] = "csp+file:///elsewhere",
                        ["error"] = new JsonObject { ["code"] = 1003, ["message"] = "PermissionDenied" },
                    });
                }

                return response;
            },
        };
        await using var backend = await server.ConnectAsync();

        var result = backend.Search(new CraftSearchRequest());

        Assert.Empty(result.Hits);
        Assert.False(result.IsComplete);
        Assert.Equal([CraftStoreErrorCode.PermissionDenied, CraftStoreErrorCode.InvalidStoredData], result.Errors.Select(e => e.Code));
        Assert.Equal(Store, result.Errors[1].Store);
    }

    [Fact]
    public async Task Fetch_VerifiesAndAppliesLifecycle()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync();

        var retry = backend.Fetch(CraftUri.Parse($"{Store}#{_retry}"));
        var logger = backend.Fetch(CraftUri.Parse($"{Store}#{_logger}"));
        var pinned = backend.Fetch(CraftUri.Parse($"{Store}#{_retry}@{_assetDigest}"));

        Assert.Equal(_retryDigest, retry.Digest);
        Assert.Equal("Do the thing.\n", retry.Revision.Body);
        Assert.Equal(LifecycleDecision.AllowedWithWarning, logger.Lifecycle.Decision);
        Assert.Equal(_assetDigest, pinned.Digest);
    }

    [Theory]
    [InlineData("manifest")]
    [InlineData("content")]
    [InlineData("metadata")]
    [InlineData("index_digest")]
    [InlineData("digest")]
    [InlineData("index_id")]
    [InlineData("unknown_member")]
    public async Task Fetch_TamperedResponse_IsInvalidStoredData(string part)
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, _, response) =>
            {
                if (method == "crafts/fetch")
                {
                    var craft = response["result"]!["craft"]!;
                    var revision = craft["revision"]!;
                    switch (part)
                    {
                        case "manifest": revision["manifest"]!["craft_document"]!["size"] = 1; break;
                        case "content": revision["content"]!["text"] = "Do another thing.\n"; break;
                        case "metadata": revision["metadata"]!["description"] = "Changed."; break;
                        case "index_digest": craft["index_digest"] = "sha256:" + new string('0', 64); break;
                        case "digest": revision["digest"] = _assetDigest.Value; break;
                        case "index_id": craft["index"]!["id"] = _logger.Value; break;
                        default: craft["extra"] = true; break;
                    }
                }

                return response;
            },
        };
        await using var backend = await server.ConnectAsync();

        var ex = Assert.Throws<CraftStoreException>(() => backend.Fetch(CraftUri.Parse($"{Store}#{_retry}")));

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, ex.Code);
    }

    [Fact]
    public async Task Fetch_RevokedDefault_IsRefusedWithVerdict()
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, _, response) => method == "crafts/fetch" && response["error"] is not null
                ? FileStoreServer.Error(1012, "Revoked", new JsonObject { ["resource"] = new JsonObject { ["kind"] = "revision" } })
                : response,
        };
        await using var backend = await server.ConnectAsync();

        var ex = Assert.Throws<CraftStoreException>(() => backend.Fetch(CraftUri.Parse($"{Store}#{_revoked}")));

        Assert.Equal(CraftStoreErrorCode.Refused, ex.Code);
        Assert.Equal(LifecycleState.Revoked, ex.Lifecycle!.State);
    }

    [Fact]
    public async Task Fetch_Rollback_IsRejectedByConsumerState()
    {
        var older = StoreBuilder.Index(_retry, _retryDigest, StoreBuilder.Day1, _assetDigest);
        var newer = StoreBuilder.Index(_retry, _retryDigest, StoreBuilder.Day2, _assetDigest);
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync();
        var craft = CraftUri.Parse($"{Store}#{_retry}");

        _builder.WriteIndex(_retry, newer);
        backend.Fetch(craft);
        _builder.WriteIndex(_retry, older);

        Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.Fetch(craft)).Code);
    }

    [Fact]
    public async Task Fetch_TransportFailure_IsUnavailable()
    {
        await using var server = new FileStoreServer(_native);
        var backend = await server.ConnectAsync();
        await backend.DisposeAsync();

        Assert.Equal(CraftStoreErrorCode.Unavailable, Assert.Throws<CraftStoreException>(() => backend.Fetch(CraftUri.Parse($"{Store}#{_retry}"))).Code);
    }

    [Theory]
    [InlineData("text", true)]
    [InlineData("base64", true)]
    [InlineData("tampered", false)]
    [InlineData("size", false)]
    [InlineData("noncanonical", false)]
    public async Task FetchAsset_VerifiesInlineBytes(string form, bool valid)
    {
        await using var server = new FileStoreServer(_native)
        {
            Tamper = (method, _, response) =>
            {
                if (method != "crafts/assets/fetch")
                {
                    return response;
                }

                var asset = new JsonObject { ["size"] = _asset.Length };
                switch (form)
                {
                    case "text": asset["text"] = Encoding.UTF8.GetString(_asset); break;
                    case "base64": asset["base64"] = Convert.ToBase64String(_asset); break;
                    case "tampered": asset["text"] = Encoding.UTF8.GetString(_asset).ToUpperInvariant(); break;
                    case "size": asset["size"] = 3; asset["text"] = Encoding.UTF8.GetString(_asset); break;
                    default: asset["base64"] = Convert.ToBase64String(_asset).TrimEnd('=') + "\n"; break;
                }

                return new JsonObject { ["result"] = new JsonObject { ["asset"] = asset } };
            },
        };
        await using var backend = await server.ConnectAsync();
        var pinned = CraftUri.Parse($"{Store}#{_retry}@{_assetDigest}");

        if (valid)
        {
            Assert.Equal(_asset, backend.FetchAsset(pinned, "scripts/run.sh"));
        }
        else
        {
            Assert.Equal(CraftStoreErrorCode.InvalidStoredData, Assert.Throws<CraftStoreException>(() => backend.FetchAsset(pinned, "scripts/run.sh")).Code);
        }
    }

    [Fact]
    public async Task FetchAsset_NeedsPinAndListedPath()
    {
        await using var server = new FileStoreServer(_native);
        await using var backend = await server.ConnectAsync();

        Assert.Equal("craft_uri_revision_required", Assert.Throws<CraftStoreException>(() => backend.FetchAsset(CraftUri.Parse($"{Store}#{_retry}"), "scripts/run.sh")).Reason);
        Assert.Equal(CraftStoreErrorCode.NotFound, Assert.Throws<CraftStoreException>(() => backend.FetchAsset(CraftUri.Parse($"{Store}#{_retry}@{_assetDigest}"), "scripts/other.sh")).Code);
        Assert.DoesNotContain("crafts/assets/fetch", server.Calls);
    }

    [Fact]
    public async Task StartAsync_MissingCommand_IsUnavailable()
    {
        var registration = new StdioBackendRegistration(["csp+file://"], [Path.Combine(_temp.Path, "no-such-backend")]);

        var ex = await Assert.ThrowsAsync<CraftStoreException>(() => StdioCraftStore.StartAsync(registration, cancellationToken: Ct));

        Assert.Equal(CraftStoreErrorCode.Unavailable, ex.Code);
    }

    private static JsonObject Resolved(FileCraftStore store)
    {
        var metadata = store.Resolve(store.Stores[0]);
        return new JsonObject { ["store"] = new JsonObject { ["metadata"] = metadata.ToJsonObject(), ["metadata_digest"] = metadata.Digest.Value } };
    }

    /// <summary>Writes a revision with one executable asset. Asset files are not read by the native reader.</summary>
    private RevisionDigest AssetRevision(CraftId id)
    {
        var metadata = StoreBuilder.Metadata(id, "retry-helper", "Bound retries with backoff.", ["Transient HTTP failures"], ["reliability"]);
        var document = CanonicalCraftDocument.Encode(metadata, "Run the script.\n");
        var manifest = CanonicalJson.Serialize(new JsonObject
        {
            ["csp_spec"] = "0.19.0",
            ["craft_document"] = new JsonObject { ["sha256"] = Hex(document), ["size"] = document.Length },
            ["assets"] = new JsonObject
            {
                ["scripts/run.sh"] = new JsonObject
                {
                    ["sha256"] = Hex(_asset),
                    ["size"] = _asset.Length,
                    ["media_type"] = "text/x-shellscript",
                    ["executable"] = true,
                },
            },
        });
        var digest = RevisionDigest.Parse("sha256:" + Hex(manifest));
        var prefix = $"crafts/{id}/revisions/{digest.Hex}/";
        _builder.WriteBytes(prefix + "craft_manifest.json", manifest);
        _builder.WriteBytes(prefix + "CRAFT.md", document);
        _builder.WriteBytes(prefix + "scripts/run.sh", _asset);
        return digest;
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
