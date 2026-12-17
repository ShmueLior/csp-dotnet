using System.Globalization;
using System.Net;
using CraftSharingProtocol.FileStore;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.State;

namespace CraftSharingProtocol.Backends;

/// <summary>
/// Trusted local configuration that names the backend for StoreUris under its <see cref="UriPrefixes"/>
/// (protocol 2.1.1). Prefixes are literal, case-sensitive and end in <c>/</c>; each accepts its location and
/// descendants at path boundaries, and a scheme-wide prefix such as <c>csp+https://</c> accepts its scheme.
/// </summary>
public abstract class BackendRegistration
{
    /// <summary>Validates and stores the prefixes.</summary>
    /// <param name="uriPrefixes">The prefixes.</param>
    /// <exception cref="ArgumentException">A prefix is empty, not normalized or does not end in <c>/</c>.</exception>
    private protected BackendRegistration(IEnumerable<string> uriPrefixes)
    {
        ArgumentNullException.ThrowIfNull(uriPrefixes);
        var prefixes = uriPrefixes.ToArray();
        if (prefixes.Length == 0)
        {
            throw new ArgumentException("A registration needs at least one URI prefix.", nameof(uriPrefixes));
        }

        foreach (var prefix in prefixes)
        {
            ValidatePrefix(prefix);
        }

        UriPrefixes = prefixes;
    }

    /// <summary>The trusted URI prefixes.</summary>
    public IReadOnlyList<string> UriPrefixes { get; }

    /// <summary>
    /// Returns whether a prefix of this registration covers <paramref name="store"/>: a literal match at a path
    /// boundary, or a scheme-wide prefix subject to the store location rules. A scheme-wide <c>csp+file://</c>
    /// prefix covers only local paths, and a scheme-wide prefix never covers an IP literal or <c>localhost</c>.
    /// </summary>
    /// <param name="store">A normalized StoreUri.</param>
    /// <returns><see langword="true"/> when the store is in scope.</returns>
    public bool Covers(StoreUri store)
    {
        if (store.Value.Length == 0)
        {
            return false;
        }

        var location = store.Value.EndsWith('/') ? store.Value : store.Value + "/";
        foreach (var prefix in UriPrefixes)
        {
            if (IsSchemeWide(prefix))
            {
                if (string.Equals(prefix, store.Scheme + "://", StringComparison.Ordinal) && SchemeWideAllows(store))
                {
                    return true;
                }
            }
            else if (location.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether the scopes of two registrations overlap, including an exact store under another's prefix.</summary>
    /// <param name="other">The other registration.</param>
    /// <returns><see langword="true"/> when some StoreUri could match both.</returns>
    public bool Overlaps(BackendRegistration other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return UriPrefixes.Any(a => other.UriPrefixes.Any(b =>
            a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Creates the backend. Dispose the result when it implements <see cref="IAsyncDisposable"/>.
    /// </summary>
    /// <param name="consumerState">The consumer state used by fetch to reject rollback. Defaults to an in-memory store.</param>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>The backend.</returns>
    public abstract Task<ICraftStoreBackend> CreateBackendAsync(IConsumerStateStore? consumerState = null, CancellationToken cancellationToken = default);

    private static bool IsSchemeWide(string prefix) => prefix.EndsWith("://", StringComparison.Ordinal);

    private static bool SchemeWideAllows(StoreUri store)
    {
        var rest = store.Value[(store.Scheme.Length + 3)..];
        if (store.Scheme == "csp+file")
        {
            // A remote csp+file authority needs a registration that names the host.
            return rest.StartsWith('/');
        }

        var end = rest.IndexOf('/', StringComparison.Ordinal);
        var authority = end < 0 ? rest : rest[..end];
        var host = authority.StartsWith('[') ? authority : authority.Split(':')[0];
        return !host.StartsWith('[')
            && !IPAddress.TryParse(host, out _)
            && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidatePrefix(string prefix)
    {
        if (string.IsNullOrEmpty(prefix) || !prefix.EndsWith('/') || prefix.IndexOfAny(['?', '#', ' ', '\t', '\r', '\n', '\\']) >= 0)
        {
            throw new ArgumentException($"'{prefix}' is not a URI prefix ending in '/'.", nameof(prefix));
        }

        var colon = prefix.IndexOf("://", StringComparison.Ordinal);
        var scheme = colon < 0 ? string.Empty : prefix[..colon];
        if (!scheme.StartsWith("csp+", StringComparison.Ordinal) || scheme.Length < 5 || !char.IsAsciiLetterLower(scheme[4])
            || scheme.Any(c => !(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '+' or '.' or '-')))
        {
            throw new ArgumentException($"'{prefix}' must start with a lowercase csp+ scheme and '://'.", nameof(prefix));
        }

        if (IsSchemeWide(prefix))
        {
            return;
        }

        // The location must already be in normalized form: a StoreUri with or without the trailing slash.
        var trimmed = prefix[..^1];
        var normalized = (StoreUri.TryParse(trimmed, out var uri) && uri.Value == trimmed)
            || (StoreUri.TryParse(prefix, out uri) && uri.Value == prefix);
        if (!normalized)
        {
            throw new ArgumentException(string.Format(CultureInfo.InvariantCulture, "'{0}' is not a normalized StoreUri prefix.", prefix), nameof(prefix));
        }
    }
}
