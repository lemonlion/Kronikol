using System.Globalization;

namespace Kronikol.Query;

/// <summary>
/// A decimal number of any size, compared by its digits. As doubles, two 19-digit ids that differ in their last digits
/// are one number, so <c>--where '$.id = …'</c> matched a call that carried another id (#168).
/// </summary>
internal readonly struct ExactNumber : IComparable<ExactNumber>, IEquatable<ExactNumber>
{
    private const int MostPlainDigits = 40;

    private readonly int _sign;
    private readonly string? _digits; // no zero at either end; the value is 0.digits × 10^_point
    private readonly long _point;

    private ExactNumber(int sign, string digits, long point)
    {
        _sign = sign;
        _digits = digits;
        _point = point;
    }

    private string Digits => _digits ?? "";

    /// <summary>Whether the number has no fraction, however it was written: <c>4173.00</c> has none.</summary>
    public bool IsWhole => Digits.Length <= _point || _sign == 0;

    /// <summary>
    /// Whether text writes a number the way an amount is written: digits with no leading zero, an optional minus and an
    /// optional fraction. A phone number (<c>07700900000</c>), a hash that happens to hold one letter (<c>1234e567</c>) and
    /// <c>1,000</c> do not.
    /// </summary>
    public static bool IsPlainAmount(string text)
    {
        var i = text.StartsWith('-') ? 1 : 0;
        var whole = Run(text, i);
        if (whole == 0 || (whole > 1 && text[i] == '0'))
            return false;
        i += whole;
        if (i == text.Length)
            return true;
        var fraction = text[i] == '.' ? Run(text, i + 1) : 0;
        return fraction > 0 && i + 1 + fraction == text.Length;
    }

    /// <summary>Reads a sign, digits with an optional point, and an optional exponent. Not NaN and not an infinity.</summary>
    public static bool TryParse(string text, out ExactNumber number)
    {
        number = default;
        var i = 0;
        var sign = 1;
        if (i < text.Length && text[i] is '+' or '-')
            sign = text[i++] == '-' ? -1 : 1;

        var whole = text.AsSpan(i, Run(text, i));
        i += whole.Length;
        ReadOnlySpan<char> fraction = default;
        if (i < text.Length && text[i] == '.')
        {
            fraction = text.AsSpan(i + 1, Run(text, i + 1));
            i += 1 + fraction.Length;
        }
        if (whole.Length + fraction.Length == 0)
            return false;

        long exponent = 0;
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            i++;
            var down = i < text.Length && text[i] == '-';
            if (i < text.Length && text[i] is '+' or '-')
                i++;
            var digits = Run(text, i);
            if (digits == 0)
                return false;
            foreach (var digit in text.AsSpan(i, digits))
                exponent = Math.Min(exponent * 10 + (digit - '0'), long.MaxValue / 100); // far past any that differ
            i += digits;
            if (down)
                exponent = -exponent;
        }
        if (i != text.Length)
            return false;

        whole = whole.TrimStart('0');
        fraction = fraction.TrimEnd('0');
        long point = whole.Length;
        if (whole.IsEmpty)
        {
            var significant = fraction.TrimStart('0');
            point = significant.Length - fraction.Length;
            fraction = significant;
        }
        else if (fraction.IsEmpty)
        {
            whole = whole.TrimEnd('0');
        }
        if (whole.Length + fraction.Length > 0) // else it is zero, which is the default
            number = new ExactNumber(sign, string.Concat(whole, fraction), point + exponent);
        return true;
    }

    /// <summary>How many ASCII digits stand in a row from <paramref name="at"/>.</summary>
    private static int Run(string text, int at)
    {
        var end = at;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
            end++;
        return end - at;
    }

    public int CompareTo(ExactNumber other)
    {
        if (_sign != other._sign)
            return _sign.CompareTo(other._sign);
        // No zero at either end, so the point ranks two numbers of one sign first, and then their digits as text do.
        return _sign * (_point != other._point ? _point.CompareTo(other._point) : Math.Sign(string.CompareOrdinal(Digits, other.Digits)));
    }

    public bool Equals(ExactNumber other) => CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is ExactNumber other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_sign, Digits, _point);

    /// <summary>The value as a <see cref="decimal"/>, when a decimal holds every digit of it.</summary>
    public bool TryDecimal(out decimal value)
    {
        value = 0;
        return Digits.Length <= 28 && _point <= 28 && Digits.Length - _point <= 28
               && decimal.TryParse(ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    public double ToDouble() => double.Parse(ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>Every digit, in plain notation while that is at most forty of them, else with an exponent.</summary>
    public override string ToString()
    {
        if (_sign == 0)
            return "0";
        var minus = _sign < 0 ? "-" : "";
        if (_point > 0 && Math.Max(_point, Digits.Length) <= MostPlainDigits)
            return minus + (IsWhole ? Digits.PadRight((int)_point, '0') : Digits[..(int)_point] + "." + Digits[(int)_point..]);
        if (_point <= 0 && Digits.Length - _point <= MostPlainDigits)
            return minus + "0." + new string('0', (int)-_point) + Digits;
        var exponent = _point - 1;
        return minus + Digits[0] + (Digits.Length > 1 ? "." + Digits[1..] : "")
               + (exponent < 0 ? "E" : "E+") + exponent.ToString(CultureInfo.InvariantCulture);
    }
}
