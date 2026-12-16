using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Tests.Yaml;

public sealed class FrontmatterParseMappingTests
{
    // Expected: "null", "true", "false", "s:<string>", "i:<long>" or "d:<double>".
    [Theory]
    [InlineData("", "null")]
    [InlineData("~", "null")]
    [InlineData("null", "null")]
    [InlineData("Null", "null")]
    [InlineData("NULL", "null")]
    [InlineData("nULL", "s:nULL")]
    [InlineData("true", "true")]
    [InlineData("True", "true")]
    [InlineData("TRUE", "true")]
    [InlineData("false", "false")]
    [InlineData("False", "false")]
    [InlineData("FALSE", "false")]
    [InlineData("tRUE", "s:tRUE")]
    [InlineData("yes", "s:yes")]
    [InlineData("no", "s:no")]
    [InlineData("on", "s:on")]
    [InlineData("off", "s:off")]
    [InlineData("y", "s:y")]
    [InlineData("n", "s:n")]
    [InlineData("0", "i:0")]
    [InlineData("-0", "i:0")]
    [InlineData("+12", "i:12")]
    [InlineData("-12", "i:-12")]
    [InlineData("007", "i:7")]
    [InlineData("9223372036854775807", "i:9223372036854775807")]
    [InlineData("9223372036854775808", "d:9.223372036854776E+18")]
    [InlineData("0o17", "i:15")]
    [InlineData("0o8", "s:0o8")]
    [InlineData("-0o17", "s:-0o17")]
    [InlineData("0x1F", "i:31")]
    [InlineData("0xff", "i:255")]
    [InlineData("0xg", "s:0xg")]
    [InlineData("0x", "s:0x")]
    [InlineData("0b101", "s:0b101")]
    [InlineData("1.5", "d:1.5")]
    [InlineData("-1.5", "d:-1.5")]
    [InlineData(".5", "d:0.5")]
    [InlineData("1.", "d:1")]
    [InlineData("1e3", "d:1000")]
    [InlineData("1.0E-2", "d:0.01")]
    [InlineData("+1e+2", "d:100")]
    [InlineData("1e", "s:1e")]
    [InlineData(".", "s:.")]
    [InlineData("1_000", "s:1_000")]
    [InlineData("1:20", "s:1:20")]
    [InlineData("2026-09-21", "s:2026-09-21")]
    [InlineData("0.19.0", "s:0.19.0")]
    [InlineData("retry", "s:retry")]
    [InlineData("'true'", "s:true")]
    [InlineData("\"12\"", "s:12")]
    [InlineData("'null'", "s:null")]
    [InlineData("''", "s:")]
    [InlineData("|\n  12\n", "s:12\n")]
    public void ParseMapping_CoreSchemaScalar(string scalar, string expected)
    {
        var value = Parse("v: " + scalar + "\n")["v"];

        Assert.Equal(expected, Describe(value));
    }

    [Theory]
    [InlineData(".inf")]
    [InlineData("-.Inf")]
    [InlineData("+.INF")]
    [InlineData(".nan")]
    [InlineData(".NaN")]
    [InlineData(".NAN")]
    [InlineData("1e400")]
    public void ParseMapping_NonJsonNumber_Throws(string scalar)
    {
        Assert.Throws<FormatException>(() => Parse("v: " + scalar + "\n"));
    }

    [Theory]
    [InlineData(".Nan")]
    [InlineData("inf")]
    [InlineData("-.nan")]
    public void ParseMapping_NonCoreSpecialSpelling_IsString(string scalar)
    {
        Assert.Equal("s:" + scalar, Describe(Parse("v: " + scalar + "\n")["v"]));
    }

    [Fact]
    public void ParseMapping_NestedStructures()
    {
        var mapping = Parse("b: [x, 1]\na:\n  - k: {}\n    l: []\n  - null\n# comment\n");

        Assert.Equal("""{"b":["x",1],"a":[{"k":{},"l":[]},null]}""", mapping.ToJsonString());
    }

    [Theory]
    [InlineData("%YAML 1.2\n---\na: 1\n")]
    [InlineData("%YAML 1.1\n---\na: 1\n")]
    [InlineData("%TAG !e! tag:example.com,2000:\n---\na: 1\n")]
    [InlineData("%TAG ! !\n---\na: 1\n")]
    [InlineData("%TAG !! tag:yaml.org,2002:\n---\na: 1\n")]
    [InlineData("a: &x 1\n")]
    [InlineData("&x a: 1\n")]
    [InlineData("a: &x [1]\n")]
    [InlineData("a: &x {b: 1}\n")]
    [InlineData("a: [1]\nb: *x\n")]
    [InlineData("a: !custom value\n")]
    [InlineData("a: !!str value\n")]
    [InlineData("a: ! value\n")]
    [InlineData("a: !!seq [1]\n")]
    [InlineData("!!str a: 1\n")]
    [InlineData("--- !!map\na: 1\n")]
    [InlineData("<<: {a: 1}\n")]
    [InlineData("a:\n  <<: {b: 1}\n")]
    [InlineData("? [a]\n: 1\n")]
    [InlineData("? {a: 1}\n: 1\n")]
    [InlineData("1: a\n")]
    [InlineData("true: a\n")]
    [InlineData("null: a\n")]
    [InlineData("~: a\n")]
    [InlineData(": a\n")]
    [InlineData("1.5: a\n")]
    [InlineData("a: 1\na: 2\n")]
    [InlineData("a: 1\n'a': 2\n")]
    [InlineData("a: 1\n\"a\": 2\n")]
    [InlineData("a:\n  b: 1\n  b: 2\n")]
    [InlineData("a: 1\n---\nb: 2\n")]
    [InlineData("a: 1\n...\n---\nb: 2\n")]
    [InlineData("")]
    [InlineData("# only a comment\n")]
    [InlineData("just a string\n")]
    [InlineData("- a\n")]
    [InlineData("a: [1\n")]
    [InlineData("a: b: c\n")]
    [InlineData("a:\n\t- b\n")]
    public void ParseMapping_Rejected_Throws(string yaml)
    {
        Assert.Throws<FormatException>(() => Parse(yaml));
    }

    [Fact]
    public void ParseMapping_QuotedMergeKeyAndBooleanLikeKeys_AreStrings()
    {
        var mapping = Parse("'<<': 1\n'true': 2\nyes: 3\nno: 4\n");

        Assert.Equal(["<<", "true", "yes", "no"], mapping.Select(p => p.Key));
        Assert.Equal(1, (long)mapping["<<"]!);
    }

    [Fact]
    public void ParseMapping_KeysAreCaseSensitive()
    {
        Assert.Equal(2, Parse("a: 1\nA: 2\n").Count);
    }

    [Fact]
    public void ParseMapping_ExplicitSingleDocument_IsAllowed()
    {
        Assert.Equal("""{"a":1}""", Parse("---\na: 1\n...\n").ToJsonString());
    }

    [Fact]
    public void ParseMapping_Crlf_IsAllowed()
    {
        Assert.Equal("""{"a":"x","b":[1]}""", Parse("a: x\r\nb:\r\n  - 1\r\n").ToJsonString());
    }

    [Fact]
    public void ParseMapping_ByteOrderMark_Throws()
    {
        byte[] yaml = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("a: 1\n")];

        Assert.Throws<FormatException>(() => Frontmatter.ParseMapping(yaml));
    }

    [Fact]
    public void ParseMapping_InvalidUtf8_Throws()
    {
        byte[] yaml = [.. Encoding.UTF8.GetBytes("a: \""), 0xFF, (byte)'"'];

        Assert.Throws<FormatException>(() => Frontmatter.ParseMapping(yaml));
    }

    [Fact]
    public void ParseMapping_AtDefaultLimit_IsAllowed()
    {
        var yaml = Encoding.UTF8.GetBytes("a: " + new string('x', Frontmatter.MaxBytes - 4) + "\n");

        Assert.Equal(Frontmatter.MaxBytes, yaml.Length);
        Assert.Single(Frontmatter.ParseMapping(yaml));
    }

    [Fact]
    public void ParseMapping_OverDefaultLimit_Throws()
    {
        var yaml = Encoding.UTF8.GetBytes("a: " + new string('x', Frontmatter.MaxBytes - 3) + "\n");

        Assert.Throws<FormatException>(() => Frontmatter.ParseMapping(yaml));
    }

    [Fact]
    public void ParseMapping_ExplicitLimit_IsCheckedBeforeParsing()
    {
        var yaml = Encoding.UTF8.GetBytes("a: 1\n");

        Assert.Single(Frontmatter.ParseMapping(yaml, yaml.Length));
        Assert.Throws<FormatException>(() => Frontmatter.ParseMapping(yaml, yaml.Length - 1));
    }

    [Fact]
    public void ParseMapping_NestingAtDepthLimit_IsAllowed()
    {
        // The root mapping is level 1; 62 sequences and a scalar make 64.
        var yaml = "a: " + new string('[', 62) + "1" + new string(']', 62) + "\n";

        Assert.Single(Parse(yaml));
    }

    [Fact]
    public void ParseMapping_NestingOverDepthLimit_Throws()
    {
        var yaml = "a: " + new string('[', 63) + "1" + new string(']', 63) + "\n";

        Assert.Throws<FormatException>(() => Parse(yaml));
    }

    [Fact]
    public void ParseMapping_TooManyNodes_Throws()
    {
        var yaml = "a: [" + string.Join(",", Enumerable.Repeat("1", 20_000)) + "]\n";

        Assert.Throws<FormatException>(() => Parse(yaml));
    }

    [Theory]
    [InlineData("yaml_object.yml", true)]
    [InlineData("yaml_duplicate.yml", false)]
    [InlineData("yaml_anchor.yml", false)]
    [InlineData("yaml_alias.yml", false)]
    [InlineData("yaml_tag.yml", false)]
    public void ParseMapping_ParsingFixture(string name, bool valid)
    {
        var bytes = File.ReadAllBytes(Path.Combine(FrontmatterSplitTests.SpecDirectory(), "conformance", "fixtures", "parsing", name));

        if (valid)
        {
            Assert.Equal("""{"name":"retry"}""", Frontmatter.ParseMapping(bytes).ToJsonString());
        }
        else
        {
            Assert.Throws<FormatException>(() => Frontmatter.ParseMapping(bytes));
        }
    }

    [Theory]
    [InlineData("CRAFT.md")]
    [InlineData("closing-delimiter-at-eof.md")]
    [InlineData("missing-evidence.md")]
    [InlineData("root-evidence.md")]
    [InlineData("supporting-evidence.md")]
    [InlineData("traversal-evidence.md")]
    [InlineData("undeclared-preference.md")]
    public void ParseMapping_NativeRevisionFixture(string name)
    {
        var split = Frontmatter.Split(FrontmatterSplitTests.NativeRevision(name));

        var metadata = Frontmatter.ParseMapping(split.Frontmatter.Span);

        Assert.Equal("0.19.0", (string?)metadata["csp_spec"]);
        Assert.Equal("craft_4z3gq4mysx9j79mr9dby5grfgq", (string?)metadata["id"]);
        Assert.Equal("""["procedure"]""", metadata["kinds"]!.ToJsonString());
        var provenance = metadata["provenance"]!.AsArray().Single()!.AsObject();
        Assert.Equal("2026-09-21T13:07:00.000Z", (string?)provenance["at"]);
        Assert.Equal("0.1.0", (string?)provenance["environment"]!["csp.client.version"]);
    }

    private static JsonObject Parse(string yaml) => Frontmatter.ParseMapping(Encoding.UTF8.GetBytes(yaml));

    private static string Describe(JsonNode? node)
    {
        if (node is null)
        {
            return "null";
        }

        return node.GetValueKind() switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.String => "s:" + node.GetValue<string>(),
            JsonValueKind.Number when node.AsValue().TryGetValue<long>(out var l) => "i:" + l.ToString(CultureInfo.InvariantCulture),
            JsonValueKind.Number => "d:" + node.GetValue<double>().ToString("R", CultureInfo.InvariantCulture),
            _ => throw new InvalidOperationException(),
        };
    }
}
