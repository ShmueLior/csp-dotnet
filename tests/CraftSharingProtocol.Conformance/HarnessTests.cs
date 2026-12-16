using System.Text;
using System.Text.Json;
using CraftSharingProtocol.Conformance.Harness;

namespace CraftSharingProtocol.Conformance;

/// <summary>
/// Tests of the runner itself, independent of any SDK operation.
/// </summary>
public sealed class HarnessTests
{
    private static readonly string s_conformanceDirectory = ConformanceCorpus.Default.ConformanceDirectory;

    // ---- Suite parsing ----

    [Fact]
    public void ParseSuite_ReadsAValidSuite()
    {
        var suite = ConformanceCorpus.ParseSuite("x/y.json", Suite());

        var testCase = Assert.Single(suite.Cases);
        Assert.Equal("x/y.json:a", testCase.Name);
        Assert.Equal("canonical_json", testCase.Operation);
        Assert.True(testCase.Valid);
        Assert.Equal(JsonValueKind.Object, testCase.Input.ValueKind);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("0")]
    [InlineData("1.5")]
    [InlineData("\"1\"")]
    public void ParseSuite_RejectsUnsupportedFormatVersion(string formatVersion)
    {
        var ex = Assert.Throws<ConformanceCorpusException>(() => ConformanceCorpus.ParseSuite("x.json", Suite(formatVersion: formatVersion)));

        Assert.Contains("format_version", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.18.0")]
    [InlineData("0.20.0")]
    [InlineData("0.19")]
    public void ParseSuite_RejectsOtherSpecVersion(string specVersion)
    {
        var ex = Assert.Throws<ConformanceCorpusException>(() => ConformanceCorpus.ParseSuite("x.json", Suite(specVersion: specVersion)));

        Assert.Contains("spec_version", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseSuite_RejectsDuplicateIds()
    {
        const string test = """{"id":"a","description":"d","rule":"r","input":{},"valid":true}""";

        var ex = Assert.Throws<ConformanceCorpusException>(() => ConformanceCorpus.ParseSuite("x.json", Suite(tests: $"[{test},{test}]")));

        Assert.Contains("duplicate id 'a'", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"id":"a","description":"d","rule":"r","input":{},"valid":"yes"}]""")]
    [InlineData("""[{"id":"a","description":"d","rule":"r","input":[],"valid":true}]""")]
    [InlineData("""[{"description":"d","rule":"r","input":{},"valid":true}]""")]
    public void ParseSuite_RejectsMalformedTests(string tests)
    {
        Assert.Throws<ConformanceCorpusException>(() => ConformanceCorpus.ParseSuite("x.json", Suite(tests: tests)));
    }

    // ---- Byte inputs ----

    [Theory]
    [InlineData("ff", new byte[] { 0xff })]
    [InlineData("ef bb bf", new byte[] { 0xef, 0xbb, 0xbf })]
    [InlineData("00 7f 80", new byte[] { 0x00, 0x7f, 0x80 })]
    public void DecodeHex_DecodesLowercasePairs(string hex, byte[] expected)
    {
        Assert.Equal(expected, ByteInput.DecodeHex(hex));
    }

    [Theory]
    [InlineData("")]
    [InlineData("f")]
    [InlineData("FF")]
    [InlineData("ff  00")]
    [InlineData(" ff")]
    [InlineData("ff ")]
    [InlineData("ff,00")]
    [InlineData("fg")]
    [InlineData("ff00")]
    public void DecodeHex_RejectsMalformedHex(string hex)
    {
        Assert.Throws<FormatException>(() => ByteInput.DecodeHex(hex));
    }

    [Fact]
    public void DecodeHex_EnforcesThe32ByteLimit()
    {
        var max = string.Join(' ', Enumerable.Repeat("ab", ByteInput.MaxHexBytes));

        Assert.Equal(ByteInput.MaxHexBytes, ByteInput.DecodeHex(max).Length);
        Assert.Throws<FormatException>(() => ByteInput.DecodeHex(max + " ab"));
    }

    [Fact]
    public void Resolve_ReadsSourceAsRawBytes()
    {
        const string source = "fixtures/reference-revision/CRAFT.md";
        var expected = File.ReadAllBytes(Path.Combine(s_conformanceDirectory, "fixtures", "reference-revision", "CRAFT.md"));

        var bytes = ByteInput.Resolve(Json($$"""{"source":"{{source}}"}"""), s_conformanceDirectory);

        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void Resolve_DecodesHex()
    {
        Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, ByteInput.Resolve(Json("""{"hex":"ef bb bf"}"""), s_conformanceDirectory));
    }

    [Theory]
    [InlineData("""{"source":"../VERSION"}""")]
    [InlineData("""{"source":"fixtures/../../VERSION"}""")]
    [InlineData("""{"source":"cases/data-model/revision.json"}""")]
    [InlineData("""{"source":"/etc/passwd"}""")]
    [InlineData("""{"source":"fixtures\\reference-revision\\CRAFT.md"}""")]
    [InlineData("""{"source":"fixtures/"}""")]
    [InlineData("""{"source":"fixtures//reference-revision/CRAFT.md"}""")]
    [InlineData("""{"source":"fixtures/./reference-revision/CRAFT.md"}""")]
    [InlineData("""{"source":"fixtures/reference-revision/CRAFT.md","hex":"ff"}""")]
    [InlineData("""{"path":"fixtures/reference-revision/CRAFT.md"}""")]
    [InlineData("""{"hex":255}""")]
    [InlineData("""{}""")]
    [InlineData("""[]""")]
    public void Resolve_RejectsMalformedInputs(string json)
    {
        Assert.Throws<FormatException>(() => ByteInput.Resolve(Json(json), s_conformanceDirectory));
    }

    [Fact]
    public void Resolve_ReportsAMissingFixture()
    {
        Assert.Throws<FileNotFoundException>(() => ByteInput.Resolve(Json("""{"source":"fixtures/missing.bin"}"""), s_conformanceDirectory));
    }

    // ---- Dispatch and outcomes ----

    [Fact]
    public void RunCase_WithoutHandler_IsSkippedUnderTheOperationKey()
    {
        var result = Run(Case(valid: true), OperationRegistry.FromHandlers([]));

        Assert.Equal(CaseStatus.Skipped, result.Status);
        Assert.Equal("canonical_json", result.SupportKey);
        Assert.Contains("not supported", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void RunCase_ComparesOnlyTheValidVerdict(bool expected, bool actual, bool passes)
    {
        var result = Run(Case(valid: expected), Registry(new FakeHandler("canonical_json", _ => CaseOutcome.Executed(actual))));

        Assert.Equal(passes ? CaseStatus.Passed : CaseStatus.Failed, result.Status);
        Assert.Null(result.SupportKey);
    }

    [Fact]
    public void RunCase_UsesTheHandlersRefinedSupportKey()
    {
        var handler = new FakeHandler("canonical_json", _ => CaseOutcome.Unsupported("canonical_json:numbers", "numbers come later"));

        var result = Run(Case(valid: true), Registry(handler));

        Assert.Equal(CaseStatus.Skipped, result.Status);
        Assert.Equal("canonical_json:numbers", result.SupportKey);
        Assert.Equal("numbers come later", result.Message);
    }

    [Fact]
    public void RunCase_HandlerException_IsAFailureNotASkip()
    {
        var result = Run(Case(valid: false), Registry(new FakeHandler("canonical_json", _ => throw new InvalidDataException("boom"))));

        Assert.Equal(CaseStatus.Failed, result.Status);
        Assert.Contains("boom", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_RejectsTwoHandlersForOneOperation()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Registry(
            new FakeHandler("schema", _ => CaseOutcome.Executed(true)),
            new FakeHandler("schema", _ => CaseOutcome.Executed(true))));

        Assert.Contains("two handlers", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_DiscoversHandlersAndSkipsTestFakes()
    {
        var registry = OperationRegistry.Discover();

        Assert.Contains("publish_pinned_asset", registry.Operations);
        Assert.Contains("retry_update", registry.Operations);
        Assert.Contains("fetch_unpinned_asset", registry.Operations);
        Assert.Contains("deprecate_with_stale_digest", registry.Operations);
        Assert.IsNotType<FakeHandler>(registry.Find("publish_pinned_asset"));
    }

    [Fact]
    public void Report_CountsPerOperation()
    {
        var registry = Registry(new FakeHandler("canonical_json", c => CaseOutcome.Executed(c.Id == "a")));
        var report = new ConformanceReport(
        [
            Run(Case(id: "a", valid: true), registry),
            Run(Case(id: "b", valid: true), registry),
            Run(Case(id: "c", valid: true, operation: "schema"), registry),
        ]);

        Assert.Equal(
            [new OperationCounts("canonical_json", 2, 1, 1, 0), new OperationCounts("schema", 1, 0, 0, 1)],
            report.Counts);
        Assert.Equal(["schema"], report.UnsupportedKeys);
        Assert.Contains("| **All** | 3 | 1 | 1 | 1 |", report.ToMarkdown("t"), StringComparison.Ordinal);
    }

    // ---- Helpers ----

    private static byte[] Suite(
        string formatVersion = "1",
        string specVersion = "0.19.0",
        string tests = """[{"id":"a","description":"d","rule":"r","input":{"value":{}},"valid":true}]""") =>
        Encoding.UTF8.GetBytes(
            $$"""{"format_version":{{formatVersion}},"spec_version":"{{specVersion}}","operation":"canonical_json","description":"d","tests":{{tests}}}""");

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static ConformanceCase Case(bool valid, string id = "a", string operation = "canonical_json") =>
        new("x/y.json", operation, id, "d", "r", Json("{}"), valid);

    private static OperationRegistry Registry(params IOperationHandler[] handlers) => OperationRegistry.FromHandlers(handlers);

    private static CaseResult Run(ConformanceCase testCase, OperationRegistry registry) =>
        ConformanceRunner.RunCase(testCase, registry, CaseContext.For(ConformanceCorpus.Default));

    // Has no parameterless constructor, so OperationRegistry.Discover ignores it.
    private sealed class FakeHandler(string operation, Func<ConformanceCase, CaseOutcome> run) : IOperationHandler
    {
        public string Operation { get; } = operation;

        public CaseOutcome Run(ConformanceCase testCase, CaseContext context) => run(testCase);
    }
}
