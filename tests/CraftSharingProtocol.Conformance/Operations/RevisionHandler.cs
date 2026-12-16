using System.Text.Json;
using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Integrity;

namespace CraftSharingProtocol.Conformance.Operations;

/// <summary>
/// Verifies a complete Craft revision with <see cref="RevisionVerifier.Verify"/>.
/// </summary>
internal sealed class RevisionHandler : IOperationHandler
{
    public string Operation => "revision";

    public CaseOutcome Run(ConformanceCase testCase, CaseContext context) =>
        RevisionCases.Run(Operation, testCase, context, requireComplete: true);
}

internal static class RevisionCases
{
    // Metadata fields the CraftMetadata subset rejects as not understood; full semantics come with C12.
    private static readonly string[] _unsupportedFieldRules = ["data-model.md#evidence"];

    public static CaseOutcome Run(string operation, ConformanceCase testCase, CaseContext context, bool requireComplete)
    {
        var input = testCase.Input;
        var files = new List<RevisionFile>();
        foreach (var file in input.GetProperty("files").EnumerateArray())
        {
            files.Add(new RevisionFile(
                file.GetProperty("path").GetString()!,
                context.ReadBytes(file.GetProperty("bytes")),
                file.GetProperty("executable").GetBoolean()));
        }

        var digest = RevisionDigest.Parse(input.GetProperty("expected_digest").GetString()!);
        try
        {
            RevisionVerifier.Verify(files, digest, requireComplete);
            return CaseOutcome.Executed(true);
        }
        catch (RevisionVerificationException ex)
        {
            if (ex.Step == VerificationStep.Content && ex.Errors.FirstOrDefault(e => _unsupportedFieldRules.Contains(e.Rule)) is { } unsupported)
            {
                var field = unsupported.JsonPointer.TrimStart('/');
                return CaseOutcome.Unsupported($"{operation}:{field}", $"Craft metadata '{field}' needs full metadata semantics (C12).");
            }

            return CaseOutcome.Executed(false);
        }
    }
}
