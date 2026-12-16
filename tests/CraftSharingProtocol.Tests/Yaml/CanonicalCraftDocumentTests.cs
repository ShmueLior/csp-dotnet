using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Json;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Tests.Yaml;

public sealed class CanonicalCraftDocumentTests
{
    [Fact]
    public void Encode_EmptyMetadata()
    {
        Assert.Equal("---\n---\nBody", Encode("{}", "Body"));
    }

    [Fact]
    public void Encode_SortsKeysRecursivelyAndNestsBlocks()
    {
        var actual = Encode("""{"b":{"d":[[1],{"y":2,"x":[]}],"c":{}},"a":"s"}""", string.Empty);

        Assert.Equal(
            "---\na: \"s\"\nb:\n  c: {}\n  d:\n    -\n      - 1\n    -\n      x: []\n      \"y\": 2\n---\n",
            actual);
    }

    [Fact]
    public void Encode_SortsKeysInUtf16Order()
    {
        var actual = Encode("""{"\ue000":1,"😀":2,"z":3}""", string.Empty);

        Assert.Equal("---\nz: 3\n\"😀\": 2\n\"\ue000\": 1\n---\n", actual);
    }

    [Theory]
    [InlineData("a", "a")]
    [InlineData("a-b.c_d9", "a-b.c_d9")]
    [InlineData("csp.client.name", "csp.client.name")]
    [InlineData("A", "\"A\"")]
    [InlineData("1a", "\"1a\"")]
    [InlineData("_a", "\"_a\"")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("a:", "\"a:\"")]
    [InlineData("", "\"\"")]
    [InlineData("false", "\"false\"")]
    [InlineData("true", "\"true\"")]
    [InlineData("null", "\"null\"")]
    [InlineData("y", "\"y\"")]
    [InlineData("n", "\"n\"")]
    [InlineData("yes", "\"yes\"")]
    [InlineData("no", "\"no\"")]
    [InlineData("on", "\"on\"")]
    [InlineData("off", "\"off\"")]
    [InlineData("nul", "nul")]
    [InlineData("offx", "offx")]
    public void Encode_KeyStyle(string key, string expected)
    {
        var metadata = new JsonObject { [key] = 1 };

        Assert.Equal("---\n" + expected + ": 1\n---\n", Text(CanonicalCraftDocument.Encode(metadata, string.Empty)));
    }

    [Theory]
    [InlineData("\u007F", "\\u007f")]
    [InlineData("\u0085", "\\u0085")]
    [InlineData("\u009F", "\\u009f")]
    [InlineData("\u2028", "\\u2028")]
    [InlineData("\u2029", "\\u2029")]
    [InlineData("\uFEFF", "\\ufeff")]
    [InlineData("\uFFFE", "\\ufffe")]
    [InlineData("\uFFFF", "\\uffff")]
    [InlineData("\u00A0", "\u00A0")]
    [InlineData("\u007E", "\u007E")]
    [InlineData("\u001F", "\\u001f")]
    [InlineData("\t\"\\", "\\t\\\"\\\\")]
    [InlineData("/é😀", "/é😀")]
    public void Encode_StringEscapes(string value, string expected)
    {
        var metadata = new JsonObject { ["v"] = value, [value] = 0 };

        var actual = Text(CanonicalCraftDocument.Encode(metadata, string.Empty));

        Assert.Contains("v: \"" + expected + "\"\n", actual, StringComparison.Ordinal);
        Assert.Contains("\"" + expected + "\": 0\n", actual, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("-0", "0")]
    [InlineData("1.50", "1.5")]
    [InlineData("1e-7", "1.0e-7")]
    [InlineData("1.5e-7", "1.5e-7")]
    [InlineData("1e21", "1.0e+21")]
    [InlineData("1.5e300", "1.5e+300")]
    [InlineData("1e20", "100000000000000000000.0")]
    [InlineData("-1e20", "-100000000000000000000.0")]
    [InlineData("9007199254740991", "9007199254740991")]
    [InlineData("-9007199254740991", "-9007199254740991")]
    [InlineData("9007199254740992", "9007199254740992.0")]
    [InlineData("0.000001", "0.000001")]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData("null", "null")]
    public void Encode_NumbersAndLiterals(string json, string expected)
    {
        Assert.Equal("---\nv: " + expected + "\n---\n", Encode("{\"v\":" + json + "}", string.Empty));
    }

    [Theory]
    [InlineData("""{"v":9007199254740993}""")]
    [InlineData("""{"v":"\ud800"}""")]
    [InlineData("""{"\udc00":1}""")]
    public void Encode_NotCanonicalizable_Throws(string json)
    {
        Assert.Throws<ArgumentException>(() => CanonicalCraftDocument.Encode(Strict(json), string.Empty));
    }

    [Fact]
    public void Encode_BodyWithUnpairedSurrogate_Throws()
    {
        Assert.Throws<ArgumentException>(() => CanonicalCraftDocument.Encode([], "\ud800"));
    }

    [Fact]
    public void Encode_KeyAt1024Bytes_IsSimple()
    {
        var key = new string('a', 1_024);

        Assert.Equal("---\n" + key + ": 1\n---\n", Text(CanonicalCraftDocument.Encode(new JsonObject { [key] = 1 }, string.Empty)));
    }

    [Fact]
    public void Encode_KeyOver1024Bytes_UsesExplicitKeyForm()
    {
        var key = new string('a', 1_025);
        var metadata = new JsonObject { ["m"] = new JsonObject { [key] = new JsonArray(1) } };

        Assert.Equal(
            "---\nm:\n  ? " + key + "\n  :\n    - 1\n---\n",
            Text(CanonicalCraftDocument.Encode(metadata, string.Empty)));
    }

    [Fact]
    public void Encode_QuotedKeyOver1024EncodedBytes_UsesExplicitKeyForm()
    {
        // 511 two-byte characters plus quotes is 1,024 bytes; one escaped tab pushes it over.
        var simple = new string('é', 511);
        var explicitKey = "\t" + simple;

        var actual = Text(CanonicalCraftDocument.Encode(new JsonObject { [simple] = 1, [explicitKey] = 2 }, string.Empty));

        Assert.Equal("---\n? \"\\t" + simple + "\"\n: 2\n\"" + simple + "\": 1\n---\n", actual);
    }

    [Fact]
    public void Encode_ConformanceCase_MatchesFixtureAndParsesBack()
    {
        var testCase = JsonDocument.Parse(File.ReadAllBytes(Spec("cases", "data-model", "canonical_craft_document.json")))
            .RootElement.GetProperty("tests")[0].GetProperty("input");
        var metadata = Strict(testCase.GetProperty("metadata").GetRawText());

        var actual = CanonicalCraftDocument.Encode(metadata, testCase.GetProperty("body").GetString()!);

        Assert.Equal(File.ReadAllBytes(Spec("fixtures", "canonical_craft_document", "retry-helper.md")), actual);
        var split = Frontmatter.Split(actual);
        Assert.Equal(CanonicalJson.Serialize(metadata), CanonicalJson.Serialize(Frontmatter.ParseMapping(split.Frontmatter.Span)));
    }

    [Fact]
    public void ReferenceRevision_MatchesManifestAndReencodesStably()
    {
        var bytes = File.ReadAllBytes(Spec("fixtures", "reference-revision", "CRAFT.md"));
        var manifest = JsonDocument.Parse(File.ReadAllBytes(Spec("fixtures", "reference-revision", "craft_manifest.json")))
            .RootElement.GetProperty("craft_document");

        Assert.Equal(manifest.GetProperty("size").GetInt64(), bytes.Length);
        Assert.Equal(manifest.GetProperty("sha256").GetString(), Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());

        var split = Frontmatter.Split(bytes);
        var metadata = Frontmatter.ParseMapping(split.Frontmatter.Span);
        var body = Encoding.UTF8.GetString(split.Body.Span);
        var encoded = CanonicalCraftDocument.Encode(metadata, body);

        var again = Frontmatter.Split(encoded);
        var reparsed = Frontmatter.ParseMapping(again.Frontmatter.Span);
        Assert.Equal(CanonicalJson.Serialize(metadata), CanonicalJson.Serialize(reparsed));
        Assert.True(again.Body.Span.SequenceEqual(split.Body.Span));
        Assert.Equal(encoded, CanonicalCraftDocument.Encode(reparsed, body));
    }

    private static string Encode(string json, string body) => Text(CanonicalCraftDocument.Encode(Strict(json), body));

    private static JsonObject Strict(string json) => StrictJson.ParseObject(Encoding.UTF8.GetBytes(json), int.MaxValue);

    private static string Spec(params string[] parts) =>
        Path.Combine([FrontmatterSplitTests.SpecDirectory(), "conformance", .. parts]);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
