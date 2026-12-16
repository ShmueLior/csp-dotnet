using CraftSharingProtocol.Conformance.Harness;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// The writable-backend cases publish, update and deprecate crafts on a running server.
/// csp-dotnet is a read-only client, so these operations stay unsupported for good.
/// </summary>
internal abstract class ReadOnlyClientHandler(string operation) : IOperationHandler
{
    public string Operation { get; } = operation;

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context) =>
        CaseOutcome.Unsupported(
            Operation,
            $"Operation '{Operation}' writes to a backend. csp-dotnet is a read-only client and does not support it.");
}

internal sealed class PublishPinnedAssetHandler() : ReadOnlyClientHandler("publish_pinned_asset");

internal sealed class RetryUpdateHandler() : ReadOnlyClientHandler("retry_update");

internal sealed class FetchUnpinnedAssetHandler() : ReadOnlyClientHandler("fetch_unpinned_asset");

internal sealed class DeprecateWithStaleDigestHandler() : ReadOnlyClientHandler("deprecate_with_stale_digest");
