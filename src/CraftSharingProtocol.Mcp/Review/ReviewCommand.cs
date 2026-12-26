using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Mcp.Approval;
using CraftSharingProtocol.Mcp.Backend;
using CraftSharingProtocol.Mcp.Config;
using CraftSharingProtocol.Mcp.Text;

namespace CraftSharingProtocol.Mcp.Review;

/// <summary>
/// <c>craft-sharing-mcp review &lt;pinned CraftUri&gt;</c>: the approval path for hosts without elicitation. It
/// fetches and verifies on its own, prints the full <c>CRAFT.md</c>, requires an interactive terminal and writes
/// <c>human:cli</c> to the ledger only when the user answers y.
/// </summary>
internal static class ReviewCommand
{
    internal static async Task<int> RunAsync(
        string craftText,
        McpConfig config,
        ICraftStoreBackend backend,
        ICraftAuditGate gate,
        TextReader input,
        bool inputRedirected,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (inputRedirected)
        {
            await error.WriteLineAsync(ApprovalText.RedirectedInput.AsMemory(), cancellationToken).ConfigureAwait(false);
            return 2;
        }

        if (!CraftUri.TryParse(craftText, out var requested) || !requested.IsPinned)
        {
            await error.WriteLineAsync($"{UntrustedText.Literal(craftText)} is not a craft URI pinned to a full revision digest.".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        if (!config.Contains(requested.Store))
        {
            await error.WriteLineAsync($"{UntrustedText.Literal(requested.Store.Value)} is not a configured store.".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        FetchedCraft craft;
        try
        {
            craft = await backend.FetchAsync(requested, cancellationToken).ConfigureAwait(false);
        }
        catch (CraftRefusedException e)
        {
            await error.WriteLineAsync("Refused by the lifecycle policy. It cannot be approved.".AsMemory(), cancellationToken).ConfigureAwait(false);
            await error.WriteLineAsync(ApprovalText.Visible(e.Label).AsMemory(), cancellationToken).ConfigureAwait(false);
            if (e.UntrustedReason is not null)
            {
                await error.WriteLineAsync(ApprovalText.Visible(Lifecycle.LifecycleLabels.UntrustedReason(e.UntrustedReason)).AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            return 1;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await error.WriteLineAsync($"The craft could not be read and verified: {ApprovalText.Visible(e.Message)}".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        if (craft.Digest != requested.Revision!.Value || craft.Craft != requested)
        {
            await error.WriteLineAsync("The store returned a different revision than the one requested.".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync(ApprovalText.Review(requested.Store.Value, craft).AsMemory(), cancellationToken).ConfigureAwait(false);
        if (gate.Find(craft.Digest, ApprovalRecord.GuideScope) is { } existing)
        {
            await output.WriteLineAsync($"Already approved ({existing.Method}) for {craft.Digest.Value}. Nothing was recorded.".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 0;
        }

        await output.WriteAsync(ApprovalText.CliPrompt(craft.Digest.Value).AsMemory(), cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        var answer = (await input.ReadLineAsync(cancellationToken).ConfigureAwait(false))?.Trim();
        if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
        {
            await output.WriteLineAsync(ApprovalText.NothingRecorded.AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        gate.Record(ApprovalRecord.ForGuide(craft.Craft, craft.Digest, ApprovalRecord.CliMethod));
        await output.WriteLineAsync(ApprovalText.CliApproved(craft.Digest.Value).AsMemory(), cancellationToken).ConfigureAwait(false);
        return 0;
    }
}
