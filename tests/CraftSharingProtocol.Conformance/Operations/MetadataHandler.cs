using System.Text.Json;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Model;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Reads the <c>bytes</c> as the YAML frontmatter mapping of <c>CRAFT.md</c> and validates it with <see cref="CraftMetadata"/>.
/// </summary>
internal sealed class MetadataHandler : IOperationHandler
{
    public string Operation => "metadata";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context)
    {
        var bytes = context.ReadBytes(testCase.Input.GetProperty("bytes"));
        try
        {
            return CaseOutcome.Executed(CraftMetadata.TryParse(Frontmatter.ParseMapping(bytes), out _, out _));
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return CaseOutcome.Executed(false);
        }
    }
}
