using System.Text;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Parses the semantic <c>parent</c> and <c>child</c> metadata, then requires identity, parent digest and provenance preservation.
/// Evidence is selected independently for each revision.
/// </summary>
internal sealed class MetadataHistoryHandler : IOperationHandler
{
    public string Operation => "metadata_history";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var input = testCase.Input;
        var parentJson = StrictJson.ParseObject(Encoding.UTF8.GetBytes(input.GetProperty("parent").GetRawText()), int.MaxValue);
        var childJson = StrictJson.ParseObject(Encoding.UTF8.GetBytes(input.GetProperty("child").GetRawText()), int.MaxValue);
        if (!CraftMetadata.TryParse(parentJson, out var parent, out _)
            || !CraftMetadata.TryParse(childJson, out var child, out _)
            || !RevisionDigest.TryParse(input.GetProperty("parent_digest").GetString(), out var digest))
        {
            return CaseOutcome.Executed(false);
        }

        return CaseOutcome.Executed(child.CheckAncestry(parent, digest).Count == 0);
    }
}
