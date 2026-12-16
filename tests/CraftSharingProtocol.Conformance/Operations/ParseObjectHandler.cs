using System.Text.Json;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Parses JSON documents with <see cref="StrictJson"/> and YAML frontmatter with <see cref="Frontmatter.ParseMapping(ReadOnlySpan{byte}, int)"/>.
/// </summary>
internal sealed class ParseObjectHandler : IOperationHandler
{
    public string Operation => "parse_object";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var encoding = testCase.Input.GetProperty("encoding").GetString();
        if (encoding is not ("json" or "yaml"))
        {
            return CaseOutcome.Unsupported($"parse_object:{encoding}", $"parse_object with encoding '{encoding}' is not supported yet.");
        }

        var bytes = context.ReadBytes(testCase.Input.GetProperty("bytes"));
        var limit = testCase.Input.GetProperty("limit").GetInt32();
        try
        {
            if (encoding == "yaml")
            {
                Frontmatter.ParseMapping(bytes, limit);
            }
            else
            {
                StrictJson.ParseObject(bytes, limit);
            }

            return CaseOutcome.Executed(true);
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return CaseOutcome.Executed(false);
        }
    }
}
