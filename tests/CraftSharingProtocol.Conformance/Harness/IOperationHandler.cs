using System.Text.Json;

namespace CraftSharingProtocol.Conformance.Harness;

/// <summary>
/// Runs the cases of one conformance operation against the SDK.
/// </summary>
/// <remarks>
/// Handlers are discovered by <see cref="OperationRegistry"/>: any non-abstract class in this
/// assembly that implements this interface and has a public parameterless constructor.
/// To enable an operation, add one file under <c>Operations/</c> and remove its line from
/// <c>unsupported-operations.txt</c>. No shared dispatcher needs editing.
/// </remarks>
internal interface IOperationHandler
{
    /// <summary>The suite <c>operation</c> this handler runs, for example <c>canonical_json</c>.</summary>
    string Operation { get; }

    /// <summary>
    /// Runs one case. Return <see cref="CaseOutcome.Executed"/> with the SDK's verdict, or
    /// <see cref="CaseOutcome.Unsupported"/> when this case cannot run yet. Throwing fails the case.
    /// </summary>
    CaseOutcome Run(ConformanceCase testCase, CaseContext context);
}

/// <summary>
/// What a handler did with one case.
/// </summary>
internal abstract record CaseOutcome
{
    private protected CaseOutcome()
    {
    }

    /// <summary>The case ran; <paramref name="actualValid"/> is the SDK's verdict, compared with the expected <c>valid</c>.</summary>
    public static CaseOutcome Executed(bool actualValid) => new ExecutedOutcome(actualValid);

    /// <summary>
    /// The case did not run. It is reported as skipped, never as passed.
    /// </summary>
    /// <param name="supportKey">
    /// The key listed in <c>unsupported-operations.txt</c>: the operation name, or <c>operation:detail</c>
    /// when only part of an operation is supported (for example <c>parse_object:yaml</c>).
    /// </param>
    /// <param name="reason">Why it did not run, shown as the skip reason.</param>
    public static CaseOutcome Unsupported(string supportKey, string reason) => new UnsupportedOutcome(supportKey, reason);
}

internal sealed record ExecutedOutcome(bool ActualValid) : CaseOutcome;

internal sealed record UnsupportedOutcome(string SupportKey, string Reason) : CaseOutcome;

/// <summary>
/// Services a handler needs to read case inputs.
/// </summary>
internal sealed class CaseContext(string conformanceDirectory, string schemasDirectory)
{
    /// <summary>The conformance directory. Byte <c>source</c> paths resolve against it.</summary>
    public string ConformanceDirectory { get; } = conformanceDirectory;

    /// <summary>The JSON Schema directory, for <c>schema</c> cases.</summary>
    public string SchemasDirectory { get; } = schemasDirectory;

    /// <summary>Resolves a byte input (<c>source</c> or <c>hex</c>) to raw bytes.</summary>
    public byte[] ReadBytes(JsonElement byteInput) => ByteInput.Resolve(byteInput, ConformanceDirectory);

    /// <summary>Creates a context for <paramref name="corpus"/>.</summary>
    public static CaseContext For(ConformanceCorpus corpus) => new(corpus.ConformanceDirectory, corpus.SchemasDirectory);
}
