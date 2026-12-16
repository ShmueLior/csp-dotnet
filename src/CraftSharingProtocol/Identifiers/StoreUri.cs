using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CraftSharingProtocol.Identifiers;

/// <summary>
/// The address of a CSP store: <c>csp+</c>, a location scheme, <c>://</c> and a location (data-model 2.1).
/// </summary>
/// <remarks>
/// <para>
/// Parsing normalizes <c>csp+file</c> and <c>csp+https</c> input as required by "StoreUri normalization": the
/// scheme and DNS hosts are lowercased, the <c>csp+file</c> local forms <c>csp+file:/path</c> and
/// <c>csp+file://localhost/path</c> become <c>csp+file:///path</c>, IPv6 literals are compressed, percent escapes
/// use uppercase hex, and HTTPS port 443 is omitted. Empty, <c>.</c> and <c>..</c> segments, a trailing slash
/// other than the root, and encoded <c>/</c>, <c>\</c> or NUL are rejected, never repaired.
/// </para>
/// <para>
/// A <c>csp+</c> URI with any other location scheme is checked against the shared grammar and kept verbatim.
/// </para>
/// </remarks>
public readonly record struct StoreUri
{
    private const string FileScheme = "csp+file";
    private const string HttpsScheme = "csp+https";

    private readonly string? _value;

    private StoreUri(string value, int schemeLength)
    {
        _value = value;
        SchemeLength = schemeLength;
    }

    /// <summary>The normalized URI text. Empty for <see langword="default"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>The complete URI scheme, for example <c>csp+file</c>. Lowercase for <c>csp+file</c> and <c>csp+https</c>.</summary>
    public string Scheme => _value is null ? string.Empty : _value[..SchemeLength];

    /// <summary><see langword="true"/> when the location scheme is one this library normalizes (<c>csp+file</c> or <c>csp+https</c>).</summary>
    public bool IsRecognizedScheme => Scheme is FileScheme or HttpsScheme;

    private int SchemeLength { get; }

    /// <summary>Parses and normalizes a StoreUri.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The normalized StoreUri.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not a valid StoreUri.</exception>
    public static StoreUri Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var result)
            ? result
            : throw new FormatException($"'{value}' is not a valid StoreUri.");
    }

    /// <summary>Tries to parse and normalize a StoreUri.</summary>
    /// <param name="value">The text.</param>
    /// <param name="result">The normalized StoreUri, or <see langword="default"/> on failure.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid StoreUri.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out StoreUri result)
    {
        result = default;
        if (value is null || !value.StartsWith("csp+", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0 || !IsLocationScheme(value.AsSpan(4, colon - 4)))
        {
            return false;
        }

        var scheme = value[..colon].ToLowerInvariant();
        var rest = value.AsSpan(colon + 1);
        string? normalized = scheme switch
        {
            FileScheme => NormalizeFile(rest),
            HttpsScheme => NormalizeHttps(rest),
            _ => IsOtherLocation(rest) ? value : null,
        };

        if (normalized is null)
        {
            return false;
        }

        result = new StoreUri(normalized, colon);
        return true;
    }

    /// <summary>Returns <see cref="Value"/>.</summary>
    /// <returns>The normalized URI text.</returns>
    public override string ToString() => Value;

    private static bool IsLocationScheme(ReadOnlySpan<char> scheme)
    {
        if (scheme.IsEmpty || !char.IsAsciiLetter(scheme[0]))
        {
            return false;
        }

        foreach (var c in scheme)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    // csp+file: "//" [host] absolute-path, or the local form absolute-path. The host "localhost" means no host.
    private static string? NormalizeFile(ReadOnlySpan<char> rest)
    {
        var host = string.Empty;
        ReadOnlySpan<char> path;
        if (rest.StartsWith("//"))
        {
            var authority = rest[2..];
            var slash = authority.IndexOf('/');
            if (slash < 0)
            {
                return null;
            }

            if (slash > 0)
            {
                var normalizedHost = NormalizeHost(authority[..slash]);
                if (normalizedHost is null)
                {
                    return null;
                }

                host = normalizedHost == "localhost" ? string.Empty : normalizedHost;
            }

            path = authority[slash..];
        }
        else if (rest.StartsWith("/"))
        {
            path = rest;
        }
        else
        {
            return null;
        }

        var normalizedPath = NormalizePath(path, encodeAll: true);
        return normalizedPath is null ? null : $"{FileScheme}://{host}{normalizedPath}";
    }

    // csp+https: "//" host [":" port] absolute-path. No userinfo, query or fragment.
    private static string? NormalizeHttps(ReadOnlySpan<char> rest)
    {
        if (!rest.StartsWith("//"))
        {
            return null;
        }

        var authority = rest[2..];
        var slash = authority.IndexOf('/');
        if (slash <= 0)
        {
            return null;
        }

        var hostAndPort = authority[..slash];
        var portStart = hostAndPort.StartsWith("[") ? hostAndPort.IndexOf("]:") + 1 : hostAndPort.IndexOf(':');
        var hostPart = portStart > 0 ? hostAndPort[..portStart] : hostAndPort;
        var host = NormalizeHost(hostPart);
        if (host is null)
        {
            return null;
        }

        var port = string.Empty;
        if (portStart > 0)
        {
            var digits = hostAndPort[(portStart + 1)..];
            if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9'))
            {
                return null;
            }

            digits = digits.TrimStart('0');
            if (digits.IsEmpty || digits.Length > 5)
            {
                return null;
            }

            var number = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
            if (number > 65535)
            {
                return null;
            }

            port = number == 443 ? string.Empty : ":" + number.ToString(CultureInfo.InvariantCulture);
        }

        var normalizedPath = NormalizePath(authority[slash..], encodeAll: false);
        return normalizedPath is null ? null : $"{HttpsScheme}://{host}{port}{normalizedPath}";
    }

    // An ASCII DNS name (lowercased) or a bracketed IP literal. Percent-encoded hosts and trailing dots are rejected.
    private static string? NormalizeHost(ReadOnlySpan<char> host)
    {
        if (host.IsEmpty)
        {
            return null;
        }

        if (host[0] == '[')
        {
            if (host.Length < 3 || host[^1] != ']')
            {
                return null;
            }

            var literal = host[1..^1];
            if (literal[0] is 'v' or 'V')
            {
                return IsIpFuture(literal) ? host.ToString().ToLowerInvariant() : null;
            }

            if (literal.Contains('%') || !IPAddress.TryParse(literal, out var address) || address.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return null;
            }

            return "[" + address.ToString() + "]";
        }

        foreach (var label in host.ToString().Split('.'))
        {
            if (label.Length == 0 || label[0] == '-' || label[^1] == '-')
            {
                return null;
            }

            foreach (var c in label)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                {
                    return null;
                }
            }
        }

        return host.ToString().ToLowerInvariant();
    }

    // RFC 3986 IPvFuture: "v" 1*HEXDIG "." 1*( unreserved / sub-delims / ":" ).
    private static bool IsIpFuture(ReadOnlySpan<char> literal)
    {
        var dot = literal.IndexOf('.');
        if (dot < 2 || dot == literal.Length - 1)
        {
            return false;
        }

        foreach (var c in literal[1..dot])
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        foreach (var c in literal[(dot + 1)..])
        {
            if (!IsUnreserved(c) && !IsSubDelim(c) && c != ':')
            {
                return false;
            }
        }

        return true;
    }

    // Decodes each segment exactly once and re-encodes it. With encodeAll (csp+file), every byte that is not
    // unreserved is percent-encoded; otherwise (csp+https) a reserved character keeps its original spelling.
    private static string? NormalizePath(ReadOnlySpan<char> path, bool encodeAll)
    {
        if (path.SequenceEqual("/"))
        {
            return "/";
        }

        var output = new StringBuilder(path.Length + 8);
        var bytes = new List<(byte Value, bool Encoded)>();
        foreach (var segment in path[1..].ToString().Split('/'))
        {
            if (segment.Length == 0)
            {
                return null; // empty segment, "//", or trailing slash
            }

            bytes.Clear();
            for (var i = 0; i < segment.Length; i++)
            {
                var c = segment[i];
                if (c == '%')
                {
                    if (i + 2 >= segment.Length || !char.IsAsciiHexDigit(segment[i + 1]) || !char.IsAsciiHexDigit(segment[i + 2]))
                    {
                        return null;
                    }

                    var b = (byte)((HexValue(segment[i + 1]) << 4) | HexValue(segment[i + 2]));
                    if (b is (byte)'/' or (byte)'\\' or 0)
                    {
                        return null;
                    }

                    bytes.Add((b, true));
                    i += 2;
                }
                else if (IsPathChar(c))
                {
                    bytes.Add(((byte)c, false));
                }
                else
                {
                    return null;
                }
            }

            if (IsDotSegment(bytes))
            {
                return null;
            }

            output.Append('/');
            foreach (var (b, encoded) in bytes)
            {
                var c = (char)b;
                if (b < 0x80 && IsUnreserved(c))
                {
                    output.Append(c);
                }
                else if (encodeAll || encoded)
                {
                    output.Append('%').Append(Convert.ToHexString([b]));
                }
                else
                {
                    output.Append(c);
                }
            }
        }

        return output.ToString();
    }

    private static bool IsDotSegment(List<(byte Value, bool Encoded)> bytes) =>
        bytes.Count is 1 or 2 && bytes.TrueForAll(b => b.Value == (byte)'.');

    // Other location schemes: "//" 1*( segment "/" ) segment, segment = *pchar.
    private static bool IsOtherLocation(ReadOnlySpan<char> rest)
    {
        if (!rest.StartsWith("//"))
        {
            return false;
        }

        var location = rest[2..];
        if (!location.Contains('/'))
        {
            return false;
        }

        for (var i = 0; i < location.Length; i++)
        {
            var c = location[i];
            if (c == '%')
            {
                if (i + 2 >= location.Length || !char.IsAsciiHexDigit(location[i + 1]) || !char.IsAsciiHexDigit(location[i + 2]))
                {
                    return false;
                }

                i += 2;
            }
            else if (c != '/' && !IsPathChar(c))
            {
                return false;
            }
        }

        return true;
    }

    private static int HexValue(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

    private static bool IsUnreserved(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~';

    private static bool IsSubDelim(char c) => c is '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=';

    // RFC 3986 pchar without pct-encoded.
    private static bool IsPathChar(char c) => IsUnreserved(c) || IsSubDelim(c) || c is ':' or '@';
}
