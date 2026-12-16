using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Tests.Json;

public sealed class StrictJsonTests
{
    [Fact]
    public void ParseObject_ReadsNestedValues()
    {
        var obj = Parse("""{ "a": [1, "x", true, false, null], "b": { "c": -0.5e3 } }""");

        Assert.Equal(5, obj["a"]!.AsArray().Count);
        Assert.Null(obj["a"]![4]);
        Assert.Equal("-0.5e3", obj["b"]!["c"]!.GetValue<JsonElement>().GetRawText());
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("""{"x":{"a":1,"a":2}}""")]
    [InlineData("""{"x":[{"a":1,"\u0061":2}]}""")]
    public void ParseObject_RejectsDuplicateNames(string json) => AssertRejected(json);

    [Fact]
    public void ParseObject_AllowsTheSameNameInSiblingObjects()
    {
        Parse("""{"x":{"a":1},"y":{"a":2}}""");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"a\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("{} {}")]
    [InlineData("{\"a\":NaN}")]
    [InlineData("{\"a\":Infinity}")]
    [InlineData("{\"a\":1,}")]
    [InlineData("{/* c */}")]
    [InlineData("{'a':1}")]
    [InlineData("{\"a\":01}")]
    public void ParseObject_RejectsNonStrictJson(string json) => AssertRejected(json);

    [Fact]
    public void ParseObject_RejectsBom()
    {
        Assert.ThrowsAny<JsonException>(() => StrictJson.ParseObject([0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}'], 100));
    }

    [Theory]
    [InlineData(new byte[] { 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x22, 0xFF, 0x22, 0x7D })]
    [InlineData(new byte[] { 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x22, 0xC3, 0x22, 0x7D })]
    [InlineData(new byte[] { 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x22, 0xED, 0xA0, 0x80, 0x22, 0x7D })]
    [InlineData(new byte[] { 0x7B, 0x22, 0xC0, 0xAF, 0x22, 0x3A, 0x31, 0x7D })]
    public void ParseObject_RejectsInvalidUtf8(byte[] bytes)
    {
        Assert.ThrowsAny<JsonException>(() => StrictJson.ParseObject(bytes, 100));
    }

    [Fact]
    public void ParseObject_ChecksTheByteLimitFirst()
    {
        Assert.NotNull(StrictJson.ParseObject("{}"u8, 2));
        Assert.ThrowsAny<JsonException>(() => StrictJson.ParseObject("{}"u8, 1));

        // Over the limit and malformed: still a size error.
        var ex = Assert.ThrowsAny<JsonException>(() => StrictJson.ParseObject("{{{"u8, 2));
        Assert.Contains("limit", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseObject_LimitsDepthTo64()
    {
        Parse(Nested(StrictJson.MaxDepth));
        AssertRejected(Nested(StrictJson.MaxDepth + 1));
    }

    [Fact]
    public void ParseObject_DecodesEscapes()
    {
        var obj = Parse("""{"s":"\"\\\/\b\f\n\r\t\u00e9\ud83d\ude00x"}""");

        Assert.Equal("\"\\/\b\f\n\r\t\u00e9\U0001F600x", obj["s"]!.GetValue<string>());
    }

    [Fact]
    public void ParseObject_KeepsEscapedLoneSurrogatesForTheCanonicalizer()
    {
        var obj = Parse("""{"\ud800":"\udc00"}""");

        var (key, value) = Assert.Single(obj);
        Assert.Equal("\ud800", key);
        Assert.Equal("\udc00", value!.GetValue<string>());
        Assert.Throws<ArgumentException>(() => CanonicalJson.Serialize(obj));
    }

    private static JsonObject Parse(string json) =>
        StrictJson.ParseObject(Encoding.UTF8.GetBytes(json), StrictJson.ManifestMaxBytes);

    private static void AssertRejected(string json) =>
        Assert.ThrowsAny<JsonException>(() => Parse(json));

    // An object root with depth - 1 nested arrays inside it.
    private static string Nested(int depth) =>
        "{\"a\":" + new string('[', depth - 1) + new string(']', depth - 1) + "}";
}
