using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace CraftSharingProtocol.Identifiers;

/// <summary>
/// A CSP <c>datetime</c>: UTC with millisecond precision, for example <c>2026-09-21T13:07:00.000Z</c> (data-model 2.4).
/// </summary>
/// <remarks>
/// The text must match <c>^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:[0-5]\d\.\d{3}Z$</c> with ASCII digits and be a real
/// calendar date and time: hour 24, minute 60, February 30 and similar values are rejected.
/// </remarks>
public readonly record struct Timestamp
{
    private const int Length = 24; // yyyy-MM-ddTHH:mm:ss.fffZ

    private readonly string? _value;

    private Timestamp(string value, DateTimeOffset instant)
    {
        _value = value;
        Instant = instant;
    }

    /// <summary>The timestamp text. Empty for <see langword="default"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>The instant, with a zero offset.</summary>
    public DateTimeOffset Instant { get; }

    /// <summary>Parses a timestamp.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The timestamp.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not a valid CSP datetime.</exception>
    public static Timestamp Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var result)
            ? result
            : throw new FormatException("A datetime must look like 2026-09-21T13:07:00.000Z and be a valid date and time.");
    }

    /// <summary>Tries to parse a timestamp.</summary>
    /// <param name="value">The text.</param>
    /// <param name="result">The timestamp, or <see langword="default"/> on failure.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid CSP datetime.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out Timestamp result)
    {
        result = default;
        if (value is null || value.Length != Length
            || value[4] != '-' || value[7] != '-' || value[10] != 'T' || value[13] != ':' || value[16] != ':'
            || value[19] != '.' || value[23] != 'Z')
        {
            return false;
        }

        if (!TryDigits(value, 0, 4, out var year) || !TryDigits(value, 5, 2, out var month) || !TryDigits(value, 8, 2, out var day)
            || !TryDigits(value, 11, 2, out var hour) || !TryDigits(value, 14, 2, out var minute) || !TryDigits(value, 17, 2, out var second)
            || !TryDigits(value, 20, 3, out var millisecond))
        {
            return false;
        }

        // Year 0000 is valid RFC 3339 but outside DateTimeOffset; reject it rather than misread it.
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)
            || hour > 23 || minute > 59 || second > 59)
        {
            return false;
        }

        result = new Timestamp(value, new DateTimeOffset(year, month, day, hour, minute, second, millisecond, TimeSpan.Zero));
        return true;
    }

    /// <summary>Returns <see cref="Value"/>.</summary>
    /// <returns>The timestamp text.</returns>
    public override string ToString() => Value;

    private static bool TryDigits(string value, int start, int count, out int number)
    {
        var span = value.AsSpan(start, count);
        foreach (var c in span)
        {
            if (!char.IsAsciiDigit(c))
            {
                number = 0;
                return false;
            }
        }

        number = int.Parse(span, NumberStyles.None, CultureInfo.InvariantCulture);
        return true;
    }
}
