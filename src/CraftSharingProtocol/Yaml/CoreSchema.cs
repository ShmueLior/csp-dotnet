using System.Globalization;
using System.Text.Json.Nodes;

namespace CraftSharingProtocol.Yaml;

/// <summary>
/// Resolves plain YAML scalars with the YAML 1.2.2 Core schema (section 10.3.2) only.
/// </summary>
internal static class CoreSchema
{
    /// <summary>
    /// Resolves a plain scalar to a null, boolean, integer or float node. Returns false if it is a string.
    /// </summary>
    /// <exception cref="FormatException">The scalar is <c>.inf</c> or <c>.nan</c>, or an integer too large for binary64.</exception>
    public static bool TryResolveNonString(string plain, out JsonNode? node)
    {
        node = null;
        switch (plain)
        {
            case "" or "~" or "null" or "Null" or "NULL":
                return true;
            case "true" or "True" or "TRUE":
                node = JsonValue.Create(true);
                return true;
            case "false" or "False" or "FALSE":
                node = JsonValue.Create(false);
                return true;
        }

        if (IsDecimalInteger(plain))
        {
            node = long.TryParse(plain, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                ? JsonValue.Create(value)
                : Finite(double.Parse(plain, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
            return true;
        }

        if (plain.Length > 2 && plain[0] == '0' && (plain[1] == 'o' || plain[1] == 'x'))
        {
            var radix = plain[1] == 'o' ? 8 : 16;
            if (TryParseRadix(plain.AsSpan(2), radix, out node))
            {
                return true;
            }
        }

        if (IsFloat(plain))
        {
            node = Finite(double.Parse(
                plain,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture));
            return true;
        }

        var unsigned = plain.Length > 0 && (plain[0] == '-' || plain[0] == '+') ? plain[1..] : plain;
        if (unsigned is ".inf" or ".Inf" or ".INF" || plain is ".nan" or ".NaN" or ".NAN")
        {
            throw new FormatException($"The YAML float '{plain}' is not a JSON number.");
        }

        return false;
    }

    private static JsonValue Finite(double value) =>
        double.IsFinite(value) ? JsonValue.Create(value) : throw new FormatException("A YAML number is too large for binary64.");

    private static bool IsDecimalInteger(string s)
    {
        var i = s.Length > 0 && (s[0] == '-' || s[0] == '+') ? 1 : 0;
        return i < s.Length && AllDigits(s.AsSpan(i));
    }

    private static bool IsFloat(string s)
    {
        // [-+]? ( \. [0-9]+ | [0-9]+ ( \. [0-9]* )? ) ( [eE] [-+]? [0-9]+ )?
        var i = s.Length > 0 && (s[0] == '-' || s[0] == '+') ? 1 : 0;
        var integerDigits = CountDigits(s, i);
        i += integerDigits;
        var fractionDigits = 0;
        if (i < s.Length && s[i] == '.')
        {
            i++;
            fractionDigits = CountDigits(s, i);
            i += fractionDigits;
        }

        if (integerDigits == 0 && fractionDigits == 0)
        {
            return false;
        }

        if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
        {
            i++;
            if (i < s.Length && (s[i] == '-' || s[i] == '+'))
            {
                i++;
            }

            var exponentDigits = CountDigits(s, i);
            if (exponentDigits == 0)
            {
                return false;
            }

            i += exponentDigits;
        }

        return i == s.Length;
    }

    private static bool TryParseRadix(ReadOnlySpan<char> digits, int radix, out JsonNode? node)
    {
        node = null;
        ulong exact = 0;
        var overflow = false;
        double approximate = 0;
        foreach (var c in digits)
        {
            var d = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => radix,
            };
            if (d >= radix)
            {
                return false;
            }

            approximate = (approximate * radix) + d;
            if (!overflow && exact > (ulong.MaxValue - (ulong)d) / (ulong)radix)
            {
                overflow = true;
            }

            exact = (exact * (ulong)radix) + (ulong)d;
        }

        node = !overflow && exact <= long.MaxValue ? JsonValue.Create((long)exact) : Finite(approximate);
        return true;
    }

    private static bool AllDigits(ReadOnlySpan<char> s)
    {
        foreach (var c in s)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static int CountDigits(string s, int start)
    {
        var i = start;
        while (i < s.Length && s[i] is >= '0' and <= '9')
        {
            i++;
        }

        return i - start;
    }
}
