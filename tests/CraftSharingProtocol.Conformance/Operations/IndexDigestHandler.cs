using System.Text;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Canonicalizes <c>input.index</c> and compares the exact bytes and the SHA-256 digest.
/// </summary>
internal sealed class IndexDigestHandler : IOperationHandler
{
    public string Operation => "index_digest";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var input = testCase.Input;
        var index = StrictJson.ParseObject(Encoding.UTF8.GetBytes(input.GetProperty("index").GetRawText()), int.MaxValue);

        try
        {
            var bytesMatch = CanonicalJson.Serialize(index).AsSpan()
                .SequenceEqual(context.ReadBytes(input.GetProperty("expected_serialization")));
            var digestMatch = CanonicalJson.Sha256Digest(index).Value == input.GetProperty("expected_digest").GetString();
            return CaseOutcome.Executed(bytesMatch && digestMatch);
        }
        catch (ArgumentException)
        {
            return CaseOutcome.Executed(false);
        }
    }
}
