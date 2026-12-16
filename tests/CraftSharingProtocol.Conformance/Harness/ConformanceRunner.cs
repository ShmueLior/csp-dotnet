using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace CraftSharingProtocol.Conformance.Harness;

internal enum CaseStatus
{
    Passed,
    Failed,
    Skipped,
}

/// <summary>
/// The result of one case. <see cref="SupportKey"/> is set only when the case was skipped.
/// </summary>
internal sealed record CaseResult(ConformanceCase Case, CaseStatus Status, string Message, string? SupportKey = null);

/// <summary>
/// Per-operation counts for the summary.
/// </summary>
internal sealed record OperationCounts(string Operation, int Total, int Passed, int Failed, int Skipped);

/// <summary>
/// Runs cases through their handlers and collects results.
/// </summary>
internal static class ConformanceRunner
{
    private static readonly Lazy<ConformanceReport> s_default = new(
        () => Run(ConformanceCorpus.Default, OperationRegistry.Discover()));

    /// <summary>The full corpus run with discovered handlers, computed once and shared by all tests.</summary>
    public static ConformanceReport Default => s_default.Value;

    /// <summary>Runs every case in <paramref name="corpus"/>.</summary>
    public static ConformanceReport Run(ConformanceCorpus corpus, OperationRegistry registry)
    {
        var context = CaseContext.For(corpus);
        return new ConformanceReport([.. corpus.Cases.Select(c => RunCase(c, registry, context))]);
    }

    /// <summary>
    /// Runs one case. A missing handler or an <see cref="UnsupportedOutcome"/> is a skip; a verdict
    /// that differs from <c>valid</c>, or an exception, is a failure. Only <c>valid</c> is compared.
    /// </summary>
    public static CaseResult RunCase(ConformanceCase testCase, OperationRegistry registry, CaseContext context)
    {
        var handler = registry.Find(testCase.Operation);
        if (handler is null)
        {
            return new CaseResult(
                testCase,
                CaseStatus.Skipped,
                $"Operation '{testCase.Operation}' is not supported yet: no handler is registered.",
                testCase.Operation);
        }

        CaseOutcome outcome;
        try
        {
            outcome = handler.Run(testCase, context);
        }
#pragma warning disable CA1031 // Any handler exception is reported as a case failure.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return new CaseResult(
                testCase,
                CaseStatus.Failed,
                $"{handler.GetType().Name} threw {ex.GetType().Name}: {ex.Message} (rule {testCase.Rule})");
        }

        return outcome switch
        {
            UnsupportedOutcome u => new CaseResult(testCase, CaseStatus.Skipped, u.Reason, u.SupportKey),
            ExecutedOutcome e when e.ActualValid == testCase.Valid => new CaseResult(testCase, CaseStatus.Passed, "passed"),
            ExecutedOutcome e => new CaseResult(
                testCase,
                CaseStatus.Failed,
                $"Expected valid={Bool(testCase.Valid)} but the SDK returned valid={Bool(e.ActualValid)}. {testCase.Description} (rule {testCase.Rule})"),
            _ => throw new InvalidOperationException($"Unknown outcome {outcome.GetType().Name}."),
        };
    }

    private static string Bool(bool value) => value ? "true" : "false";
}

/// <summary>
/// All case results of one run.
/// </summary>
internal sealed class ConformanceReport
{
    private readonly Dictionary<string, CaseResult> _byName;

    public ConformanceReport(IReadOnlyList<CaseResult> results)
    {
        Results = results;
        _byName = results.ToDictionary(r => r.Case.Name, StringComparer.Ordinal);
    }

    public IReadOnlyList<CaseResult> Results { get; }

    public CaseResult this[string caseName] => _byName[caseName];

    /// <summary>Distinct support keys of skipped cases, sorted.</summary>
    public IReadOnlyList<string> UnsupportedKeys =>
        [.. Results.Where(r => r.SupportKey is not null).Select(r => r.SupportKey!).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>Counts per operation, sorted by operation.</summary>
    public IReadOnlyList<OperationCounts> Counts =>
        [.. Results
            .GroupBy(r => r.Case.Operation, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new OperationCounts(
                g.Key,
                g.Count(),
                g.Count(r => r.Status == CaseStatus.Passed),
                g.Count(r => r.Status == CaseStatus.Failed),
                g.Count(r => r.Status == CaseStatus.Skipped)))];

    /// <summary>A Markdown table of per-operation counts with a total row.</summary>
    public string ToMarkdown(string title)
    {
        var counts = Counts;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"### {title}\n\n");
        sb.Append("| Operation | Total | Passed | Failed | Skipped |\n");
        sb.Append("| --- | ---: | ---: | ---: | ---: |\n");
        foreach (var c in counts)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| {c.Operation} | {c.Total} | {c.Passed} | {c.Failed} | {c.Skipped} |\n");
        }

        sb.Append(CultureInfo.InvariantCulture,
            $"| **All** | {counts.Sum(c => c.Total)} | {counts.Sum(c => c.Passed)} | {counts.Sum(c => c.Failed)} | {counts.Sum(c => c.Skipped)} |\n");
        return sb.ToString();
    }

    /// <summary>A title naming the spec version, runtime and OS, so the per-TFM summaries are told apart.</summary>
    public static string DefaultTitle() =>
        $"CSP {Spec.CspSpecification.Version} conformance on {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.OSDescription.Trim()})";
}
