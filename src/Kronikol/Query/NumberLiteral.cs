using System.Text.RegularExpressions;

namespace Kronikol.Query;

/// <summary>A number that the literal of a clause writes, or that its writer meant by it.</summary>
/// <param name="Number">The number.</param>
/// <param name="Double">The double nearest to it, or null where none is.</param>
/// <param name="IsDouble">Whether it is written as a double is, with a point or an exponent.</param>
internal readonly partial record struct NumberLiteral(ExactNumber Number, double? Double, bool IsDouble)
{
    /// <summary>The number the literal writes, or null when it writes none.</summary>
    public static NumberLiteral? Read(string literal) =>
        ExactNumber.TryParse(literal, out var number) ? new(number, ScalarValue.NearestDouble(literal), ScalarValue.WritesADouble(literal)) : null;

    /// <summary>
    /// How a value's number orders against this one: by their digits, unless one of them is written as a double and stands for the
    /// other. 19.989999999999998 is how some writers give the double of 19.99, and 1.2345678901234568E18 how some give a 19-digit id.
    /// </summary>
    public int Order(ScalarValue value, ExactNumber own)
    {
        var order = own.CompareTo(Number);
        return order != 0 && (value.Double ?? (IsDouble && own.IsWhole ? ScalarValue.NearestDouble(value.Text) : null)) is { } written && written == Double ? 0 : order;
    }

    /// <summary>
    /// The number meant by a literal that is none to a clause, for what a page, a spreadsheet or code writes around the digits:
    /// <c>1,000</c>, <c>-$1,234.50</c>, <c>4.173,00 €</c>, <c>1_000</c>. Two where only its writer knows, as <c>€1.000</c> is a thousand to
    /// one and 1 to another, and none for a plain number, a word or anything else.
    /// </summary>
    public static IReadOnlyList<NumberLiteral> Undressed(string literal)
    {
        if (Read(literal) is not null || Dressed().Match(literal) is not { Success: true } dressed)
            return [];
        var minus = dressed.Groups["minus"].Value;
        var digits = dressed.Groups["digits"].Value;
        var grouped = Grouped().Match(digits);
        var fraction = grouped.Groups["fraction"].Value;
        return new[]
            {
                grouped.Success ? Read(minus + string.Concat(grouped.Groups["whole"].Value.Where(char.IsAsciiDigit)) + (fraction.Length > 0 ? "." + fraction : "")) : null,
                // A comma before three digits is taken to group them, and a point there may be the decimal's.
                grouped.Success && grouped.Groups["by"].Value != "." ? null : Read(minus + digits.Replace(',', '.'))
            }
            .OfType<NumberLiteral>().ToList();
    }

    /// <summary>The numbers as a line names them, the likelier first.</summary>
    public static string Either(IEnumerable<NumberLiteral> meant) => string.Join(" or ", meant.Select(m => m.Number));

    /// <summary>A currency's sign, with a country's letters before it (<c>US$</c>), or the code of one that is traded much. Any other three letters are a word.</summary>
    private const string Currency = @"(?:[A-Z]{0,3}\p{Sc}|(?i:USD|EUR|GBP|JPY|CHF|CAD|AUD|NZD|CNY|INR|SEK|NOK|DKK|PLN|CZK|HUF|ZAR|BRL|MXN|SGD|HKD|KRW|ILS|AED))";

    /// <summary>A minus and a currency on either side of the digits.</summary>
    [GeneratedRegex("^(?<minus>-)?" + Currency + @"?\s*(?<minus>-)?(?<digits>[0-9.,](?:[0-9.,_'’\s]*[0-9])?)\s*" + Currency + "?$")]
    private static partial Regex Dressed();

    /// <summary>Groups of three digits, or of two before the last as India writes a lakh, one mark between them all, and another before a fraction.</summary>
    [GeneratedRegex(@"^(?<whole>[1-9][0-9]{0,2}(?<by>[.,_'’\s])(?:[0-9]{2,3}\k<by>)*[0-9]{3})(?:(?!\k<by>)[.,](?<fraction>[0-9]+))?$")]
    private static partial Regex Grouped();
}
