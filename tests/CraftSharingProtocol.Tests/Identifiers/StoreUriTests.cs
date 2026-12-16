using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Tests.Identifiers;

public sealed class StoreUriTests
{
    [Theory]
    // csp+file local forms (data-model 2.1).
    [InlineData("csp+file:///srv/crafts", "csp+file:///srv/crafts")]
    [InlineData("csp+file:/srv/crafts", "csp+file:///srv/crafts")]
    [InlineData("csp+file://localhost/srv/crafts", "csp+file:///srv/crafts")]
    [InlineData("csp+file://LocalHost/srv/crafts", "csp+file:///srv/crafts")]
    [InlineData("csp+file:///", "csp+file:///")]
    [InlineData("csp+file:/", "csp+file:///")]
    // Scheme lowercased, DNS host lowercased, path case preserved.
    [InlineData("CSP+FILE:///Srv/Crafts", "csp+file:///Srv/Crafts")]
    [InlineData("csp+file://Server.Example/Share", "csp+file://server.example/Share")]
    [InlineData("csp+file://127.0.0.1/srv", "csp+file://127.0.0.1/srv")]
    // IPv6 literals compressed and lowercased.
    [InlineData("csp+file://[0:0:0:0:0:0:0:1]/srv", "csp+file://[::1]/srv")]
    [InlineData("csp+file://[2001:DB8:0:0:0:0:0:1]/srv", "csp+file://[2001:db8::1]/srv")]
    // Percent escapes: uppercase hex, unreserved decoded, every other file byte encoded, a decoded % stays literal.
    [InlineData("csp+file:///srv/team%20crafts", "csp+file:///srv/team%20crafts")]
    [InlineData("csp+file:///srv/a%3ab%2c", "csp+file:///srv/a%3Ab%2C")]
    [InlineData("csp+file:///srv/%61%7E", "csp+file:///srv/a~")]
    [InlineData("csp+file:///srv/a:b@c", "csp+file:///srv/a%3Ab%40c")]
    [InlineData("csp+file:///srv/%2541", "csp+file:///srv/%2541")]
    [InlineData("csp+file:///srv/...", "csp+file:///srv/...")]
    [InlineData("csp+file:///srv/%C3%A9", "csp+file:///srv/%C3%A9")]
    // csp+https: shared rules, port 443 omitted, reserved characters keep their spelling.
    [InlineData("CSP+HTTPS://GitHub.com/alice/store", "csp+https://github.com/alice/store")]
    [InlineData("csp+https://example.com:443/store", "csp+https://example.com/store")]
    [InlineData("csp+https://example.com:08443/store", "csp+https://example.com:8443/store")]
    [InlineData("csp+https://[::1]:8443/store", "csp+https://[::1]:8443/store")]
    [InlineData("csp+https://example.com/a:b/%3a/%7e", "csp+https://example.com/a:b/%3A/~")]
    [InlineData("csp+https://example.com/", "csp+https://example.com/")]
    [InlineData("csp+https://EXAMPLE.com:8443/Alice/Work", "csp+https://example.com:8443/Alice/Work")]
    [InlineData("csp+https://xn--bcher-kva.example/s", "csp+https://xn--bcher-kva.example/s")]
    [InlineData("csp+https://[2001:DB8:0:0:0:0:0:1]/s", "csp+https://[2001:db8::1]/s")]
    [InlineData("csp+https://[2001:db8::1]:443/s", "csp+https://[2001:db8::1]/s")]
    [InlineData("csp+https://127.0.0.1:1/s", "csp+https://127.0.0.1:1/s")]
    [InlineData("csp+https://example.com:65535/s", "csp+https://example.com:65535/s")]
    [InlineData("csp+https://example.com/a%3ab", "csp+https://example.com/a%3Ab")]
    [InlineData("csp+https://example.com/%7Euser/%41", "csp+https://example.com/~user/A")]
    [InlineData("csp+https://example.com/a,b;c=d/e'f", "csp+https://example.com/a,b;c=d/e'f")]
    [InlineData("csp+https://example.com/a%2Cb", "csp+https://example.com/a%2Cb")]
    [InlineData("csp+https://example.com/%2541", "csp+https://example.com/%2541")]
    [InlineData("csp+https://example.com/%C3%A9", "csp+https://example.com/%C3%A9")]
    [InlineData("csp+https://example.com/...", "csp+https://example.com/...")]
    // Unrecognized csp+ schemes are kept verbatim.
    [InlineData("csp+demo://Alice/Store", "csp+demo://Alice/Store")]
    [InlineData("CSP+Demo://a/%7e", "CSP+Demo://a/%7e")]
    public void Parse_NormalizesValidInput(string input, string expected)
    {
        Assert.True(StoreUri.TryParse(input, out var uri));
        Assert.Equal(expected, uri.Value);
        Assert.Equal(expected, uri.ToString());
        Assert.Equal(uri, StoreUri.Parse(expected));
    }

    [Theory]
    [InlineData("")]
    [InlineData("file:///srv/crafts")]
    [InlineData("https://example.com/crafts")]
    [InlineData("csp+:///srv")]
    [InlineData("csp+1x://a/b")]
    [InlineData("csp+file:crafts")]
    [InlineData("csp+file://host")]
    // Empty, . and .. segments, including percent-encoded dots; never repaired.
    [InlineData("csp+file:///srv/../secret")]
    [InlineData("csp+file:///srv/./secret")]
    [InlineData("csp+file:///srv/%2e%2E/secret")]
    [InlineData("csp+file:///srv/%2E")]
    [InlineData("csp+file:///srv/.%2e")]
    [InlineData("csp+file:///srv//secret")]
    [InlineData("csp+file:////srv")]
    [InlineData("csp+file:///srv/")]
    // Encoded /, \ and NUL; malformed escapes.
    [InlineData("csp+file:///a%2fb/%2F")]
    [InlineData("csp+file:///a%2Fb")]
    [InlineData("csp+file:///a%5cb")]
    [InlineData("csp+file:///a%00b")]
    [InlineData("csp+file:///srv/%xx")]
    [InlineData("csp+file:///srv/%4")]
    [InlineData("csp+file:///srv/a b")]
    [InlineData("csp+file:///srv/\u00e9")]
    [InlineData("csp+file:///srv?q")]
    [InlineData("csp+file:///srv#frag")]
    // Hosts: no ports on file, no percent-encoded hosts, no trailing dots, valid IP literals only.
    [InlineData("csp+file://localhost:80/srv/crafts")]
    [InlineData("csp+file://[1:2:3]/srv/crafts")]
    [InlineData("csp+file://[fe80::1%25eth0]/srv")]
    [InlineData("csp+file://%65xample.com/srv")]
    [InlineData("csp+file://example.com./srv")]
    [InlineData("csp+file://-bad.example/srv")]
    [InlineData("csp+file://ex_ample.com/srv")]
    [InlineData("csp+https://%65xample.com/store")]
    [InlineData("csp+https://example.com./store")]
    [InlineData("csp+https://user@example.com/store")]
    [InlineData("csp+https://example.com")]
    [InlineData("csp+https:///store")]
    [InlineData("csp+https://:443/store")]
    [InlineData("csp+https://example.com:/store")]
    [InlineData("csp+https://example.com:0/store")]
    [InlineData("csp+https://example.com:65536/store")]
    [InlineData("csp+https://example.com:12a/store")]
    [InlineData("csp+https://example.com/srv/../secret")]
    [InlineData("csp+https://example.com/srv//secret")]
    [InlineData("csp+https://example.com/srv/")]
    [InlineData("csp+https://example.com/a%5cb")]
    [InlineData("csp+https://example.com/a%2Fb")]
    [InlineData("csp+https://example.com/a%00b")]
    [InlineData("csp+https://example.com/%2e%2e/b")]
    [InlineData("csp+https://example.com/./b")]
    [InlineData("csp+https://example.com/a?q=1")]
    [InlineData("csp+https://example.com/a#frag")]
    [InlineData("csp+https://example.com?q=1")]
    [InlineData("csp+https://user:pw@example.com/a")]
    [InlineData("csp+https://example.com:99999/a")]
    [InlineData("csp+https://example.com:-1/a")]
    [InlineData("csp+https://[::1/a")]
    [InlineData("csp+https://[::1]x/a")]
    [InlineData("csp+https://[fe80::1%25eth0]/a")]
    [InlineData("csp+https://exa mple.com/a")]
    [InlineData("csp+https://b\u00fccher.example/a")]
    [InlineData("csp+https:/example.com/a")]
    [InlineData("csp+https:example.com/a")]
    // Other schemes still follow the shared grammar.
    [InlineData("csp+demo:alice")]
    [InlineData("csp+demo://alice")]
    [InlineData("csp+demo://a/b c")]
    [InlineData("csp+demo://a/%zz")]
    public void TryParse_RejectsInvalidInput(string input)
    {
        Assert.False(StoreUri.TryParse(input, out var uri));
        Assert.Equal(default, uri);
        Assert.Throws<FormatException>(() => StoreUri.Parse(input));
    }

    [Fact]
    public void TryParse_RejectsNull()
    {
        Assert.False(StoreUri.TryParse(null, out _));
        Assert.Throws<ArgumentNullException>(() => StoreUri.Parse(null!));
    }

    [Theory]
    [InlineData("csp+file:///srv", "csp+file", true)]
    [InlineData("CSP+HTTPS://example.com/s", "csp+https", true)]
    [InlineData("CSP+Demo://a/b", "CSP+Demo", false)]
    public void Scheme_IsReported(string input, string scheme, bool recognized)
    {
        var uri = StoreUri.Parse(input);

        Assert.Equal(scheme, uri.Scheme);
        Assert.Equal(recognized, uri.IsRecognizedScheme);
    }

    [Fact]
    public void Default_IsEmpty()
    {
        Assert.Equal(string.Empty, default(StoreUri).Value);
        Assert.Equal(string.Empty, default(StoreUri).Scheme);
    }
}
