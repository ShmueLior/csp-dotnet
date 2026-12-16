using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.State;

namespace CraftSharingProtocol.Backends;

/// <summary>
/// A registration served in-process by the native <see cref="FileCraftStore"/>. Each store folder becomes the
/// prefix of its canonical StoreUri followed by <c>/</c>.
/// </summary>
public sealed class FileBackendRegistration : BackendRegistration
{
    /// <summary>Creates a registration for local stores.</summary>
    /// <param name="storePaths">Store folders, or their <c>.csp_store/</c> directories.</param>
    /// <exception cref="ArgumentException">A path cannot be expressed as a <c>csp+file</c> StoreUri.</exception>
    public FileBackendRegistration(IEnumerable<string> storePaths)
        : this(storePaths?.ToArray() ?? throw new ArgumentNullException(nameof(storePaths)))
    {
    }

    private FileBackendRegistration(string[] storePaths)
        : base(storePaths.Select(Prefix))
    {
        StorePaths = storePaths;
    }

    /// <summary>The registered store paths.</summary>
    public IReadOnlyList<string> StorePaths { get; }

    /// <inheritdoc/>
    public override Task<ICraftStoreBackend> CreateBackendAsync(IConsumerStateStore? consumerState = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<ICraftStoreBackend>(new FileCraftStore(StorePaths, consumerState));
    }

    private static string Prefix(string path)
    {
        var uri = FileCraftStore.GetStoreUri(path).Value;
        return uri.EndsWith('/') ? uri : uri + "/";
    }
}
