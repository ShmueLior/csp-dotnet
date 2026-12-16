using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Tests.Identifiers;

public sealed class UserUriTests
{
    [Theory]
    [InlineData("example.com/alice", "example.com", "alice")]
    [InlineData("Example.COM/Alice", "Example.COM", "Alice")]
    [InlineData("localhost/a", "localhost", "a")]
    [InlineData("git.example.com:8443/team.member", "git.example.com:8443", "team.member")]
    [InlineData("example.com/\u00e9l\u00e8ve", "example.com", "\u00e9l\u00e8ve")]
    [InlineData("a@b/c@d", "a@b", "c@d")]
    public void Parse_AcceptsAndKeepsTheText(string input, string host, string user)
    {
        Assert.True(UserUri.TryParse(input, out var uri));
        Assert.Equal(input, uri.Value);
        Assert.Equal(input, uri.ToString());
        Assert.Equal(host, uri.Host);
        Assert.Equal(user, uri.UserName);
        Assert.Equal(uri, UserUri.Parse(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("alice")]
    [InlineData("/alice")]
    [InlineData("example.com/")]
    [InlineData("example.com/alice/work")]
    [InlineData("example.com//alice")]
    [InlineData("example.com/ali ce")]
    [InlineData(" example.com/alice")]
    [InlineData("example.com/alice ")]
    [InlineData("example.com/alice\n")]
    [InlineData("exam\tple.com/alice")]
    [InlineData("example.com/al\u0000ice")]
    [InlineData("example.com/al\u007fice")]
    [InlineData("example.com/al\u0085ice")]
    [InlineData("example.com/al\u00a0ice")]
    [InlineData("example.com/al\u1680ice")]
    [InlineData("example.com/al\u2003ice")]
    [InlineData("example.com/al\u202fice")]
    [InlineData("example.com/al\u205fice")]
    [InlineData("example.com/al\u3000ice")]
    public void Parse_RejectsInvalidInput(string input)
    {
        Assert.False(UserUri.TryParse(input, out var uri));
        Assert.Equal(default, uri);
        Assert.Throws<FormatException>(() => UserUri.Parse(input));
    }

    [Fact]
    public void Parse_RejectsLineAndParagraphSeparators()
    {
        Assert.False(UserUri.TryParse("example.com/al" + (char)0x2028 + "ice", out _));
        Assert.False(UserUri.TryParse("example.com/al" + (char)0x2029 + "ice", out _));
    }

    [Fact]
    public void Parse_RejectsNull()
    {
        Assert.False(UserUri.TryParse(null, out _));
        Assert.Throws<ArgumentNullException>(() => UserUri.Parse(null!));
    }

    [Fact]
    public void Default_IsEmpty()
    {
        Assert.Equal(string.Empty, default(UserUri).Value);
        Assert.Equal(string.Empty, default(UserUri).Host);
        Assert.Equal(string.Empty, default(UserUri).UserName);
    }
}
