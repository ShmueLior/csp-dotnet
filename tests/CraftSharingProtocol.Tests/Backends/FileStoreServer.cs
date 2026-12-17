using System.Text.Json.Nodes;
using CraftSharingProtocol.Backends;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Tests.Transport;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Tests.Backends;

/// <summary>
/// An in-process stdio backend that serves a <see cref="FileCraftStore"/> in the OpenRPC wire format.
/// <see cref="Tamper"/> rewrites a response before it is sent, to test client verification.
/// </summary>
internal sealed class FileStoreServer : IAsyncDisposable
{
    private readonly PipePair _pair = new(1 << 22);
    private readonly FileCraftStore _store;
    private readonly Task _loop;

    public FileStoreServer(FileCraftStore store, string version = "0.19.0", string[]? methods = null)
    {
        _store = store;
        Version = version;
        Methods = methods ?? [.. StdioCraftStore.RequiredMethods];
        _loop = Task.Run(RunAsync);
    }

    public string Version { get; }

    public string[] Methods { get; }

    /// <summary>Called with the method, the params and the response object; returns the response to send.</summary>
    public Func<string, JsonObject?, JsonObject, JsonObject>? Tamper { get; set; }

    public List<string> Calls { get; } = [];

    public static StdioBackendRegistration Registration(params string[] prefixes) =>
        new(prefixes.Length == 0 ? ["csp+file://"] : prefixes, ["in-process"]);

    public async Task<StdioCraftStore> ConnectAsync(StdioBackendRegistration? registration = null, IEnumerable<StoreUri>? stores = null)
    {
        registration ??= Registration();
        return await StdioCraftStore.ConnectAsync(
            new JsonRpcConnection(_pair.Transport), registration, StdioCraftStore.CheckStores(registration, stores), null, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _pair.DisposeAsync();
        try
        {
            await _loop;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    public static JsonObject Error(int code, string message, JsonObject? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null)
        {
            error["data"] = data;
        }

        return new JsonObject { ["error"] = error };
    }

    public static JsonObject Entry(CraftListEntry entry) => new()
    {
        ["uri"] = entry.Uri.Value,
        ["revision"] = new JsonObject
        {
            ["digest"] = entry.Revision.Value,
            ["metadata"] = new JsonObject { ["name"] = entry.Metadata.Name, ["kinds"] = Strings(entry.Metadata.Kinds) },
        },
        ["updated_at"] = entry.UpdatedAt.ToString(),
        ["deprecated"] = entry.Deprecated,
        ["default_revision_revoked"] = false,
    };

    private static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    private async Task RunAsync()
    {
        while (true)
        {
            JsonObject request;
            try
            {
                request = await _pair.ReadRequestAsync();
            }
            catch (Exception ex) when (ex is EndOfStreamException or IOException or ObjectDisposedException)
            {
                return;
            }

            var method = request["method"]!.GetValue<string>();
            var parameters = request["params"] as JsonObject;
            lock (Calls)
            {
                Calls.Add(method);
            }

            JsonObject response;
            try
            {
                response = new JsonObject { ["result"] = Dispatch(method, parameters) };
            }
            catch (CraftStoreException ex)
            {
                response = Error(Code(ex.Code), ex.Message, ex.Reason is null ? null : new JsonObject { ["reason"] = ex.Reason });
            }

            response = Tamper?.Invoke(method, parameters, response) ?? response;
            response["jsonrpc"] = "2.0";
            response["id"] = request["id"]!.DeepClone();
            await _pair.WriteAsync(response.ToJsonString() + "\n");
        }
    }

    private static int Code(CraftStoreErrorCode code) => code switch
    {
        CraftStoreErrorCode.InvalidParameter => InvalidParameterException.ErrorCode,
        CraftStoreErrorCode.NotFound => NotFoundException.ErrorCode,
        CraftStoreErrorCode.InvalidStoredData => InvalidStoredDataException.ErrorCode,
        CraftStoreErrorCode.PermissionDenied => PermissionDeniedException.ErrorCode,
        CraftStoreErrorCode.Refused => RevokedException.ErrorCode,
        _ => UnavailableException.ErrorCode,
    };

    private JsonObject Dispatch(string method, JsonObject? p)
    {
        switch (method)
        {
            case "rpc.discover":
                return new JsonObject
                {
                    ["openrpc"] = "1.4.1",
                    ["info"] = new JsonObject { ["title"] = "in-process", ["version"] = Version },
                    ["methods"] = new JsonArray([.. Methods.Select(m => (JsonNode?)new JsonObject { ["name"] = m, ["params"] = new JsonArray() })]),
                };
            case "stores/resolve":
                var metadata = _store.Resolve(StoreUri.Parse(p!["store_uri"]!.GetValue<string>()));
                var json = metadata.ToJsonObject();
                json.Remove("csp_spec");
                return new JsonObject { ["store"] = new JsonObject { ["metadata"] = json, ["metadata_digest"] = metadata.Digest.Value } };
            case "crafts/list":
                var entries = _store.List(StoreUri.Parse(p!["store_uri"]!.GetValue<string>()));
                return new JsonObject { ["crafts"] = new JsonArray([.. entries.Select(e => (JsonNode?)Entry(e))]) };
            case "crafts/search":
                return Search(p!);
            case "crafts/fetch":
                var fetched = _store.Fetch(CraftUri.Parse(p!["craft_uri"]!.GetValue<string>()));
                var index = fetched.Index.ToJsonObject();
                return new JsonObject
                {
                    ["craft"] = new JsonObject
                    {
                        ["revision"] = new JsonObject
                        {
                            ["digest"] = fetched.Digest.Value,
                            ["manifest"] = fetched.Revision.Manifest.Manifest.ToJsonObject(),
                            ["metadata"] = fetched.Revision.Metadata.ToJsonObject(),
                            ["content"] = new JsonObject { ["text"] = fetched.Revision.Body },
                        },
                        ["index"] = index,
                        ["index_digest"] = CanonicalJson.Sha256Digest(index).Value,
                    },
                };
            default:
                throw new CraftStoreException(CraftStoreErrorCode.Unavailable, "Not served in-process: " + method);
        }
    }

    private JsonObject Search(JsonObject p)
    {
        var query = p["query"] is JsonObject q
            ? new CraftSearchQuery(
                q["text"]!.GetValue<string>(),
                q["match"]?.GetValue<string>() == "phrase" ? CraftSearchMatchMode.Phrase : CraftSearchMatchMode.Keywords,
                q["case_sensitive"]?.GetValue<bool>() ?? false)
            : null;
        var filters = p["filters"] is JsonObject f
            ? new CraftSearchFilters
            {
                Id = f["id"] is { } id ? CraftId.Parse(id.GetValue<string>()) : null,
                Author = f["author"]?.GetValue<string>(),
                Kind = f["kind"]?.GetValue<string>(),
                Tag = f["tag"]?.GetValue<string>(),
            }
            : null;
        var result = _store.Search(new CraftSearchRequest
        {
            Query = query,
            Filters = filters,
            StoreUris = p["store_uris"] is JsonArray stores ? [.. stores.Select(s => StoreUri.Parse(s!.GetValue<string>()))] : null,
            Limit = p["limit"]?.GetValue<int>() ?? 100,
        });
        return new JsonObject
        {
            ["hits"] = new JsonArray([.. result.Hits.Select(h => (JsonNode?)new JsonObject
            {
                ["craft"] = new JsonObject
                {
                    ["uri"] = h.Craft.Uri.Value,
                    ["revision"] = new JsonObject
                    {
                        ["digest"] = h.Craft.Revision.Value,
                        ["metadata"] = new JsonObject
                        {
                            ["name"] = h.Craft.Metadata.Name,
                            ["description"] = h.Craft.Metadata.Description,
                            ["kinds"] = Strings(h.Craft.Metadata.Kinds),
                        },
                        ["authors"] = Strings(h.Craft.Authors),
                    },
                    ["updated_at"] = h.Craft.UpdatedAt.ToString(),
                    ["deprecated"] = h.Craft.Deprecated,
                },
                ["matches"] = new JsonArray([.. h.Matches.Select(m => (JsonNode?)new JsonObject { ["field"] = m.Field, ["text"] = m.Text })]),
                ["matches_truncated"] = h.MatchesTruncated,
            })]),
            ["skipped"] = new JsonArray([.. result.Skipped.Select(s => (JsonNode?)new JsonObject { ["reason"] = s })]),
            ["errors"] = new JsonArray([.. result.Errors.Select(e => (JsonNode?)new JsonObject
            {
                ["store"] = e.Store.Value,
                ["error"] = new JsonObject { ["code"] = Code(e.Code), ["message"] = e.Message },
            })]),
        };
    }
}
