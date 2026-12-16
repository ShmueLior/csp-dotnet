using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Json;

namespace CraftSharingProtocol.Tests.Json;

public sealed class CanonicalJsonTests
{
    // RFC 8785 appendix B, checked with Node.
    [Theory]
    [InlineData("0000000000000000", "0")]
    [InlineData("8000000000000000", "0")]
    [InlineData("0000000000000001", "5e-324")]
    [InlineData("8000000000000001", "-5e-324")]
    [InlineData("7fefffffffffffff", "1.7976931348623157e+308")]
    [InlineData("ffefffffffffffff", "-1.7976931348623157e+308")]
    [InlineData("4340000000000000", "9007199254740992")]
    [InlineData("c340000000000000", "-9007199254740992")]
    [InlineData("4430000000000000", "295147905179352830000")]
    [InlineData("44b52d02c7e14af5", "9.999999999999997e+22")]
    [InlineData("44b52d02c7e14af6", "1e+23")]
    [InlineData("44b52d02c7e14af7", "1.0000000000000001e+23")]
    [InlineData("444b1ae4d6e2ef4e", "999999999999999700000")]
    [InlineData("444b1ae4d6e2ef4f", "999999999999999900000")]
    [InlineData("444b1ae4d6e2ef50", "1e+21")]
    [InlineData("3eb0c6f7a0b5ed8c", "9.999999999999997e-7")]
    [InlineData("3eb0c6f7a0b5ed8d", "0.000001")]
    [InlineData("41b3de4355555553", "333333333.3333332")]
    [InlineData("41b3de4355555554", "333333333.33333325")]
    [InlineData("41b3de4355555555", "333333333.3333333")]
    [InlineData("41b3de4355555556", "333333333.3333334")]
    [InlineData("41b3de4355555557", "333333333.33333343")]
    [InlineData("becbf647612f3696", "-0.0000033333333333333333")]
    [InlineData("43143ff3c1cb0959", "1424953923781206.2")]
    public void FormatNumber_MatchesRfc8785AppendixB(string bits, string expected)
    {
        Assert.Equal(expected, CanonicalJson.FormatNumber(FromBits(bits)));
    }

    [Theory]
    [InlineData("7fffffffffffffff")]
    [InlineData("7ff0000000000000")]
    [InlineData("fff0000000000000")]
    public void FormatNumber_RejectsNonFinite(string bits)
    {
        Assert.Throws<ArgumentException>(() => CanonicalJson.FormatNumber(FromBits(bits)));
    }

    [Fact]
    public void FormatNumber_MatchesNodeForRandomDoubles()
    {
        var path = Path.Combine(Metadata("CspSpecDirectory"), "..", "..", "tests", "CraftSharingProtocol.Tests", "Json", "ecmascript-number-vectors.txt");
        var vectors = File.ReadAllLines(path).Where(l => l.Length > 0 && l[0] != '#').ToList();

        Assert.Equal(2000, vectors.Count);
        foreach (var line in vectors)
        {
            var parts = line.Split(' ');
            Assert.Equal(parts[1], CanonicalJson.FormatNumber(FromBits(parts[0])));
        }
    }

    // RFC 8785 section 3.2.3.
    [Fact]
    public void Serialize_MatchesTheRfc8785Example()
    {
        var input = """
            {
              "numbers": [333333333.33333329, 1E30, 4.50,
                          2e-3, 0.000000000000000000000000001],
              "string": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/",
              "literals": [null, true, false]
            }
            """;
        var expected = """{"literals":[null,true,false],"numbers":[333333333.3333333,1e+30,4.5,0.002,1e-27],"string":"€$\u000f\nA'B\"\\\\\"/"}""";

        Assert.Equal(expected, Canonical(input));
    }

    [Fact]
    public void Serialize_SortsByUtf16CodeUnits()
    {
        // U+FB33 sorts after U+1F600 in UTF-16 (0xD83D) but before it in code points.
        Assert.Equal("{\"\\r\":1,\"1\":2,\"\u00f6\":3,\"\U0001F600\":4,\"\uFB33\":5}", Canonical("{\"\uFB33\":5,\"\U0001F600\":4,\"\u00f6\":3,\"1\":2,\"\\r\":1}"));
    }

    [Fact]
    public void Serialize_EscapesOnlyWhatRfc8785Requires()
    {
        var all = new StringBuilder();
        for (var c = 0; c < 0x80; c++)
        {
            all.Append((char)c);
        }

        all.Append("\u2028\u00e9");
        var json = Encoding.UTF8.GetString(CanonicalJson.Serialize(JsonValue.Create(all.ToString())));

        Assert.StartsWith("\"\\u0000\\u0001\\u0002\\u0003\\u0004\\u0005\\u0006\\u0007\\b\\t\\n\\u000b\\f\\r\\u000e\\u000f\\u0010", json, StringComparison.Ordinal);
        Assert.EndsWith("\\u001e\\u001f !\\\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\\\]^_`abcdefghijklmnopqrstuvwxyz{|}~\u007f\u2028\u00e9\"", json, StringComparison.Ordinal);
    }

    // Lone surrogates do not survive xunit test data serialization, so the strings are built here.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Serialize_RejectsLoneSurrogates(int index)
    {
        var text = new[] { "\ud800", "\udc00", "a\ud800b", "\udc00\ud800" }[index];
        Assert.Throws<ArgumentException>(() => CanonicalJson.Serialize(JsonValue.Create(text)));
        Assert.Throws<ArgumentException>(() => CanonicalJson.Serialize(new JsonObject { [text] = 1 }));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Serialize_RejectsNonFiniteDoubles(double value)
    {
        Assert.Throws<ArgumentException>(() => CanonicalJson.Serialize(new JsonArray(JsonValue.Create(value))));
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("-1e400")]
    [InlineData("9007199254740993")]
    [InlineData("-9007199254740993")]
    [InlineData("295147905179352830000")]
    public void Serialize_RejectsNumbersBinary64CannotHold(string number)
    {
        var parsed = StrictJson.ParseObject(Encoding.UTF8.GetBytes("{\"n\":" + number + "}"), 100);

        Assert.Throws<ArgumentException>(() => CanonicalJson.Serialize(parsed));
    }

    [Theory]
    [InlineData("9007199254740991", "9007199254740991")]
    [InlineData("9007199254740992", "9007199254740992")]
    [InlineData("-9007199254740992", "-9007199254740992")]
    [InlineData("295147905179352825856", "295147905179352830000")]
    [InlineData("-0", "0")]
    [InlineData("-0.0", "0")]
    [InlineData("1.0", "1")]
    [InlineData("1E2", "100")]
    [InlineData("0.1e-6", "1e-7")]
    [InlineData("1e21", "1e+21")]
    [InlineData("123456789012345678901e-1", "12345678901234567000")]
    public void Serialize_ConvertsRawNumbers(string number, string expected)
    {
        Assert.Equal("{\"n\":" + expected + "}", Canonical("{\"n\":" + number + "}"));
    }

    [Fact]
    public void Serialize_HandlesClrNumberValues()
    {
        var value = new JsonArray(JsonValue.Create(4.5), JsonValue.Create(7), JsonValue.Create(10_000_000_000L), JsonValue.Create(0.1f), JsonValue.Create(1.50m));

        Assert.Equal("[4.5,7,10000000000,0.1,1.5]", Encoding.UTF8.GetString(CanonicalJson.Serialize(value)));
    }

    [Fact]
    public void Sha256Digest_HashesTheCanonicalBytes()
    {
        // SHA-256 of "{}".
        Assert.Equal("sha256:44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a", CanonicalJson.Sha256Digest(new JsonObject()).Value);
    }

    private static string Canonical(string json) =>
        Encoding.UTF8.GetString(CanonicalJson.Serialize(StrictJson.ParseObject(Encoding.UTF8.GetBytes(json), StrictJson.ManifestMaxBytes)));

    private static double FromBits(string hex) =>
        BitConverter.Int64BitsToDouble(long.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    private static string Metadata(string key) =>
        typeof(CanonicalJsonTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == key)
            .Value!;
}
