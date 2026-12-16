using CraftSharingProtocol.Integrity;

namespace CraftSharingProtocol.Tests.Integrity;

public sealed class UnicodeCaseFoldingTests
{
    [Theory]
    [InlineData("ABC xyz", "abc xyz")]
    [InlineData("Straße", "strasse")] // F: U+00DF -> ss
    [InlineData("ẞ", "ss")] // F: capital sharp s
    [InlineData("İ", "i̇")] // F: dotted capital I, not the Turkic T mapping
    [InlineData("ı", "ı")] // dotless i has no default folding
    [InlineData("Σςσ", "σσσ")] // C: sigmas
    [InlineData("K", "k")] // Kelvin sign
    [InlineData("ﬃ", "ffi")] // F: three-code-point ligature
    [InlineData("ΐ", "ΐ")] // F: three code points
    [InlineData("\U00010400", "\U00010428")] // supplementary plane (Deseret)
    [InlineData("\U0001E900", "\U0001E922")] // last block in the table (Adlam)
    [InlineData("\uD800x", "\uD800x")] // unpaired surrogate kept
    [InlineData("", "")]
    public void Fold(string value, string expected) => Assert.Equal(expected, UnicodeCaseFolding.Fold(value));

    [Fact]
    public void Fold_UnchangedText_ReturnsSameInstance()
    {
        var value = "already/folded.txt";
        Assert.Same(value, UnicodeCaseFolding.Fold(value));
    }

    [Fact]
    public void Table_IsUnicode16() => Assert.Equal("16.0.0", UnicodeCaseFolding.UnicodeVersion);
}
