using System.Text;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Serializes <c>input.value</c> with <see cref="CanonicalJson"/> and compares the exact bytes.
/// </summary>
internal sealed class CanonicalJsonHandler : IOperationHandler
{
    public string Operation => "canonical_json";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        // Parse the raw value text with StrictJson: System.Text.Json refuses to read escaped
        // unpaired surrogates, and the canonicalizer must be the one that rejects them.
        var value = StrictJson.ParseObject(Encoding.UTF8.GetBytes(testCase.Input.GetProperty("value").GetRawText()), int.MaxValue);

        byte[] actual;
        try
        {
            actual = CanonicalJson.Serialize(value);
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
