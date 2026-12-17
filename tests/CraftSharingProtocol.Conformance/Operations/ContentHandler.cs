using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Integrity;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Verifies a partial retrieval (the manifest, <c>CRAFT.md</c> and any requested assets) with <see cref="RevisionVerifier.Verify"/>.
/// </summary>
internal sealed class ContentHandler : IOperationHandler
{
    public string Operation => "content";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context) =>
        RevisionCases.Run(Operation, testCase, context, requireComplete: false);
}
