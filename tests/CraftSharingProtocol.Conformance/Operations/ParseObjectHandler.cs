using System.Text.Json;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Parses JSON documents with <see cref="StrictJson"/>. YAML cases wait for the YAML parser.
/// </summary>
internal sealed class ParseObjectHandler : IOperationHandler
{
    public string Operation => "parse_object";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var encoding = testCase.Input.GetProperty("encoding").GetString();
        if (encoding != "json")
        {
            return CaseOutcome.Unsupported($"parse_object:{encoding}", $"parse_object with encoding '{encoding}' is not supported yet.");
        }

        var bytes = context.ReadBytes(testCase.Input.GetProperty("bytes"));
        var limit = testCase.Input.GetProperty("limit").GetInt32();
        try
        {
            StrictJson.ParseObject(bytes, limit);
            return CaseOutcome.Executed(true);
        }
        catch (JsonException)
        {
            return CaseOutcome.Executed(false);
        }
    }
}
