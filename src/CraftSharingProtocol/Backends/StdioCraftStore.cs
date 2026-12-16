using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Model;
using CraftSharingProtocol.Spec;
using CraftSharingProtocol.State;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Backends;

/// <summary>
/// A read-only client for a CSP backend over JSON-RPC stdio, such as the upstream Python file backend.
/// </summary>
/// <remarks>
/// <para>
/// Startup calls <c>rpc.discover</c> and refuses a backend whose <c>info.version</c> is not the implemented spec
/// minor or that does not advertise the required read methods. Every StoreUri is checked against the registration
/// scope before dispatch.
/// </para>
/// <para>
/// Nothing from the backend is trusted. Resolve validates the store metadata, its digest and the canonical URI.
/// Fetch checks the index digest, Craft identity and revision selection, rebuilds and verifies the revision with
/// <see cref="RevisionVerifier.VerifyFetchProjection"/>, records the index in the consumer state and applies the
/// lifecycle policy. List and search entries carry only a name and digest on the wire, so each entry is verified
/// with a pinned fetch before it is returned. Backend failures map to <see cref="CraftStoreException"/>.
/// </para>
/// <para>
/// The synchronous <see cref="ICraftStoreBackend"/> methods block on the connection. Use one instance from one
/// caller at a time.
/// </para>
/// </remarks>
public sealed class StdioCraftStore : ICraftStoreBackend, IAsyncDisposable, IDisposable
{
    /// <summary>The methods a backend must advertise.</summary>
    public static readonly IReadOnlyList<string> RequiredMethods = ["stores/resolve", "crafts/list", "crafts/search", "crafts/fetch", "crafts/assets/fetch"];

    private const string UnsupportedSpecVersion = "unsupported_spec_version";
    private const int MaxListPages = 10_000;
    private static readonly TimeSpan _requestTimeout = TimeSpan.FromMinutes(2);

    private readonly JsonRpcConnection _connection;
    private readonly BackendRegistration _scope;
    private readonly IConsumerStateStore _state;
    private readonly Dictionary<StoreUri, StoreUri> _canonical = [];
    private string _backendVersion = string.Empty;
    private string[] _methods = [];

    private StdioCraftStore(JsonRpcConnection connection, BackendRegistration scope, IReadOnlyList<StoreUri> stores, IConsumerStateStore? consumerState)
    {
        _connection = connection;
        _scope = scope;
        Stores = stores;
        _state = consumerState ?? new InMemoryConsumerStateStore();
    }

    /// <summary>
    /// The default search scope. Empty means the backend's own searchable stores (<c>store_uris</c> omitted).
    /// </summary>
    public IReadOnlyList<StoreUri> Stores { get; }

    /// <summary>The backend's <c>info.version</c> from <c>rpc.discover</c>.</summary>
    public string BackendVersion => _backendVersion;

    /// <summary>The method names the backend advertises.</summary>
    public IReadOnlyList<string> Methods => _methods;

    /// <summary>Starts the registered command and checks <c>rpc.discover</c>.</summary>
    /// <param name="registration">The trusted registration.</param>
    /// <param name="stores">The default search scope, each covered by the registration. <see langword="null"/> or empty searches the backend's stores.</param>
    /// <param name="consumerState">The consumer state used by fetch to reject rollback. Defaults to an in-memory store.</param>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>The connected backend. Dispose it to stop the process.</returns>
    /// <exception cref="UnsupportedSchemeException">A store is outside the registration. Nothing is started.</exception>
    /// <exception cref="CraftStoreException">
    /// <see cref="CraftStoreErrorCode.Unavailable"/> when the process cannot start or discovery fails, with reason
    /// <c>unsupported_spec_version</c> when the backend implements another spec minor.
    /// </exception>
    public static async Task<StdioCraftStore> StartAsync(StdioBackendRegistration registration, IEnumerable<StoreUri>? stores = null, IConsumerStateStore? consumerState = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        var scope = CheckStores(registration, stores);
        var options = new StdioTransportOptions(registration.Command[0]) { WorkingDirectory = registration.WorkingDirectory };
        foreach (var argument in registration.Command.Skip(1))
        {
            options.Arguments.Add(argument);
        }

        StdioTransport transport;
        try
        {
            transport = StdioTransport.Start(options);
        }
        catch (TransportException ex)
        {
            throw new CraftStoreException(CraftStoreErrorCode.Unavailable, "The backend could not start: " + ex.Message, innerException: ex);
        }

        return await ConnectAsync(new JsonRpcConnection(transport), registration, scope, consumerState, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Wraps an open connection and runs discovery. Disposes the connection on failure.</summary>
    internal static async Task<StdioCraftStore> ConnectAsync(JsonRpcConnection connection, BackendRegistration registration, IReadOnlyList<StoreUri> stores, IConsumerStateStore? consumerState, CancellationToken cancellationToken)
    {
        var backend = new StdioCraftStore(connection, registration, stores, consumerState);
        try
        {
            await backend.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            return backend;
        }
        catch
        {
            await backend.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static StoreUri[] CheckStores(BackendRegistration registration, IEnumerable<StoreUri>? stores)
    {
        var list = stores?.ToArray() ?? [];
        foreach (var store in list)
        {
            if (!registration.Covers(store))
            {
                throw new UnsupportedSchemeException(store);
            }
        }

        if (list.Distinct().Count() != list.Length)
        {
            throw new ArgumentException("The stores must be unique.", nameof(stores));
        }

        return list;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// When the backend returns another canonical URI, it is resolved once more and must confirm itself. The
    /// verified identity is remembered for list and fetch.
    /// </remarks>
    public StoreMetadata Resolve(StoreUri store)
    {
        CheckScope(store, "/store_uri");
        var first = ResolveOnce(store);
        if (first.Uri.Value == store.Value)
        {
            Remember(store, first.Uri);
            return first;
        }

        var confirmed = ResolveOnce(first.Uri);
        if (confirmed.Uri.Value != first.Uri.Value)
        {
            throw Invalid($"stores/resolve: the canonical URI {first.Uri} did not confirm itself (got {confirmed.Uri}).");
        }

        Remember(store, confirmed.Uri);
        Remember(confirmed.Uri, confirmed.Uri);
        return confirmed;
    }

    /// <inheritdoc/>
    /// <remarks>Reads every page. Crafts whose default revision is revoked or deleted are not listed.</remarks>
    public IReadOnlyList<CraftListEntry> List(StoreUri store)
    {
        var canonical = Canonical(store);
        var summaries = new List<(CraftUri Uri, RevisionDigest Digest, string Name)>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var parameters = new JsonObject { ["store_uri"] = canonical.Value };
            if (cursor is not null)
            {
                parameters["cursor"] = cursor;
            }

            var result = Object(Call("crafts/list", parameters), "crafts/list result");
            Only(result, "crafts/list result", "crafts", "next_cursor");
            foreach (var item in Array(result["crafts"], "crafts/list crafts"))
            {
                var entry = Object(item, "crafts/list entry");
                Only(entry, "crafts/list entry", "uri", "browser_url", "revision", "updated_at", "deprecated", "default_revision_revoked");
                var uri = UnpinnedUri(entry["uri"], "crafts/list entry uri");
                if (uri.Store.Value != canonical.Value)
                {
                    throw Invalid($"crafts/list: {uri} is not in the canonical store {canonical}.");
                }

                var (digest, name) = Summary(entry["revision"], "crafts/list entry revision");
                if (!Boolean(entry["default_revision_revoked"], "crafts/list default_revision_revoked"))
                {
                    summaries.Add((uri, digest, name));
                }
            }

            cursor = result["next_cursor"] is null ? null : Text(result["next_cursor"], "crafts/list next_cursor");
            if (++pages > MaxListPages)
            {
                throw Invalid("crafts/list: too many pages.");
            }
        }
        while (cursor is not null);

        if (summaries.Select(s => s.Uri).Distinct().Count() != summaries.Count)
        {
            throw Invalid("crafts/list: an entry is listed twice.");
        }

        var entries = new List<CraftListEntry>();
        foreach (var (uri, digest, name) in summaries)
        {
            if (VerifyEntry(uri, digest, name) is { } entry)
            {
                entries.Add(entry);
            }
        }

        entries.Sort((a, b) =>
        {
            var order = MetadataSearch.CompareCodePoints(a.Metadata.Name, b.Metadata.Name);
            return order != 0 ? order : string.CompareOrdinal(a.Uri.Id.Value, b.Uri.Id.Value);
        });
        return entries;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Hits keep the backend's ranking. A hit that fails verification discards the hits of its store and is
    /// reported in <see cref="CraftSearchResult.Errors"/>.
    /// </remarks>
    public CraftSearchResult Search(CraftSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Target != CraftSearchTarget.Metadata)
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidParameter, "Only metadata search is supported.", "/target", "invalid_choice");
        }

        if (request.Limit is < 1 or > MetadataSearch.MaxLimit)
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidParameter, "The limit must be 1 to 1000.", "/limit");
        }

        var scope = ValidateScope(request.StoreUris);
        MetadataSearch.ValidateFilters(request.Filters);
        if (request.Query is not null)
        {
            MetadataSearch.Prepare(request.Query);
        }

        var result = Object(Call("crafts/search", SearchParameters(request, scope)), "crafts/search result");
        Only(result, "crafts/search result", "hits", "skipped", "errors");

        var skipped = new List<string>();
        foreach (var item in Array(result["skipped"], "crafts/search skipped"))
        {
            skipped.Add(Text(Object(item, "crafts/search skipped item")["reason"], "crafts/search skipped reason"));
        }

        var errors = new List<CraftSearchFailure>();
        foreach (var item in Array(result["errors"], "crafts/search errors"))
        {
            errors.Add(Failure(Object(item, "crafts/search error")));
        }

        var hits = new List<(StoreUri Store, CraftUri Uri, RevisionDigest Digest, string Name, CraftMetadataMatch[] Matches, bool Truncated)>();
        foreach (var item in Array(result["hits"], "crafts/search hits"))
        {
            var hit = Object(item, "crafts/search hit");
            Only(hit, "crafts/search hit", "craft", "matches", "matches_truncated");
            var craft = Object(hit["craft"], "crafts/search hit craft");
            Only(craft, "crafts/search hit craft", "uri", "revision", "updated_at", "deprecated", "browser_url");
            var uri = UnpinnedUri(craft["uri"], "crafts/search hit uri");
            if (!_scope.Covers(uri.Store) || (scope.Count > 0 && !scope.Contains(uri.Store)))
            {
                throw Invalid($"crafts/search: the hit {uri} is outside the requested scope.");
            }

            var (digest, name) = Summary(craft["revision"], "crafts/search hit revision");
            var truncated = Boolean(hit["matches_truncated"], "crafts/search matches_truncated");
            var matches = new List<CraftMetadataMatch>();
            foreach (var match in Array(hit["matches"], "crafts/search matches"))
            {
                var evidence = Object(match, "crafts/search match");
                if (evidence["field"] is null)
                {
                    truncated = true;
                    continue;
                }

                matches.Add(new CraftMetadataMatch(Text(evidence["field"], "crafts/search match field"), Text(evidence["text"], "crafts/search match text")));
            }

            hits.Add((uri.Store, uri, digest, name, [.. matches], truncated));
        }

        if (hits.Select(h => h.Uri).Distinct().Count() != hits.Count)
        {
            throw Invalid("crafts/search: a hit is returned twice.");
        }

        var verified = new List<CraftSearchHit>();
        var failed = new HashSet<StoreUri>(errors.Select(e => e.Store));
        foreach (var hit in hits)
        {
            if (failed.Contains(hit.Store))
            {
                continue;
            }

            try
            {
                if (VerifyEntry(hit.Uri, hit.Digest, hit.Name) is { } entry)
                {
                    verified.Add(new CraftSearchHit(entry, hit.Matches, hit.Truncated));
                }
            }
            catch (CraftStoreException ex)
            {
                failed.Add(hit.Store);
                verified.RemoveAll(h => h.Craft.Uri.Store == hit.Store);
                errors.Add(new CraftSearchFailure(hit.Store, ex.Code, ex.Message));
            }
        }

        return new CraftSearchResult(verified, skipped, errors);
    }

    /// <inheritdoc/>
    /// <exception cref="CraftStoreException">
    /// <see cref="CraftStoreErrorCode.Refused"/> for a revoked or deleted revision or a deleted Craft, with the verdict.
    /// A refused revision is never replaced by another revision or cached content.
    /// </exception>
    public CraftFetchResult Fetch(CraftUri craft)
    {
        var canonical = Canonical(craft.Store);
        var (index, revision) = FetchVerified(OnStore(craft, canonical));
        var accepted = _state.ObserveIndex(canonical, index);
        if (!accepted.Accepted)
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidStoredData, $"The Craft index was rejected ({accepted.Fault}): {accepted.Message}");
        }

        var verdict = LifecyclePolicy.ForAdoption(canonical, index, revision.Manifest.Digest);
        if (verdict.Decision is LifecycleDecision.Refused or LifecycleDecision.Disabled)
        {
            throw Refused(verdict);
        }

        return new CraftFetchResult(craft, index, revision, verdict);
    }

    /// <summary>
    /// Fetches one asset of a pinned revision inline (<c>crafts/assets/fetch</c>) and verifies its size, SHA-256
    /// and executable state against the verified manifest.
    /// </summary>
    /// <param name="craft">A pinned CraftUri.</param>
    /// <param name="path">The asset path relative to the revision root.</param>
    /// <returns>The verified bytes.</returns>
    /// <exception cref="CraftStoreException">The request is invalid, the revision is refused, or the asset fails verification.</exception>
    public byte[] FetchAsset(CraftUri craft, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!craft.IsPinned)
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidParameter, "Asset fetch needs a pinned CraftUri.", "/craft_uri", "craft_uri_revision_required");
        }

        var manifest = Fetch(craft).Revision.Manifest;
        if (!manifest.Manifest.Assets.TryGetValue(path, out var declared))
        {
            throw new CraftStoreException(CraftStoreErrorCode.NotFound, $"'{path}' is not an asset of {craft}.", "/path");
        }

        var parameters = new JsonObject
        {
            ["craft_uri"] = OnStore(craft, Canonical(craft.Store)).Value,
            ["path"] = path,
            ["accept"] = new JsonArray("text", "base64"),
        };
        var result = Object(Call("crafts/assets/fetch", parameters), "crafts/assets/fetch result");
        Only(result, "crafts/assets/fetch result", "asset");
        var asset = Object(result["asset"], "crafts/assets/fetch asset");
        Only(asset, "crafts/assets/fetch asset", "size", "text", "base64");
        byte[] bytes;
        if (asset["text"] is { } text && asset["base64"] is null)
        {
            bytes = Encoding.UTF8.GetBytes(Text(text, "crafts/assets/fetch text"));
        }
        else if (asset["base64"] is { } base64 && asset["text"] is null)
        {
            var encoded = Text(base64, "crafts/assets/fetch base64");
            try
            {
                bytes = Convert.FromBase64String(encoded);
            }
            catch (FormatException ex)
            {
                throw Invalid("crafts/assets/fetch: base64 is invalid.", ex);
            }

            if (Convert.ToBase64String(bytes) != encoded)
            {
                throw Invalid("crafts/assets/fetch: base64 is not canonical.");
            }
        }
        else
        {
            throw Invalid("crafts/assets/fetch: the asset must carry exactly one of text or base64.");
        }

        if (Integer(asset["size"], "crafts/assets/fetch size") != bytes.Length)
        {
            throw Invalid("crafts/assets/fetch: size does not match the content.");
        }

        try
        {
            manifest.VerifyAsset(path, bytes, declared.Executable);
        }
        catch (RevisionVerificationException ex)
        {
            throw Invalid($"crafts/assets/fetch: '{path}' failed verification: {(ex.Errors.Count > 0 ? ex.Errors[0].Message : ex.Message)}", ex);
        }

        return bytes;
    }

    /// <summary>Closes the connection and stops the backend process.</summary>
    /// <returns>A task that completes when the backend is closed.</returns>
    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    /// <summary>Closes the connection and stops the backend process.</summary>
    public void Dispose() => _connection.DisposeAsync().AsTask().GetAwaiter().GetResult();

    private static CraftUri OnStore(CraftUri craft, StoreUri store)
    {
        if (craft.Store.Value == store.Value)
        {
            return craft;
        }

        var moved = CraftUri.Parse($"{store}#{craft.Id}");
        return craft.Revision is { } revision ? moved.Pin(revision) : moved;
    }

    private async Task DiscoverAsync(CancellationToken cancellationToken)
    {
        var document = Object(await CallAsync("rpc.discover", null, cancellationToken).ConfigureAwait(false), "rpc.discover result");
        var info = Object(document["info"], "rpc.discover info");
        var version = Text(info["version"], "rpc.discover info.version");
        if (!SameMinor(version, CspSpecification.Version))
        {
            throw new CraftStoreException(
                CraftStoreErrorCode.Unavailable,
                $"The backend implements CSP {version}; this client implements {CspSpecification.Version} and needs the same minor version.",
                reason: UnsupportedSpecVersion);
        }

        var methods = Array(document["methods"], "rpc.discover methods")
            .Select(m => Text(Object(m, "rpc.discover method")["name"], "rpc.discover method name"))
            .ToArray();
        var missing = RequiredMethods.Where(m => !methods.Contains(m, StringComparer.Ordinal)).ToArray();
        if (missing.Length > 0)
        {
            throw new CraftStoreException(CraftStoreErrorCode.Unavailable, "The backend does not advertise " + string.Join(", ", missing) + ".");
        }

        _backendVersion = version;
        _methods = methods;
    }

    /// <summary>Compares MAJOR.MINOR. Before 1.0.0 a minor change is incompatible.</summary>
    internal static bool SameMinor(string version, string implemented)
    {
        var a = version.Split('.');
        var b = implemented.Split('.');
        return a.Length == 3 && a.All(p => p.Length > 0 && p.All(char.IsAsciiDigit)) && a[0] == b[0] && a[1] == b[1];
    }

    private StoreMetadata ResolveOnce(StoreUri store)
    {
        var result = Object(Call("stores/resolve", new JsonObject { ["store_uri"] = store.Value }), "stores/resolve result");
        Only(result, "stores/resolve result", "store");
        var resolved = Object(result["store"], "stores/resolve store");
        Only(resolved, "stores/resolve store", "metadata", "metadata_digest", "audience", "browser_url");
        var json = (JsonObject)Object(resolved["metadata"], "stores/resolve metadata").DeepClone();

        // Structured metadata on the wire may omit csp_spec; it is outside the metadata digest.
        json.TryAdd("csp_spec", CspSpecification.Version);
        if (!StoreMetadata.TryParse(json, out var metadata, out var errors))
        {
            throw Invalid("stores/resolve: the store metadata is invalid: " + First(errors));
        }

        if (metadata.Digest.Value != Text(resolved["metadata_digest"], "stores/resolve metadata_digest"))
        {
            throw Invalid("stores/resolve: metadata_digest does not match the metadata.");
        }

        if (!_scope.Covers(metadata.Uri))
        {
            throw Invalid($"stores/resolve: the canonical URI {metadata.Uri} is outside the registration scope.");
        }

        return metadata;
    }

    private void Remember(StoreUri requested, StoreUri canonical)
    {
        lock (_canonical)
        {
            _canonical[requested] = canonical;
        }
    }

    private StoreUri Canonical(StoreUri store)
    {
        CheckScope(store, "/store_uri");
        lock (_canonical)
        {
            if (_canonical.TryGetValue(store, out var known))
            {
                return known;
            }
        }

        return Resolve(store).Uri;
    }

    private void CheckScope(StoreUri store, string parameter)
    {
        if (!_scope.Covers(store))
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidParameter, $"{store} is outside the backend registration.", parameter, "backend_scope_mismatch");
        }
    }

    private List<StoreUri> ValidateScope(IReadOnlyList<StoreUri>? requested)
    {
        if (requested is null)
        {
            return [.. Stores];
        }

        if (requested.Count == 0 || requested.Distinct().Count() != requested.Count)
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidParameter, "store_uris must be nonempty and unique.", "/store_uris");
        }

        for (var i = 0; i < requested.Count; i++)
        {
            CheckScope(requested[i], $"/store_uris/{i}");
        }

        return [.. requested];
    }

    private static JsonObject SearchParameters(CraftSearchRequest request, List<StoreUri> scope)
    {
        var parameters = new JsonObject();
        if (request.Query is { } query)
        {
            parameters["query"] = new JsonObject
            {
                ["text"] = query.Text,
                ["match"] = query.Match == CraftSearchMatchMode.Phrase ? "phrase" : "keywords",
                ["case_sensitive"] = query.CaseSensitive,
            };
        }

        if (scope.Count > 0)
        {
            parameters["store_uris"] = new JsonArray([.. scope.Select(s => (JsonNode?)JsonValue.Create(s.Value))]);
        }

        parameters["target"] = "metadata";
        if (request.Filters is { } filters)
        {
            var json = new JsonObject();
            if (filters.Id is { } id)
            {
                json["id"] = id.Value;
            }

            if (filters.Author is { } author)
            {
                json["author"] = author;
            }

            if (filters.Kind is { } kind)
            {
                json["kind"] = kind;
            }

            if (filters.Tag is { } tag)
            {
                json["tag"] = tag;
            }

            parameters["filters"] = json;
        }

        parameters["limit"] = request.Limit;
        return parameters;
    }

    private static CraftSearchFailure Failure(JsonObject item)
    {
        Only(item, "crafts/search error", "store", "error");
        var error = Object(item["error"], "crafts/search error object");
        var code = Integer(error["code"], "crafts/search error code");
        var message = error["message"] is { } m ? Text(m, "crafts/search error message") : string.Empty;

        // A failure without a store is backend-wide; it is reported with the default StoreUri.
        var store = default(StoreUri);
        if (item["store"] is { } storeNode && !StoreUri.TryParse(Text(storeNode, "crafts/search error store"), out store))
        {
            throw Invalid("crafts/search: an error names an invalid store.");
        }

        var mapped = code switch
        {
            NotFoundException.ErrorCode => CraftStoreErrorCode.NotFound,
            PermissionDeniedException.ErrorCode => CraftStoreErrorCode.PermissionDenied,
            InvalidStoredDataException.ErrorCode => CraftStoreErrorCode.InvalidStoredData,
            _ => CraftStoreErrorCode.Unavailable,
        };
        return new CraftSearchFailure(store, mapped, message);
    }

    /// <summary>Verifies a list or search entry with a pinned fetch. Returns <see langword="null"/> for an entry discovery refuses.</summary>
    private CraftListEntry? VerifyEntry(CraftUri uri, RevisionDigest digest, string name)
    {
        var (index, revision) = FetchVerified(uri.Pin(digest));
        if (index.DefaultRevisionDigest != digest)
        {
            throw Invalid($"{uri}: the listed revision {digest} is not the default revision {index.DefaultRevisionDigest}.");
        }

        if (revision.Metadata.Name != name)
        {
            throw Invalid($"{uri}: the listed name '{name}' does not match the verified metadata.");
        }

        var verdict = LifecyclePolicy.ForDiscovery(uri.Store, index);
        if (verdict.Decision == LifecycleDecision.Refused)
        {
            return null;
        }

        var authors = revision.Metadata.Provenance.Select(p => p.By).Distinct(StringComparer.Ordinal).ToArray();
        return new CraftListEntry(uri, digest, revision.Metadata, authors, index.UpdatedAt, verdict);
    }

    /// <summary>Calls <c>crafts/fetch</c> and runs client verification steps 1 to 3.</summary>
    private (CraftIndex Index, VerifiedRevision Revision) FetchVerified(CraftUri craft)
    {
        var result = Object(Call("crafts/fetch", new JsonObject { ["craft_uri"] = craft.Value }), "crafts/fetch result");
        Only(result, "crafts/fetch result", "craft");
        var body = Object(result["craft"], "crafts/fetch craft");
        Only(body, "crafts/fetch craft", "revision", "index", "index_digest", "browser_url");

        var indexJson = Object(body["index"], "crafts/fetch index");
        if (!CraftIndex.TryParse(indexJson, out var index, out var errors))
        {
            throw Invalid("crafts/fetch: the Craft index is invalid: " + First(errors));
        }

        if (index.Id != craft.Id)
        {
            throw Invalid($"crafts/fetch: the index is for {index.Id}, not {craft.Id}.");
        }

        RevisionDigest indexDigest;
        try
        {
            indexDigest = CanonicalJson.Sha256Digest(indexJson);
        }
        catch (ArgumentException ex)
        {
            throw Invalid("crafts/fetch: the index cannot be encoded as RFC 8785 JSON.", ex);
        }

        if (indexDigest.Value != Text(body["index_digest"], "crafts/fetch index_digest"))
        {
            throw Invalid("crafts/fetch: index_digest does not match the index.");
        }

        var revision = Object(body["revision"], "crafts/fetch revision");
        Only(revision, "crafts/fetch revision", "digest", "manifest", "metadata", "content");
        var selected = craft.Revision ?? index.DefaultRevisionDigest;
        if (Digest(revision["digest"], "crafts/fetch revision digest") != selected)
        {
            throw Invalid($"crafts/fetch: the backend returned another revision than {selected}.");
        }

        if (!index.Revisions.ContainsKey(selected))
        {
            throw Invalid($"crafts/fetch: the index does not list {selected}.");
        }

        var content = Object(revision["content"], "crafts/fetch content");
        Only(content, "crafts/fetch content", "text");
        try
        {
            var verified = RevisionVerifier.VerifyFetchProjection(
                Object(revision["manifest"], "crafts/fetch manifest"),
                Object(revision["metadata"], "crafts/fetch metadata"),
                Text(content["text"], "crafts/fetch content text"),
                selected,
                craft.Id);
            return (index, verified);
        }
        catch (RevisionVerificationException ex)
        {
            throw Invalid($"crafts/fetch: {ex.Step} verification failed for {selected}: {First(ex.Errors)}", ex);
        }
    }

    private JsonNode? Call(string method, JsonObject? parameters) =>
        CallAsync(method, parameters, CancellationToken.None).GetAwaiter().GetResult();

    private async Task<JsonNode?> CallAsync(string method, JsonObject? parameters, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_requestTimeout);
        try
        {
            return await _connection.InvokeAsync(method, parameters, timeout.Token).ConfigureAwait(false);
        }
        catch (JsonRpcErrorException ex)
        {
            throw Map(method, ex);
        }
        catch (TransportException ex)
        {
            throw new CraftStoreException(CraftStoreErrorCode.Unavailable, $"{method}: the backend transport failed ({ex.Reason}): {ex.Message}", innerException: ex);
        }
        catch (JsonRpcProtocolException ex)
        {
            throw new CraftStoreException(CraftStoreErrorCode.Unavailable, $"{method}: the backend broke the protocol: {ex.Message}", innerException: ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CraftStoreException(CraftStoreErrorCode.Unavailable, $"{method}: the backend did not answer in time.", innerException: ex);
        }
    }

    private static CraftStoreException Map(string method, JsonRpcErrorException ex)
    {
        var data = ex.ErrorData as JsonObject;
        var reason = data?["reason"] is JsonValue r && r.GetValueKind() == JsonValueKind.String ? r.GetValue<string>() : null;
        var parameter = data?["parameter"] is JsonValue p && p.GetValueKind() == JsonValueKind.String ? p.GetValue<string>() : null;
        var message = $"{method}: {ex.ErrorName}: {ex.RpcMessage}";
        return ex switch
        {
            InvalidParameterException => new(CraftStoreErrorCode.InvalidParameter, message, parameter, reason, innerException: ex),
            NotFoundException => new(CraftStoreErrorCode.NotFound, message, parameter, reason, innerException: ex),
            PermissionDeniedException or UnauthenticatedException => new(CraftStoreErrorCode.PermissionDenied, message, parameter, reason, innerException: ex),
            InvalidStoredDataException => new(CraftStoreErrorCode.InvalidStoredData, message, parameter, reason, innerException: ex),
            DeletedException => new(CraftStoreErrorCode.Refused, LifecycleLabels.Deleted, parameter, reason,
                new LifecycleVerdict(LifecycleDecision.Refused, LifecycleState.Deleted, null, [], LifecycleLabels.Deleted, [], rankBelowActive: false), ex),
            RevokedException => new(CraftStoreErrorCode.Refused, LifecycleLabels.Revoked, parameter, reason,
                new LifecycleVerdict(LifecycleDecision.Refused, LifecycleState.Revoked, null, [], LifecycleLabels.Revoked, [], rankBelowActive: false), ex),
            _ => new(CraftStoreErrorCode.Unavailable, message, parameter, reason, innerException: ex),
        };
    }

    private static CraftStoreException Refused(LifecycleVerdict verdict) =>
        new(CraftStoreErrorCode.Refused, verdict.Label ?? "The lifecycle policy refuses this revision.", lifecycle: verdict);

    private static CraftStoreException Invalid(string message, Exception? inner = null) =>
        new(CraftStoreErrorCode.InvalidStoredData, message, innerException: inner);

    private static string First(IReadOnlyList<ValidationError> errors) => errors.Count > 0 ? errors[0].Message : "unknown error";

    private static (RevisionDigest Digest, string Name) Summary(JsonNode? node, string what)
    {
        var revision = Object(node, what);
        var metadata = Object(revision["metadata"], what + " metadata");
        return (Digest(revision["digest"], what + " digest"), Text(metadata["name"], what + " name"));
    }

    private static CraftUri UnpinnedUri(JsonNode? node, string what) =>
        CraftUri.TryParse(Text(node, what), out var uri) && !uri.IsPinned
            ? uri
            : throw Invalid($"{what} is not an unpinned CraftUri.");

    private static RevisionDigest Digest(JsonNode? node, string what) =>
        RevisionDigest.TryParse(Text(node, what), out var digest) ? digest : throw Invalid($"{what} is not a revision digest.");

    private static JsonObject Object(JsonNode? node, string what) =>
        node as JsonObject ?? throw Invalid($"The backend response is malformed: {what} must be an object.");

    private static JsonArray Array(JsonNode? node, string what) =>
        node as JsonArray ?? throw Invalid($"The backend response is malformed: {what} must be an array.");

    private static string Text(JsonNode? node, string what) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : throw Invalid($"The backend response is malformed: {what} must be a string.");

    private static bool Boolean(JsonNode? node, string what) => node?.GetValueKind() switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw Invalid($"The backend response is malformed: {what} must be a boolean."),
    };

    private static long Integer(JsonNode? node, string what) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<long>(out var number)
            ? number
            : throw Invalid($"The backend response is malformed: {what} must be an integer.");

    private static void Only(JsonObject obj, string what, params string[] allowed)
    {
        foreach (var (key, _) in obj)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw Invalid(string.Format(CultureInfo.InvariantCulture, "The backend response is malformed: {0} has an unknown member '{1}'.", what, key));
            }
        }
    }
}
