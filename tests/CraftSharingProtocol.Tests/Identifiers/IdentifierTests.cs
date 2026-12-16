using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Tests.Identifiers;

public sealed class IdentifierTests
{
    private const string Id = "craft_4z3gq4mysx9j79mr9dby5grfgq";
    private const string Digest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData(Id)]
    [InlineData("craft_48m7ma64yc8zsag09zsd2xr2gf")]
    public void CraftId_AcceptsUuidV4TypeIds(string value)
    {
        Assert.True(CraftId.TryParse(value, out var id));
        Assert.Equal(value, id.Value);
        Assert.Equal(value, CraftId.Parse(value).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("craft_")]
    [InlineData("user_4z3gq4mysx9j79mr9dby5grfgq")]
    [InlineData("CRAFT_4Z3GQ4MYSX9J79MR9DBY5GRFGQ")]
    [InlineData("craft_4Z3GQ4MYSX9J79MR9DBY5GRFGQ")]
    [InlineData("craft_4z3gq4mysx9j79mr9dby5grfg")] // 25 characters
    [InlineData("craft_4z3gq4mysx9j79mr9dby5grfgqq")] // 27 characters
    [InlineData("craft_8z3gq4mysx9j79mr9dby5grfgq")] // overflows 128 bits
    [InlineData("craft_4z3gq4mysx9j79mr9dby5grfgu")] // 'u' is not in the alphabet
    [InlineData("craft_4z3gq4mysx9j79mr9dby5grfgl")] // 'l' is not in the alphabet
    [InlineData("craft_00000000000008000000000000")] // version 4, wrong variant
    [InlineData("craft_4z3gq4mysx0j79mr9dby5grfgq")] // version 0
    [InlineData("craft_01h455vb4pex5vsknk084sn02q")] // UUIDv7 (TypeID default)
    [InlineData("craft_4z3gq4mysx9j79mr9dby5grfgq ")]
    public void CraftId_RejectsOtherIds(string value)
    {
        Assert.False(CraftId.TryParse(value, out var id));
        Assert.Equal(default, id);
        Assert.Throws<FormatException>(() => CraftId.Parse(value));
    }

    [Fact]
    public void RevisionDigest_ParsesLowercaseSha256()
    {
        var digest = RevisionDigest.Parse(Digest);

        Assert.Equal(Digest, digest.Value);
        Assert.Equal(Digest[7..], digest.Hex);
        Assert.Equal(digest, RevisionDigest.Parse(Digest));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("sha256:0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("SHA256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    [InlineData("sha512:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void RevisionDigest_RejectsOtherText(string value)
    {
        Assert.False(RevisionDigest.TryParse(value, out _));
        Assert.Throws<FormatException>(() => RevisionDigest.Parse(value));
    }

    [Fact]
    public void Default_ValuesAreEmpty()
    {
        Assert.Equal(string.Empty, default(RevisionDigest).Value);
        Assert.Equal(string.Empty, default(RevisionDigest).Hex);
        Assert.Equal(string.Empty, default(CraftId).Value);
        Assert.Equal(string.Empty, default(CraftUri).Value);
        Assert.Equal(string.Empty, default(Timestamp).Value);
    }

    [Theory]
    [InlineData("csp+file:///srv/crafts#" + Id, "csp+file:///srv/crafts#" + Id, false)]
    [InlineData("csp+file:/srv/crafts#" + Id, "csp+file:///srv/crafts#" + Id, false)]
    [InlineData("CSP+FILE://localhost/srv/crafts#" + Id + "@" + Digest, "csp+file:///srv/crafts#" + Id + "@" + Digest, true)]
    [InlineData("csp+https://Example.com/alice/work#" + Id, "csp+https://example.com/alice/work#" + Id, false)]
    [InlineData("csp+demo://a/b#" + Id, "csp+demo://a/b#" + Id, false)]
    public void CraftUri_ParsesAndNormalizesTheStore(string input, string expected, bool pinned)
    {
        var uri = CraftUri.Parse(input);

        Assert.Equal(expected, uri.Value);
        Assert.Equal(pinned, uri.IsPinned);
        Assert.Equal(Id, uri.Id.Value);
        Assert.Equal(pinned ? Digest : null, uri.Revision?.Value);
        Assert.Equal(uri, CraftUri.Parse(expected));
    }

    [Theory]
    [InlineData("")]
    [InlineData("csp+file:///srv/crafts")]
    [InlineData("csp+file:///srv/crafts#")]
    [InlineData("csp+file:///srv/crafts#api-clients__retry")]
    [InlineData("csp+file:///srv/crafts#" + Id + "@")]
    [InlineData("csp+file:///srv/crafts#" + Id + "@sha256:abc")]
    [InlineData("csp+file:///srv/crafts#" + Id + "@" + Digest + "@" + Digest)]
    [InlineData("csp+file:///srv/crafts#" + Id + "#x")]
    [InlineData("csp+file:///srv/%xx#" + Id)]
    [InlineData("csp+file:crafts#" + Id)]
    [InlineData("csp+file://localhost:80/srv/crafts#" + Id)]
    public void CraftUri_RejectsInvalidInput(string input)
    {
        Assert.False(CraftUri.TryParse(input, out _));
        Assert.Throws<FormatException>(() => CraftUri.Parse(input));
    }

    [Fact]
    public void CraftUri_PinReplacesTheDigest()
    {
        var unpinned = CraftUri.Parse("csp+file:///srv#" + Id);
        var other = RevisionDigest.Parse("sha256:" + new string('f', 64));

        var pinned = unpinned.Pin(RevisionDigest.Parse(Digest));
        var repinned = pinned.Pin(other);

        Assert.False(unpinned.IsPinned);
        Assert.Equal("csp+file:///srv#" + Id + "@" + Digest, pinned.Value);
        Assert.Equal(other, repinned.Revision);
        Assert.Equal(unpinned.Store, repinned.Store);
        Assert.Throws<ArgumentException>(() => unpinned.Pin(default));
    }

    [Theory]
    [InlineData("2026-09-21T13:07:00.000Z")]
    [InlineData("2016-12-31T23:59:59.999Z")]
    [InlineData("2024-02-29T00:00:00.000Z")]
    [InlineData("0001-01-01T00:00:00.000Z")]
    [InlineData("9999-12-31T23:59:59.999Z")]
    public void Timestamp_AcceptsValidDateTimes(string value)
    {
        var timestamp = Timestamp.Parse(value);

        Assert.Equal(value, timestamp.Value);
        Assert.Equal(TimeSpan.Zero, timestamp.Instant.Offset);
        Assert.Equal(value, timestamp.Instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-01-01T24:00:00.000Z")]
    [InlineData("2026-01-01T23:60:00.000Z")]
    [InlineData("2016-12-31T23:59:60.000Z")]
    [InlineData("2026-02-30T12:00:00.000Z")]
    [InlineData("2025-02-29T12:00:00.000Z")]
    [InlineData("2026-04-31T12:00:00.000Z")]
    [InlineData("2026-13-01T12:00:00.000Z")]
    [InlineData("2026-00-01T12:00:00.000Z")]
    [InlineData("2026-01-00T12:00:00.000Z")]
    [InlineData("0000-01-01T00:00:00.000Z")]
    [InlineData("2026-01-01T12:00:00Z")]
    [InlineData("2026-01-01T12:00:00.00Z")]
    [InlineData("2026-01-01T12:00:00.000+00:00")]
    [InlineData("2026-01-01t12:00:00.000Z")]
    [InlineData("2026-01-01T12:00:00.000z")]
    [InlineData("2026-01-01T12:00:00.000Z\n")]
    [InlineData("2026-01-01 12:00:00.000Z")]
    [InlineData("٢٠٢٦-01-01T12:00:00.000Z")]
    public void Timestamp_RejectsInvalidDateTimes(string value)
    {
        Assert.False(Timestamp.TryParse(value, out _));
        Assert.Throws<FormatException>(() => Timestamp.Parse(value));
    }
}
