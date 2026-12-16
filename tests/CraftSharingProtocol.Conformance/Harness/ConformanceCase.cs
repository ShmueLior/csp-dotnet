using System.Text.Json;

namespace CraftSharingProtocol.Conformance.Harness;

/// <summary>
/// One test from an official conformance suite file.
/// </summary>
/// <param name="Suite">Suite path relative to <c>conformance/cases/</c>, with forward slashes, for example <c>data-model/revision.json</c>.</param>
/// <param name="Operation">The suite's operation, for example <c>revision</c>.</param>
/// <param name="Id">The test id, unique within its suite.</param>
/// <param name="Description">What the test checks.</param>
/// <param name="Rule">The rule reference, relative to the spec directory.</param>
/// <param name="Input">The operation-specific input object.</param>
/// <param name="Valid">The expected verdict. It is the only thing compared.</param>
internal sealed record ConformanceCase(
    string Suite,
    string Operation,
    string Id,
    string Description,
    string Rule,
    JsonElement Input,
    bool Valid)
{
    /// <summary>The unique case name, <c>suite:id</c>. Used as the theory row name.</summary>
    public string Name => $"{Suite}:{Id}";
}

/// <summary>
/// One suite file: its header and its tests.
/// </summary>
internal sealed record ConformanceSuite(string Path, string Operation, string Description, IReadOnlyList<ConformanceCase> Cases);
