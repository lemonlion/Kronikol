using System.Globalization;

namespace Kronikol.Query;

/// <summary>
/// A moment, compared as one. As text, <c>09:41:43.138Z</c> comes before <c>09:41:43Z</c>, and one moment written with
/// <c>Z</c>, with an offset or with no zone is three values; a real report writes 13% of its moments in more than one of
/// those ways (#168). A time with no zone is read as UTC, and a day as the midnight it begins with there;
/// <see cref="ZoneCouldDecide"/> says when that may matter.
/// </summary>
internal readonly struct Instant : IComparable<Instant>
{
    private const int SecondsOfADay = 24 * 3600;
    private static readonly long Epoch = DateTime.UnixEpoch.Ticks / TimeSpan.TicksPerSecond;

    private readonly long _seconds; // since 0001-01-01T00:00:00Z
    private readonly string? _fraction; // the digits of a second's fraction, with no zero at the end
    private readonly bool? _zoned; // whether the time was written with a zone; null for a day, which has no time
    private readonly int _offset; // the seconds that zone is ahead of UTC

    private Instant(long seconds, string fraction, bool? zoned, int offset = 0)
    {
        _seconds = seconds;
        _fraction = fraction;
        _zoned = zoned;
        _offset = offset;
    }

    /// <summary>The moment so many milliseconds after 1970 began, or before it.</summary>
    public static Instant OfMilliseconds(long milliseconds)
    {
        var (seconds, rest) = Math.DivRem(milliseconds, 1000);
        if (rest < 0)
            (seconds, rest) = (seconds - 1, rest + 1000);
        return new Instant(seconds + Epoch, rest.ToString("000", CultureInfo.InvariantCulture).TrimEnd('0'), zoned: true);
    }

    /// <summary>
    /// Reads <c>2026-12-27</c>, or that with <c>T</c> or a space and <c>09:41</c>, <c>09:41:43</c> or
    /// <c>09:41:43.138</c>, and then <c>Z</c>, <c>UTC</c>, <c>GMT</c>, an offset or nothing. Any number of fraction digits is
    /// kept. What some writers put around those is read past: a comma for the point, a space before the zone, and after it
    /// the zone's name, as Go (<c>+0200 SAST</c>) and Java (<c>+02:00[Europe/Paris]</c>) print one.
    /// </summary>
    public static bool TryParse(string text, out Instant instant)
    {
        instant = default;
        var at = 0;
        if (!Number(4, out var year) || !Next('-') || !Number(2, out var month) || !Next('-') || !Number(2, out var day)
            || year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
            return false;
        var seconds = new DateTime(year, month, day).Ticks / TimeSpan.TicksPerSecond;
        if (at == text.Length)
        {
            instant = new Instant(seconds, "", zoned: null);
            return true;
        }

        var second = 0;
        var fraction = "";
        if (!(Next('T') || Next('t') || Next(' ')) || !Number(2, out var hour) || !Next(':') || !Number(2, out var minute)
            || (Next(':') && !(Number(2, out second) && (!(Next('.') || Next(',')) || Fraction(out fraction))))
            || hour > 23 || minute > 59 || second > 59)
            return false;
        seconds += (hour * 60 + minute) * 60 + second;
        if (at == text.Length)
        {
            instant = new Instant(seconds, fraction, zoned: false);
            return true;
        }

        int hours = 0, minutes = 0;
        Next(' ');
        var west = Next('-');
        if (west || Next('+'))
        {
            if (!Number(2, out hours) || ((Next(':') || (at < text.Length && char.IsAsciiDigit(text[at]))) && !Number(2, out minutes)) || hours > 23 || minutes > 59)
                return false;
        }
        else if (!(Next('Z') || Next('z') || Word("UTC") || Word("GMT")))
        {
            return false;
        }
        if (at != text.Length && !IsZoneName(text.AsSpan(at)))
            return false;

        var offset = (hours * 60 + minutes) * (west ? -60 : 60);
        instant = new Instant(seconds - offset, fraction, zoned: true, offset);
        return true;

        bool Next(char wanted)
        {
            if (at == text.Length || text[at] != wanted)
                return false;
            at++;
            return true;
        }

        bool Word(string wanted)
        {
            if (!text.AsSpan(at).StartsWith(wanted))
                return false;
            at += wanted.Length;
            return true;
        }

        bool Number(int digits, out int value)
        {
            value = 0;
            for (var end = at + digits; at < end; at++)
            {
                if (at >= text.Length || !char.IsAsciiDigit(text[at]))
                    return false;
                value = value * 10 + (text[at] - '0');
            }
            return true;
        }

        bool Fraction(out string digits)
        {
            var from = at;
            while (at < text.Length && char.IsAsciiDigit(text[at]))
                at++;
            digits = text[from..at].TrimEnd('0');
            return at > from;
        }

        static bool IsZoneName(ReadOnlySpan<char> rest) =>
            rest is ['[', .., ']'] || (rest is [' ', _, ..] && !rest[1..].ContainsAnyExceptInRange('A', 'Z'));
    }

    public int CompareTo(Instant other) =>
        _seconds != other._seconds ? _seconds.CompareTo(other._seconds) : Math.Sign(string.CompareOrdinal(_fraction ?? "", other._fraction ?? ""));

    /// <summary>Whether it was written with no zone, and so read as UTC.</summary>
    public bool LacksZone => _zoned != true;

    /// <summary>Whether it was written as a day, and so read as the midnight that day begins with.</summary>
    public bool IsDay => _zoned is null;

    /// <summary>Whether its writer's clock showed that day, which is the date a reader of the text sees.</summary>
    public bool FallsOn(Instant day) => day.IsDay && _seconds + _offset - day._seconds is >= 0 and < SecondsOfADay;

    /// <summary>
    /// Whether two moments could compare otherwise if the one written with no zone was not in UTC. A time could be in any
    /// zone, so up to fourteen hours from where it was read. A day is asked of the other's own calendar: 01:00 at +02:00 on
    /// the 27th is still the 26th in UTC.
    /// </summary>
    public bool ZoneCouldDecide(Instant other) =>
        _zoned is { } one && other._zoned is { } two
            ? one != two && Math.Abs(_seconds - other._seconds) <= 14 * 3600
            : CompareTo(other) != OnItsClock().CompareTo(other.OnItsClock());

    /// <summary>The time its writer's clock showed.</summary>
    private Instant OnItsClock() => new(_seconds + _offset, _fraction ?? "", _zoned);

    /// <summary>ISO 8601 in UTC; outside the years a <see cref="DateTime"/> holds, the seconds since 1970.</summary>
    public override string ToString()
    {
        var fraction = string.IsNullOrEmpty(_fraction) ? "" : "." + _fraction.PadRight(3, '0');
        return _seconds < 0 || _seconds > DateTime.MaxValue.Ticks / TimeSpan.TicksPerSecond
            ? (_seconds - Epoch).ToString(CultureInfo.InvariantCulture) + fraction + " s since 1970"
            : new DateTime(_seconds * TimeSpan.TicksPerSecond).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + fraction + "Z";
    }
}
