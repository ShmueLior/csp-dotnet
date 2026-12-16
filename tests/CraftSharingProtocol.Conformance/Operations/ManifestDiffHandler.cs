using System.Text;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Compares <c>input.previous</c> and <c>input.current</c> with <see cref="ManifestDiff.Compare"/> and checks the reported paths.
/// </summary>
internal sealed class ManifestDiffHandler : IOperationHandler
{
    public string Operation => "manifest_diff";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var input = testCase.Input;
        try
        {
            var previous = CraftManifest.Parse(Parse(input.GetProperty("previous")));
            var current = CraftManifest.Parse(Parse(input.GetProperty("current")));
            var expected = input.GetProperty("expected_paths").EnumerateArray().Select(p => p.GetString()!).Order(StringComparer.Ordinal);
            var actual = ManifestDiff.Compare(previous, current).Select(c => c.Path);
            return CaseOutcome.Executed(actual.SequenceEqual(expected, StringComparer.Ordinal));
        }
        catch (ResourceValidationException)
        {
            return CaseOutcome.Executed(false);
        }
    }

    private static System.Text.Json.Nodes.JsonObject Parse(System.Text.Json.JsonElement element) =>
        StrictJson.ParseObject(Encoding.UTF8.GetBytes(element.GetRawText()), int.MaxValue);
}
