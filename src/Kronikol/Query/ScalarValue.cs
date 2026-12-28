using System.Globalization;
using System.Text.Json;
using Kronikol.Constants;

namespace Kronikol.Query;

/// <summary>
/// What one JSON value says, whatever it is written in. A report holds the bodies of the systems it watched, in their
/// types: MongoDB writes a decimal as <c>{ "$numberDecimal" : "1000.50" }</c>, DynamoDB as <c>{"N":"1000.50"}</c>, and
/// Protocol Buffers, Spanner and Firestore write a 64-bit integer as a string. JSON has none of those types, so reading
/// only JSON's own numbers answered every question about an amount with "not a number", or with nothing said (#168).
///
/// <para>A wrapper is read only where it cannot be anything else: an object with exactly the wrapper's one key, and under
/// it a value of the wrapper's own kind, which is the rule MongoDB's Extended JSON specification gives a parser.
/// DynamoDB's keys are ordinary names, so they are read only in a call recorded as DynamoDB's.</para>
/// </summary>
internal readonly struct ScalarValue
{
    private readonly Instant? _moment; // of a date written in milliseconds, which may be in a year its text cannot write

    private ScalarValue(JsonValueKind kind, string text, string? type = null, Instant? moment = null)
    {
        Kind = kind;
        Text = text;
        Type = type;
        _moment = moment;
    }

    /// <summary>The kind of the scalar itself: String, Number, True, False or Null.</summary>
    public JsonValueKind Kind { get; }

    /// <summary>The scalar's own text: a string unescaped and without quotes, anything else as JSON writes it.</summary>
    public string Text { get; }

    /// <summary>The type a wrapper named (<c>decimal</c>, <c>date</c>, <c>objectId</c>); null for a plain JSON scalar.</summary>
    public string? Type { get; }

    /// <summary>
    /// Whether this is text with no type of its own, so that what it writes is the reader's to say: a JSON string, or
    /// DynamoDB's <c>S</c>, which is all a DynamoDB item has for a date.
    /// </summary>
    public bool IsText => Kind == JsonValueKind.String && Type is null or "string";

    /// <summary>Whether text is what it holds, a string's or an id's, and not a number, a date, a flag or null.</summary>
    public bool HoldsText => Kind == JsonValueKind.String && Type != "date";

    /// <summary>
    /// The double the number was written from: a <c>$numberDouble</c>, or a JSON number with a point or an exponent, which is
    /// one to nearly every writer and reader of JSON. Some write all 17 digits of it, and 19.989999999999998 is 19.99. Null
    /// for a whole number and a decimal, which are their digits, and for a number no double comes near.
    /// </summary>
    public double? Double => Kind == JsonValueKind.Number && (Type == "double" || (Type is null && WritesADouble(Text))) ? NearestDouble(Text) : null;

    /// <summary>The double nearest to a number, or null for one that no double comes near: past the largest of them, or nearer to zero than the smallest.</summary>
    public static double? NearestDouble(string number) =>
        double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value != 0 ? value : null;

    /// <summary>Whether a number is written as a double is, with a point or an exponent, and not as a whole number or an id.</summary>
    public static bool WritesADouble(string number) => number.AsSpan().ContainsAny('.', 'e', 'E');

    /// <summary>The count <c>.length()</c> makes, which no element of the body holds.</summary>
    public static ScalarValue OfCount(int count) => new(JsonValueKind.Number, count.ToString(CultureInfo.InvariantCulture));

    /// <summary>Reads the scalar a value is or wraps. False for an object or an array that wraps none.</summary>
    /// <param name="element">The value.</param>
    /// <param name="category">The dependency category of the call it was captured in, which decides whether DynamoDB's wrappers are read.</param>
    /// <param name="scalar">The scalar.</param>
    public static bool TryRead(JsonElement element, string? category, out ScalarValue scalar)
    {
        var read = element.ValueKind switch
        {
            JsonValueKind.String => new ScalarValue(JsonValueKind.String, JsonText.Of(element)),
            JsonValueKind.Object => Unwrap(element, string.Equals(category, DependencyCategories.DynamoDB, StringComparison.OrdinalIgnoreCase)),
            JsonValueKind.Array => null,
            var kind => new ScalarValue(kind, element.GetRawText())
        };
        scalar = read.GetValueOrDefault();
        return read is not null;
    }

    private static ScalarValue? Unwrap(JsonElement element, bool dynamoDb)
    {
        if (element.GetPropertyCount() != 1)
            return null;
        var member = element.EnumerateObject().First();
        var value = member.Value;
        var text = value.ValueKind == JsonValueKind.String ? JsonText.Of(value) : null;
        return JsonText.NameOf(member) switch
        {
            "$date" => Date(value, text),
            "BOOL" when dynamoDb && value.ValueKind is JsonValueKind.True or JsonValueKind.False => new(value.ValueKind, value.GetRawText(), "boolean"),
            "NULL" when dynamoDb && value.ValueKind == JsonValueKind.True => new(JsonValueKind.Null, "null", "null"),
            _ when text is null => null,
            "$numberDecimal" => new(JsonValueKind.Number, text, "decimal"),
            "$numberDouble" => new(JsonValueKind.Number, text, "double"),
            "$numberLong" => new(JsonValueKind.Number, text, "long"),
            "$numberInt" => new(JsonValueKind.Number, text, "int"),
            "$oid" => new(JsonValueKind.String, text, "objectId"),
            "$uuid" => new(JsonValueKind.String, text, "uuid"),
            "$symbol" => new(JsonValueKind.String, text, "symbol"),
            "N" when dynamoDb => new(JsonValueKind.Number, text, "number"),
            "S" when dynamoDb => new(JsonValueKind.String, text, "string"),
            "B" when dynamoDb => new(JsonValueKind.String, text, "binary"),
            _ => null
        };
    }

    /// <summary>MongoDB's date: an ISO 8601 string, the canonical form's milliseconds in a <c>$numberLong</c>, or the older one's as they are.</summary>
    private static ScalarValue? Date(JsonElement value, string? text)
    {
        if (text is not null)
            return new(JsonValueKind.String, text, "date");
        var written = value.ValueKind == JsonValueKind.Number ? value.GetRawText()
            : TryRead(value, category: null, out var wrapped) && wrapped.Type == "long" ? wrapped.Text
            : null;
        if (!long.TryParse(written, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var milliseconds))
            return null;
        var moment = Instant.OfMilliseconds(milliseconds);
        return new(JsonValueKind.String, moment.ToString(), "date", moment);
    }

    /// <summary>The number the value is, or with <paramref name="readText"/> the one its text writes.</summary>
    public bool TryNumber(bool readText, out ExactNumber number)
    {
        number = default;
        return (Kind == JsonValueKind.Number || (readText && IsText && ExactNumber.IsPlainAmount(Text)))
               && ExactNumber.TryParse(Text, out number);
    }

    /// <summary>The moment the value is, or with <paramref name="readText"/> the one its text writes.</summary>
    public bool TryInstant(bool readText, out Instant instant)
    {
        instant = _moment.GetValueOrDefault();
        return _moment is not null || ((Type == "date" || (readText && IsText)) && Instant.TryParse(Text, out instant));
    }
}
