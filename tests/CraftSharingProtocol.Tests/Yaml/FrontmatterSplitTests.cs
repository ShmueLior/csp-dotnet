using System.Reflection;
using System.Text;
using CraftSharingProtocol.Yaml;

namespace CraftSharingProtocol.Tests.Yaml;

public sealed class FrontmatterSplitTests
{
    [Fact]
    public void Split_Lf_ReturnsFrontmatterAndExactBody()
    {
        var split = Frontmatter.Split(Bytes("---\nname: a\n---\nBody\r\n\n"));

        Assert.Equal("name: a\n", Text(split.Frontmatter));
        Assert.Equal("Body\r\n\n", Text(split.Body));
    }

    [Fact]
    public void Split_Crlf_ReturnsFrontmatterAndExactBody()
    {
        var split = Frontmatter.Split(Bytes("---\r\nname: a\r\n---\r\nBody\r\n"));

        Assert.Equal("name: a\r\n", Text(split.Frontmatter));
        Assert.Equal("Body\r\n", Text(split.Body));
    }

    [Fact]
    public void Split_ClosingDelimiterWithoutLineEnding_Throws()
    {
        Assert.Throws<FormatException>(() => Frontmatter.Split(Bytes("---\nname: a\n---")));
    }

    [Fact]
    public void Split_ClosingDelimiterLineAtEof_HasEmptyBody()
    {
        var split = Frontmatter.Split(Bytes("---\nname: a\n---\n"));

        Assert.Equal("name: a\n", Text(split.Frontmatter));
        Assert.True(split.Body.IsEmpty);
    }

    [Fact]
    public void Split_EmptyFrontmatter_IsAllowed()
    {
        var split = Frontmatter.Split(Bytes("---\n---\nBody"));

        Assert.True(split.Frontmatter.IsEmpty);
        Assert.Equal("Body", Text(split.Body));
    }

    [Fact]
    public void Split_UsesFirstClosingLine()
    {
        var split = Frontmatter.Split(Bytes("---\na: 1\n---\n---\nb\n"));

        Assert.Equal("a: 1\n", Text(split.Frontmatter));
        Assert.Equal("---\nb\n", Text(split.Body));
    }

    [Theory]
    [InlineData("")]
    [InlineData("No frontmatter.\n")]
    [InlineData("---")]
    [InlineData("--- \na: 1\n---\n")]
    [InlineData(" ---\na: 1\n---\n")]
    [InlineData("----\na: 1\n---\n")]
    [InlineData("---\ra: 1\n---\n")]
    [InlineData("---\na: 1\n")]
    [InlineData("---\na: 1\n--- \n")]
    [InlineData("---\na: 1\n ---\n")]
    [InlineData("---\na: 1\n---x\n")]
    [InlineData("---\na: 1\n---\r")]
    [InlineData("---\na: 1\n---\rBody")]
    [InlineData("---\na: 1\n...\n")]
    public void Split_Malformed_Throws(string document)
    {
        Assert.Throws<FormatException>(() => Frontmatter.Split(Bytes(document)));
    }

    [Fact]
    public void Split_ByteOrderMark_Throws()
    {
        byte[] document = [0xEF, 0xBB, 0xBF, .. Bytes("---\na: 1\n---\n")];

        Assert.Throws<FormatException>(() => Frontmatter.Split(document));
    }

    [Fact]
    public void Split_InvalidUtf8_Throws()
    {
        byte[] document = [.. Bytes("---\na: 1\n---\n"), 0xFF];

        Assert.Throws<FormatException>(() => Frontmatter.Split(document));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Split_FrontmatterAtLimit_IsAllowed(string newline)
    {
        var split = Frontmatter.Split(WithFrontmatterOf(Frontmatter.MaxBytes, newline));

        Assert.Equal(Frontmatter.MaxBytes, split.Frontmatter.Length);
        Assert.Equal("Body", Text(split.Body));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Split_FrontmatterOverLimit_Throws(string newline)
    {
        Assert.Throws<FormatException>(() => Frontmatter.Split(WithFrontmatterOf(Frontmatter.MaxBytes + 1, newline)));
    }

    [Fact]
    public void Split_UnclosedOverLimit_Throws()
    {
        var document = Bytes("---\n" + new string('a', Frontmatter.MaxBytes + 1));

        Assert.Throws<FormatException>(() => Frontmatter.Split(document));
    }

    [Theory]
    [InlineData("CRAFT.md")]
    [InlineData("missing-evidence.md")]
    [InlineData("root-evidence.md")]
    [InlineData("supporting-evidence.md")]
    [InlineData("traversal-evidence.md")]
    [InlineData("undeclared-preference.md")]
    public void Split_NativeRevisionFixture_KeepsBodyBytes(string name)
    {
        var bytes = NativeRevision(name);

        var split = Frontmatter.Split(bytes);

        Assert.StartsWith("csp_spec: 0.19.0\n", Text(split.Frontmatter), StringComparison.Ordinal);
        Assert.EndsWith("\n", Text(split.Frontmatter), StringComparison.Ordinal);
        Assert.Equal(0, bytes.Length - 4 - split.Frontmatter.Length - 4 - split.Body.Length);
        Assert.True(bytes.AsSpan(bytes.Length - split.Body.Length).SequenceEqual(split.Body.Span));
    }

    [Fact]
    public void Split_NativeClosingDelimiterAtEof_Throws()
    {
        // craft_document.json closing-delimiter-at-eof: the closing delimiter needs a line ending even with an empty body.
        Assert.Throws<FormatException>(() => Frontmatter.Split(NativeRevision("closing-delimiter-at-eof.md")));
    }

    [Fact]
    public void Split_NativeMissingFrontmatter_Throws()
    {
        Assert.Throws<FormatException>(() => Frontmatter.Split(NativeRevision("missing-frontmatter.md")));
    }

    internal static byte[] NativeRevision(string name) =>
        File.ReadAllBytes(Path.Combine(SpecDirectory(), "conformance", "fixtures", "native-revision", name));

    internal static string SpecDirectory() =>
        typeof(FrontmatterSplitTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "CspSpecDirectory")
            .Value!;

    private static byte[] WithFrontmatterOf(int length, string newline)
    {
        var line = "k: " + new string('a', length - 3 - newline.Length) + newline;
        return Bytes("---" + newline + line + "---" + newline + "Body");
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(ReadOnlyMemory<byte> bytes) => Encoding.UTF8.GetString(bytes.Span);
}
