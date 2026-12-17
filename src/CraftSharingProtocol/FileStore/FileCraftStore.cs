using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Lifecycle;
using CraftSharingProtocol.Model;
using CraftSharingProtocol.State;

namespace CraftSharingProtocol.FileStore;

/// <summary>
/// A read-only backend for local <c>csp+file</c> stores in the standard <c>.csp_store/</c> file representation
/// (data-model 5.2), on Windows, macOS and Linux.
/// </summary>
/// <remarks>
/// <para>
/// Only stores registered in the constructor are served. A registration is either the store folder that contains
/// <c>.csp_store/</c> or the <c>.csp_store/</c> directory itself. The canonical StoreUri is <c>csp+file://</c>
/// followed by the full path of the store folder as given (for example <c>csp+file:///srv/crafts</c> or
/// <c>csp+file:///C:/crafts</c>), and the store's <c>csp_store.json</c> must carry exactly that URI.
/// </para>
/// <para>
/// Every file is read through the safe file access layer: no links are followed and each read is bounded.
/// Revision files are verified against the selected digest before anything from them is parsed or returned.
/// <c>crafts_catalog.json</c>, <c>README.md</c> and unrecognized objects are ignored. No locks are taken.
/// </para>
/// </remarks>
public sealed class FileCraftStore : ICraftStoreBackend
{
    /// <summary>The store root directory name, <c>.csp_store</c>.</summary>
    public const string StoreDirectory = ".csp_store";

    private const string MetadataFile = "csp_store.json";
    private const string IndexFile = "craft_index.json";
    private const int MaxMetadataBytes = 1_048_576;
    private const int MaxIndexBytes = 16_777_216;

    private readonly Dictionary<StoreUri, string> _roots = [];
    private readonly IConsumerStateStore _state;

    /// <summary>Registers trusted local stores.</summary>
    /// <param name="storePaths">Store folders, or their <c>.csp_store/</c> directories.</param>
    /// <param name="consumerState">The consumer state used by fetch to reject rollback. Defaults to an in-memory store.</param>
    /// <exception cref="ArgumentException">A path cannot be expressed as a <c>csp+file</c> StoreUri, or two paths name one store.</exception>
    public FileCraftStore(IEnumerable<string> storePaths, IConsumerStateStore? consumerState = null)
    {
        ArgumentNullException.ThrowIfNull(storePaths);
        var stores = new List<StoreUri>();
        foreach (var path in storePaths)
        {
            var (uri, root) = Locate(path);
            if (!_roots.TryAdd(uri, root))
            {
                throw new ArgumentException($"The store {uri} is registered twice.", nameof(storePaths));
            }

            stores.Add(uri);
        }

        Stores = stores;
        _state = consumerState ?? new InMemoryConsumerStateStore();
    }

    /// <inheritdoc/>
    public IReadOnlyList<StoreUri> Stores { get; }

    /// <summary>Returns the canonical StoreUri of a store folder or <c>.csp_store/</c> directory.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The canonical StoreUri.</returns>
    /// <exception cref="ArgumentException">The path cannot be expressed as a <c>csp+file</c> StoreUri.</exception>
    public static StoreUri GetStoreUri(string path) => Locate(path).Uri;

    /// <inheritdoc/>
    public StoreMetadata Resolve(StoreUri store)
    {
        using var reader = Open(store);
        return reader.ReadMetadata();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Tombstoned Crafts and Crafts whose default revision is revoked or deleted are not listed. A list result has
    /// no error channel, so a broken Craft fails the call with <see cref="CraftStoreErrorCode.InvalidStoredData"/>
    /// naming that Craft (protocol 3.3.1) rather than being dropped silently.
    /// </remarks>
    public IReadOnlyList<CraftListEntry> List(StoreUri store)
    {
        using var reader = Open(store);
        reader.ReadMetadata();
        var failures = new List<(CraftId Craft, CraftStoreException Error)>();
        var entries = reader.ReadCatalog(onlyId: null, failures);
        if (failures.Count > 0)
        {
            var (craft, error) = failures[0];
            throw new CraftStoreException(error.Code, $"Craft {craft}: {error.Message}", innerException: error);
        }

        entries.Sort((a, b) =>
        {
            var result = MetadataSearch.CompareCodePoints(a.Metadata.Name, b.Metadata.Name);
            return result != 0 ? result : string.CompareOrdinal(a.Uri.Id.Value, b.Uri.Id.Value);
        });
        return entries;
    }

    /// <inheritdoc/>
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
        var query = request.Query is null ? null : MetadataSearch.Prepare(request.Query);

        var scored = new List<MetadataSearch.Scored>();
        var seen = new HashSet<CraftUri>();
        var errors = new List<CraftSearchFailure>();
        foreach (var store in scope)
        {
            List<MetadataSearch.Scored> storeHits = [];
            var failures = new List<(CraftId Craft, CraftStoreException Error)>();
            try
            {
                using var reader = Open(store);
                reader.ReadMetadata();
                foreach (var entry in reader.ReadCatalog(request.Filters?.Id, failures))
                {
                    if (MetadataSearch.PassesFilters(entry, request.Filters) && MetadataSearch.Match(query, entry) is { } hit)
                    {
                        storeHits.Add(hit);
                    }
                }
            }
            catch (CraftStoreException ex)
            {
                errors.Add(new CraftSearchFailure(store, ex.Code, ex.Message));
                continue;
            }

            // A broken Craft is reported on its own; the store's good Crafts are kept.
            errors.AddRange(failures.Select(f => new CraftSearchFailure(store, f.Error.Code, f.Error.Message, f.Craft)));
            scored.AddRange(storeHits.Where(h => seen.Add(h.Hit.Craft.Uri)));
        }

        scored.Sort((a, b) => MetadataSearch.Compare(a, b, browse: query is null));
        string[] skipped = scored.Count > request.Limit ? [CraftSearchResult.ResultLimit] : [];
        return new CraftSearchResult([.. scored.Take(request.Limit).Select(s => s.Hit)], skipped, errors);
    }

    /// <inheritdoc/>
    /// <exception cref="CraftStoreException">
    /// <see cref="CraftStoreErrorCode.Refused"/> for a revoked or deleted revision or a deleted Craft, with the verdict.
    /// A refused revision is never replaced by another revision or cached content.
    /// </exception>
    public CraftFetchResult Fetch(CraftUri craft)
    {
        using var reader = Open(craft.Store);
        reader.ReadMetadata();
        var (index, tombstone) = reader.ReadIndex(craft.Id);
        if (tombstone is not null)
        {
            var observed = _state.ObserveTombstone(craft.Store, tombstone);
            if (!observed.Accepted)
            {
                throw new CraftStoreException(CraftStoreErrorCode.InvalidStoredData, "The tombstone was rejected: " + observed.Message);
            }

            throw Refused(LifecyclePolicy.ForAdoption(tombstone));
        }

        var accepted = _state.ObserveIndex(craft.Store, index!);
        if (!accepted.Accepted)
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidStoredData, $"The Craft index was rejected ({accepted.Fault}): {accepted.Message}");
        }

        var selected = craft.Revision ?? index!.DefaultRevisionDigest;
        if (!index!.Revisions.ContainsKey(selected))
        {
            throw new CraftStoreException(CraftStoreErrorCode.NotFound, $"The Craft index does not list {selected}.");
        }

        var verdict = LifecyclePolicy.ForAdoption(craft.Store, index, selected);
        if (verdict.Decision is LifecycleDecision.Refused or LifecycleDecision.Disabled)
        {
            throw Refused(verdict);
        }

        return new CraftFetchResult(craft, index, reader.ReadRevision(craft.Id, selected), verdict);
    }

    private static CraftStoreException Refused(LifecycleVerdict verdict) =>
        new(CraftStoreErrorCode.Refused, verdict.Label ?? "The lifecycle policy refuses this revision.", lifecycle: verdict);

    private static (StoreUri Uri, string Root) Locate(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full = Path.GetFullPath(path);
        var trimmed = Path.TrimEndingDirectorySeparator(full);
        if (string.Equals(Path.GetFileName(trimmed), StoreDirectory, StringComparison.Ordinal))
        {
            full = Path.GetDirectoryName(trimmed) ?? throw new ArgumentException("The path has no store folder.", nameof(path));
        }

        var folder = Path.TrimEndingDirectorySeparator(full);
        Uri fileUri;
        try
        {
            fileUri = new Uri(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar);
        }
        catch (UriFormatException ex)
        {
            throw new ArgumentException($"'{path}' is not a usable store path.", nameof(path), ex);
        }

        var text = "csp+" + fileUri.AbsoluteUri;
        if (text.Length > "csp+file:///".Length && text.EndsWith('/'))
        {
            text = text[..^1];
        }

        return StoreUri.TryParse(text, out var uri) && uri.Scheme == "csp+file"
            ? (uri, Path.Combine(folder, StoreDirectory))
            : throw new ArgumentException($"'{path}' cannot be expressed as a csp+file StoreUri.", nameof(path));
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
            if (!_roots.ContainsKey(requested[i]))
            {
                throw new CraftStoreException(CraftStoreErrorCode.InvalidParameter, $"{requested[i]} is not a registered store.", $"/store_uris/{i}");
            }
        }

        return [.. requested];
    }

    private StoreReader Open(StoreUri store)
    {
        if (!_roots.TryGetValue(store, out var root))
        {
            throw new CraftStoreException(CraftStoreErrorCode.InvalidParameter, $"{store} is not a registered store.", "/store_uri");
        }

        try
        {
            return new StoreReader(store, root, SafeFileRoot.Open(root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw StoreReader.Map(ex, StoreDirectory);
        }
    }

    /// <summary>One opened store. Every read goes through the held <see cref="SafeFileRoot"/>.</summary>
    private sealed class StoreReader(StoreUri store, string root, SafeFileRoot files) : IDisposable
    {
        public void Dispose() => files.Dispose();

        public StoreMetadata ReadMetadata()
        {
            var json = ReadJson(MetadataFile, MaxMetadataBytes);
            if (!StoreMetadata.TryParse(json, out var metadata, out var errors))
            {
                throw Invalid(MetadataFile, errors);
            }

            return metadata.Uri == store && metadata.Uri.Value == store.Value
                ? metadata
                : throw new CraftStoreException(CraftStoreErrorCode.InvalidStoredData, $"{MetadataFile}: uri {metadata.Uri} is not the canonical location {store}.");
        }

        /// <summary>
        /// Eligible catalog entries: indexed Crafts whose default revision is discoverable, verified. A Craft whose
        /// index or default revision fails is added to <paramref name="failures"/> and skipped.
        /// </summary>
        public List<CraftListEntry> ReadCatalog(CraftId? onlyId, List<(CraftId Craft, CraftStoreException Error)> failures)
        {
            var entries = new List<CraftListEntry>();
            foreach (var id in CraftIds())
            {
                if (onlyId is { } wanted && wanted != id)
                {
                    continue;
                }

                try
                {
                    if (ReadEntry(id) is { } entry)
                    {
                        entries.Add(entry);
                    }
                }
                catch (CraftStoreException ex)
                {
                    failures.Add((id, ex));
                }
            }

            return entries;
        }

        private CraftListEntry? ReadEntry(CraftId id)
        {
            var (index, _) = ReadIndex(id);
            if (index is null)
            {
                return null;
            }

            // Eligibility before payloads: a revoked or deleted default is never shown.
            var verdict = LifecyclePolicy.ForDiscovery(store, index);
            if (verdict.Decision == LifecycleDecision.Refused)
            {
                return null;
            }

            var revision = ReadRevision(id, index.DefaultRevisionDigest);
            var authors = revision.Metadata.Provenance.Select(p => p.By).Distinct(StringComparer.Ordinal).ToArray();
            return new CraftListEntry(CraftUri.Parse($"{store}#{id}"), index.DefaultRevisionDigest, revision.Metadata, authors, index.UpdatedAt, verdict);
        }

        /// <summary>Reads <c>crafts/&lt;id&gt;/craft_index.json</c> as an index or a tombstone.</summary>
        public (CraftIndex? Index, CraftTombstone? Tombstone) ReadIndex(CraftId id)
        {
            var path = $"crafts/{id}/{IndexFile}";
            var json = ReadJson(path, MaxIndexBytes);
            if (json.ContainsKey("deleted") && !json.ContainsKey("revisions"))
            {
                if (!CraftTombstone.TryParse(json, out var tombstone, out var tombstoneErrors))
                {
                    throw Invalid(path, tombstoneErrors);
                }

                return tombstone.Id == id ? (null, tombstone) : throw Mismatch(path, tombstone.Id);
            }

            if (!CraftIndex.TryParse(json, out var index, out var errors))
            {
                throw Invalid(path, errors);
            }

            return index.Id == id ? (index, null) : throw Mismatch(path, index.Id);
        }

        /// <summary>Reads and verifies the manifest, then reads <c>CRAFT.md</c> within the declared size and verifies it.</summary>
        public VerifiedRevision ReadRevision(CraftId id, RevisionDigest digest)
        {
            var prefix = $"crafts/{id}/revisions/{digest.Hex}/";
            try
            {
                var manifest = Read(prefix + RevisionVerifier.ManifestPath, RevisionVerifier.MaxManifestBytes);
                var declared = RevisionVerifier.VerifyManifest(manifest.Bytes, digest).Manifest.CraftDocumentSize;
                var document = Read(prefix + RevisionVerifier.DocumentPath, declared);
                return RevisionVerifier.Verify(
                    [
                        new RevisionFile(RevisionVerifier.ManifestPath, manifest.Bytes, manifest.UnixExecutable ?? false),
                        new RevisionFile(RevisionVerifier.DocumentPath, document.Bytes, document.UnixExecutable ?? false),
                    ],
                    digest,
                    requireComplete: false,
                    expectedCraftId: id);
            }
            catch (RevisionVerificationException ex)
            {
                var first = ex.Errors.Count > 0 ? ex.Errors[0].Message : ex.Message;
                throw new CraftStoreException(CraftStoreErrorCode.InvalidStoredData, $"{prefix}: {ex.Step} verification failed: {first}", innerException: ex);
            }
        }

        public static CraftStoreException Map(Exception ex, string path) => ex switch
        {
            SafeFileAccessException { Error: SafeFileError.NotFound } => new(CraftStoreErrorCode.NotFound, $"{path} does not exist.", innerException: ex),
            SafeFileAccessException { Error: SafeFileError.Rejected or SafeFileError.TooLarge } => new(CraftStoreErrorCode.InvalidStoredData, ex.Message, innerException: ex),
            FileNotFoundException or DirectoryNotFoundException => new(CraftStoreErrorCode.NotFound, $"{path} does not exist.", innerException: ex),
            UnauthorizedAccessException => new(CraftStoreErrorCode.PermissionDenied, $"{path}: access denied.", innerException: ex),
            _ => new(CraftStoreErrorCode.Unavailable, $"{path}: {ex.Message}", innerException: ex),
        };

        /// <summary>Directory names under <c>crafts/</c> that are Craft IDs. Names only: content is read through the safe root.</summary>
        private List<CraftId> CraftIds()
        {
            var crafts = Path.Combine(root, "crafts");
            try
            {
                if (!Directory.Exists(crafts))
                {
                    return [];
                }

                var ids = new List<CraftId>();
                foreach (var directory in new DirectoryInfo(crafts).EnumerateDirectories())
                {
                    if (CraftId.TryParse(directory.Name, out var id))
                    {
                        ids.Add(id);
                    }
                }

                ids.Sort((a, b) => string.CompareOrdinal(a.Value, b.Value));
                return ids;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw Map(ex, "crafts");
            }
        }

        private SafeFileContent Read(string path, long maxBytes)
        {
            try
            {
                return files.ReadFile(path, maxBytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw Map(ex, path);
            }
        }

        private JsonObject ReadJson(string path, int maxBytes)
        {
            var bytes = Read(path, maxBytes).Bytes;
            try
            {
                return StrictJson.ParseObject(bytes, maxBytes);
            }
            catch (JsonException ex)
            {
                throw new CraftStoreException(CraftStoreErrorCode.InvalidStoredData, $"{path} is not strict JSON: {ex.Message}", innerException: ex);
            }
        }

        private static CraftStoreException Invalid(string path, IReadOnlyList<ValidationError> errors) =>
            new(CraftStoreErrorCode.InvalidStoredData, $"{path} is invalid: {(errors.Count > 0 ? errors[0].Message : "unknown error")}");

        private static CraftStoreException Mismatch(string path, CraftId found) =>
            new(CraftStoreErrorCode.InvalidStoredData, $"{path}: id {found} does not match its directory name.");
    }
}
