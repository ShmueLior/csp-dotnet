using CraftSharingProtocol.Conformance.Harness;
using CraftSharingProtocol.Spec;

namespace CraftSharingProtocol.Conformance;

/// <summary>
/// Whole-corpus checks: the corpus shape, the checked-in list of unsupported operations,
/// and the per-operation summary printed in CI.
/// </summary>
public sealed class SummaryTests
{
    private const string UnsupportedListFile = "unsupported-operations.txt";

    [Fact]
    public void Corpus_HasAllOfficialSuitesAndCases()
    {
        var corpus = ConformanceCorpus.Default;

        // CSP 0.19.0 ships 17 suite files with 475 cases. Update these numbers when porting to a new spec.
        Assert.Equal(17, corpus.Suites.Count);
        Assert.Equal(475, corpus.Cases.Count);
        Assert.Equal(corpus.Cases.Count, corpus.Cases.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Corpus_MatchesTheVendoredSpecVersion()
    {
        var version = File.ReadAllText(Path.Combine(ConformanceCorpus.Default.SpecDirectory, "VERSION")).Trim();

        Assert.Equal(CspSpecification.Version, version);
    }

    [Fact]
    public void UnsupportedOperations_MatchTheCheckedInList()
    {
        var listed = ReadUnsupportedList();
        var actual = ConformanceRunner.Default.UnsupportedKeys;

        var missing = actual.Except(listed, StringComparer.Ordinal).ToList();
        var stale = listed.Except(actual, StringComparer.Ordinal).ToList();
        if (missing.Count > 0 || stale.Count > 0)
        {
            Assert.Fail(
                $"{UnsupportedListFile} does not match the run.\n"
                + (missing.Count > 0 ? $"Skipped but not listed (add them, or make the cases run): {string.Join(", ", missing)}\n" : "")
                + (stale.Count > 0 ? $"Listed but no case was skipped for them (remove the lines): {string.Join(", ", stale)}\n" : ""));
        }
    }

    [Fact]
    public void UnsupportedOperations_ListIsSortedAndUnique()
    {
        var listed = ReadUnsupportedList();

        Assert.Equal(listed.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), listed);
    }

    [Fact]
    public void Summary_IsWrittenForCi()
    {
        var report = ConformanceRunner.Default;
        var markdown = report.ToMarkdown(ConformanceReport.DefaultTitle());

        // CI prints this file after the test step.
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "conformance-summary.md"), markdown);

        var stepSummary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(stepSummary))
        {
            File.AppendAllText(stepSummary, markdown + "\n");
        }

        TestContext.Current.TestOutputHelper?.WriteLine(markdown);
        Assert.Equal(report.Results.Count, report.Counts.Sum(c => c.Total));
    }

    private static List<string> ReadUnsupportedList() =>
        [.. File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, UnsupportedListFile))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))];
}
