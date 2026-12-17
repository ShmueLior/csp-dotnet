using System.Text.RegularExpressions;

namespace CraftSharingProtocol.Model;

// URL checks copied from the schema patterns. They only use constructs that mean the same in ECMAScript and .NET.
internal static partial class Lexical
{
    /// <summary><c>evidence.schema.json#/$defs/AbsoluteUrl</c>, also the SessionReference.</summary>
    public static bool IsAbsoluteUrl(string value) =>
        AbsoluteUrlRegex().IsMatch(value)
        && AbsoluteUrlSchemeRegex().IsMatch(value)
        && (!HttpSchemeRegex().IsMatch(value) || HttpAuthorityRegex().IsMatch(value))
        && !EmptyAuthorityRegex().IsMatch(value)
        && (!FileSchemeRegex().IsMatch(value) || FilePathAfterSchemeRegex().IsMatch(value));

    /// <summary>A <c>file:</c> or <c>csp+file:</c> URL, in any letter case.</summary>
    public static bool IsFileUrl(string value) => FileSchemeRegex().IsMatch(value);

    /// <summary><c>craft_metadata.schema.json#/$defs/FundingLink/properties/url</c>: HTTPS, no credentials, at most 2048 characters.</summary>
    public static bool IsFundingUrl(string value) => HasLength(value, 1, 2048) && FundingUrlRegex().IsMatch(value);

    /// <summary><c>craft_metadata.schema.json#/$defs/Preference/properties/key</c> (<c>preference-key</c>).</summary>
    public static bool IsPreferenceKey(string value) => PreferenceKeyRegex().IsMatch(value);

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]*:(?!//(?:[?#]|$))(?=[^?#])(?://(?:(?:[A-Za-z0-9._~!$&'()*+,;=:-]|%[0-9A-Fa-f]{2})*@)?(?:(?:[A-Za-z0-9._~!$&'()*+,;=-]|%[0-9A-Fa-f]{2})*|\[(?:(?:(?:[0-9A-Fa-f]{1,4}:){6}(?:[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{1,4}|(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9]))|::(?:[0-9A-Fa-f]{1,4}:){5}(?:[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{1,4}|(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9]))|(?:(?:[0-9A-Fa-f]{1,4}:){0,0}[0-9A-Fa-f]{1,4})?::(?:[0-9A-Fa-f]{1,4}:){4}(?:[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{1,4}|(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9]))|(?:(?:[0-9A-Fa-f]{1,4}:){0,1}[0-9A-Fa-f]{1,4})?::(?:[0-9A-Fa-f]{1,4}:){3}(?:[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{1,4}|(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9]))|(?:(?:[0-9A-Fa-f]{1,4}:){0,2}[0-9A-Fa-f]{1,4})?::(?:[0-9A-Fa-f]{1,4}:){2}(?:[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{1,4}|(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9]))|(?:(?:[0-9A-Fa-f]{1,4}:){0,3}[0-9A-Fa-f]{1,4})?::[0-9A-Fa-f]{1,4}:(?:[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{1,4}|(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9]))|(?:(?:[0-9A-Fa-f]{1,4}:){0,4}[0-9A-Fa-f]{1,4})?::(?:[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{1,4}|(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9]))|(?:(?:[0-9A-Fa-f]{1,4}:){0,5}[0-9A-Fa-f]{1,4})?::[0-9A-Fa-f]{1,4}|(?:(?:[0-9A-Fa-f]{1,4}:){0,6}[0-9A-Fa-f]{1,4})?::)|[vV][0-9A-Fa-f]+\.[A-Za-z0-9._~!$&'()*+,;=:-]+)\])(?::[0-9]*)?(?:/(?:(?:[A-Za-z0-9._~!$&'()*+,;=:@-]|%[0-9A-Fa-f]{2})|/)*)?|(?!//)(?:(?:[A-Za-z0-9._~!$&'()*+,;=:@-]|%[0-9A-Fa-f]{2})|/)*)(?:\?(?:(?:[A-Za-z0-9._~!$&'()*+,;=:@-]|%[0-9A-Fa-f]{2})|[/?])*)?(?:#(?:(?:[A-Za-z0-9._~!$&'()*+,;=:@-]|%[0-9A-Fa-f]{2})|[/?])*)?(?![\s\S])", RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteUrlRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]*:[^?#]+", RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteUrlSchemeRegex();

    [GeneratedRegex(@"^[hH][tT][tT][pP][sS]?:", RegexOptions.CultureInvariant)]
    private static partial Regex HttpSchemeRegex();

    [GeneratedRegex(@"^[hH][tT][tT][pP][sS]?://[^/?#]+", RegexOptions.CultureInvariant)]
    private static partial Regex HttpAuthorityRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]*://(?:[?#]|(?![\s\S]))", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyAuthorityRegex();

    [GeneratedRegex(@"^(?:[cC][sS][pP]\+)?[fF][iI][lL][eE]:", RegexOptions.CultureInvariant)]
    private static partial Regex FileSchemeRegex();

    [GeneratedRegex(@"^(?:[cC][sS][pP]\+)?[fF][iI][lL][eE]:(?://[^/?#]*/|/(?!/))", RegexOptions.CultureInvariant)]
    private static partial Regex FilePathAfterSchemeRegex();

    [GeneratedRegex(@"^https://(?:[A-Za-z0-9._~!$&'()*+,;=:\[\]-]|%[0-9A-Fa-f]{2})+(?:/(?:[A-Za-z0-9._~!$&'()*+,;=:@/-]|%[0-9A-Fa-f]{2})*)?(?:\?(?:[A-Za-z0-9._~!$&'()*+,;=:@/?-]|%[0-9A-Fa-f]{2})*)?(?:#(?:[A-Za-z0-9._~!$&'()*+,;=:@/?-]|%[0-9A-Fa-f]{2})*)?(?![\s\S])", RegexOptions.CultureInvariant)]
    private static partial Regex FundingUrlRegex();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(?![\s\S])", RegexOptions.CultureInvariant)]
    private static partial Regex PreferenceKeyRegex();
}
