using System.Text;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Encodes <c>input.metadata</c> and <c>input.body</c> with <see cref="CanonicalCraftDocument"/> and compares the exact bytes.
/// </summary>
internal sealed class CanonicalCraftDocumentHandler : IOperationHandler
{
    public string Operation => "canonical_craft_document";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        // StrictJson keeps the exact number text and the raw member names.
        var metadata = StrictJson.ParseObject(Encoding.UTF8.GetBytes(testCase.Input.GetProperty("metadata").GetRawText()), int.MaxValue);
        var body = testCase.Input.GetProperty("body").GetString()!;

        byte[] actual;
        try
        {
            actual = CanonicalCraftDocument.Encode(metadata, body);
        }
        catch (ArgumentException)
        {
            return CaseOutcome.Executed(false);
        }

        if (!testCase.Input.TryGetProperty("expected_serialization", out var expected))
        {
            return CaseOutcome.Executed(true);
        }

        return CaseOutcome.Executed(actual.AsSpan().SequenceEqual(context.ReadBytes(expected)));
    }
}
