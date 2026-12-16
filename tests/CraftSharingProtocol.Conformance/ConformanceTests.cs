using CraftSharingProtocol.Conformance.Harness;

namespace CraftSharingProtocol.Conformance;

/// <summary>
/// One theory row per official conformance case, named <c>suite:id</c>.
/// Unsupported cases are reported as skipped with a reason; they never count as passed.
/// </summary>
public sealed class ConformanceTests
{
    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        ConformanceCorpus.Default.Cases.Select(c => new TheoryDataRow<string>(c.Name) { TestDisplayName = c.Name });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Case(string name)
    {
        var result = ConformanceRunner.Default[name];
        switch (result.Status)
        {
            case CaseStatus.Skipped:
                Assert.Skip(result.Message);
                break;
            case CaseStatus.Failed:
                Assert.Fail($"{name}: {result.Message}");
                break;
            case CaseStatus.Passed:
                break;
            default:
                throw new InvalidOperationException($"Unknown status {result.Status}.");
        }
    }
}
