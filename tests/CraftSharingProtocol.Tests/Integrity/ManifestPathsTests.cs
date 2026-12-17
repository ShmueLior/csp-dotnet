using System.Globalization;
using System.Text;
using CraftSharingProtocol.Integrity;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Tests.Integrity;

public sealed class ManifestPathsTests
{
    [Theory]
    [InlineData("references/a.txt")]
    [InlineData("deep/nest/ed/file")]
    [InlineData("refs/café.md")]
    [InlineData("refs/console")]
    [InlineData("refs/COM0")]
    [InlineData("refs/a.b.c")]
    [InlineData("refs/\U0001F600.txt")]
    public void CheckForm_Valid(string path) => Assert.Null(ManifestPaths.CheckForm(path));

    [Theory]
    [InlineData("refs/café.md")] // NFD
    [InlineData("refs/Å")] // Angstrom sign: NFC maps it to U+00C5
    public void CheckForm_NotNfc_Fails(string path) =>
        Assert.Contains("Normalization Form C", ManifestPaths.CheckForm(path), StringComparison.Ordinal);

    [Theory]
    [InlineData("refs/CON")]
    [InlineData("refs/con.txt")]
    [InlineData("refs/Aux.tar.gz")]
    [InlineData("refs/nul ")]
    [InlineData("refs/NUL .txt")]
    [InlineData("refs/COM1")]
    [InlineData("refs/lpt9.log")]
    [InlineData("refs/com¹")]
    [InlineData("PRN/file")]
    public void CheckForm_ReservedDeviceName_Fails(string path) => Assert.NotNull(ManifestPaths.CheckForm(path));

    [Theory]
    [InlineData("")]
    [InlineData("/abs")]
    [InlineData("refs//a")]
    [InlineData("refs/")]
    [InlineData("../outside")]
    [InlineData("refs/.hidden")]
    [InlineData("refs/a.")]
    [InlineData("refs/a ")]
    [InlineData("refs\\a")]
    [InlineData("refs/a:b")]
    [InlineData("refs/a*")]
    [InlineData("refs/a\u0085")]
    [InlineData("refs/a​b")]
    [InlineData("refs/a‮b")]
    [InlineData("refs/a﻿")]
    public void CheckForm_Malformed_Fails(string path) => Assert.NotNull(ManifestPaths.CheckForm(path));

    [Fact]
    public void CheckForm_UnpairedSurrogate_Fails()
    {
        Assert.NotNull(ManifestPaths.CheckForm("refs/" + '\uD800'));
        Assert.NotNull(ManifestPaths.CheckForm("refs/" + '\uDC00' + "x"));
        Assert.NotNull(ManifestPaths.CheckForm("refs/x" + '\uDC00' + '\uD800'));
    }

    [Fact]
    public void CheckForm_ByteLimits()
    {
        var segment255 = new string('a', 253) + "é"; // 255 UTF-8 bytes, 254 chars
        Assert.Null(ManifestPaths.CheckForm("r/" + segment255));
        Assert.Contains("segment", ManifestPaths.CheckForm("r/" + segment255 + "b"), StringComparison.Ordinal);

        var path1024 = string.Join('/', Enumerable.Repeat(new string('a', 99), 10)) + "/" + new string('b', 24); // 1024 bytes
        Assert.Equal(1024, Encoding.UTF8.GetByteCount(path1024));
        Assert.Null(ManifestPaths.CheckForm(path1024));
        Assert.Contains("1024", ManifestPaths.CheckForm(path1024[..^1] + "é"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("refs/A.txt", "refs/a.txt")]
    [InlineData("Refs/a.txt", "refs/b.txt")] // directories collide
    [InlineData("refs/straße", "refs/STRASSE")] // full folding: U+00DF folds to "ss"
    [InlineData("refs/K", "refs/k")] // Kelvin sign
    [InlineData("refs/Σ", "refs/ς")] // capital and final sigma
    [InlineData("craft.md/x", "refs/y")] // collides with CRAFT.md
    [InlineData("Craft_Manifest.JSON/x", "refs/y")] // collides with the manifest
    public void CheckCollisions_CaseFold_Fails(string a, string b) =>
        Assert.Contains("Case Folding", Single(a, b).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("refs/a", "refs/a/b")]
    [InlineData("refs/a/b/c", "refs/a")]
    [InlineData("CRAFT.md/child", "refs/y")]
    public void CheckCollisions_AncestorConflict_Fails(string a, string b) =>
        Assert.Contains("ancestor", Single(a, b).Message, StringComparison.Ordinal);

    [Fact]
    public void CheckCollisions_DistinctPaths_Pass()
    {
        var errors = new List<ValidationError>();
        ManifestPaths.CheckCollisions(["craft_manifest.json", "CRAFT.md", "refs/a", "refs/b", "refs/sub/a", "other/a"], "r", p => p, errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void Normalization_DoesNotDependOnCulture()
    {
        // The projects do not set InvariantGlobalization; normalization must not need culture data either way.
        Assert.False(AppContext.TryGetSwitch("System.Globalization.Invariant", out var invariant) && invariant);
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Null(ManifestPaths.CheckForm("refs/Iı.txt"));
            Assert.NotNull(ManifestPaths.CheckForm("refs/é"));
            Assert.NotEqual(UnicodeCaseFolding.Fold("I"), UnicodeCaseFolding.Fold("ı"));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    private static ValidationError Single(string a, string b)
    {
        var errors = new List<ValidationError>();
        ManifestPaths.CheckCollisions(["craft_manifest.json", "CRAFT.md", a, b], "r", p => p, errors);
        return Assert.Single(errors);
    }
}
