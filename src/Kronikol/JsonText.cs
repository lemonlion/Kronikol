using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kronikol;

/// <summary>
/// Reads the JSON strings .NET refuses. A string may hold half of a character that takes two UTF-16 units: JavaScript's
/// <c>slice</c> and <c>substring</c> leave one where they cut an emoji, and <c>JSON.stringify</c> writes it as the escape
/// <c>"abc\ud83d"</c>. The grammar allows it (RFC 8259, section 8.2) and <see cref="JsonDocument"/> parses it; then every
/// reader of the string throws <see cref="InvalidOperationException"/>: <see cref="JsonElement.GetString"/>,
/// <see cref="JsonProperty.Name"/>, a lookup by name, a comparison, a serializer.
///
/// <para><see cref="Readable"/> is for text on its way into a report, which .NET writes and which cannot hold the half. The
/// rest read a value of a parsed body as it stands, and keep the half as its escape: that says the text was cut, and which
/// character was, where U+FFFD would say that it could not be decoded.</para>
/// </summary>
internal static partial class JsonText
{
    /// <summary>
    /// The JSON with each half of a character as U+FFFD, which is what an encoder writes for one, whether the half is an
    /// escape or, where the text was cut in this process, stands in it; any other JSON as it is.
    /// </summary>
    public static string Readable(string json) => WithHalvesAs(
        json.AsSpan().ContainsAnyInRange('\ud800', '\udfff') ? Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(json)) : json, _ => @"\ufffd");

    /// <summary>What <see cref="JsonElement.ToString"/> says of a value, for any value.</summary>
    public static string Of(JsonElement value)
    {
        try
        {
            return value.ToString();
        }
        catch (InvalidOperationException)
        {
            using var spelled = Spelled(value.GetRawText());
            return spelled.RootElement.GetString()!;
        }
    }

    /// <summary>The length of a string in UTF-16 units, as JavaScript and .NET count it.</summary>
    public static int Length(JsonElement text)
    {
        try
        {
            return text.GetString()!.Length;
        }
        catch (InvalidOperationException)
        {
            using var readable = JsonDocument.Parse(Readable(text.GetRawText()));
            return readable.RootElement.GetString()!.Length;
        }
    }

    /// <summary>The name of a member.</summary>
    public static string NameOf(JsonProperty member)
    {
        try
        {
            return member.Name;
        }
        catch (InvalidOperationException)
        {
            using var spelled = Spelled($"\"{Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8PropertyName(member))}\"");
            return spelled.RootElement.GetString()!;
        }
    }

    /// <summary>The value an object holds under a name: the last of them, as <see cref="JsonElement.TryGetProperty(string, out JsonElement)"/> finds it.</summary>
    public static bool TryGetMember(JsonElement container, string name, out JsonElement value)
    {
        // A name with an escape in it is one this class spelled, which that lookup never finds.
        if (!name.Contains(HalfEscape, StringComparison.OrdinalIgnoreCase))
            try
            {
                return container.TryGetProperty(name, out value);
            }
            catch (InvalidOperationException)
            {
            }

        value = default;
        var found = false;
        foreach (var member in container.EnumerateObject())
            if (NameOf(member) == name)
            {
                value = member.Value;
                found = true;
            }
        return found;
    }

    /// <summary>
    /// Whether two values are equal as JSON: <see cref="JsonElement.DeepEquals"/>, for any two. That throws at half a
    /// character, and at a number whose exponent an <see cref="int"/> does not hold, which is equal here to itself alone.
    /// </summary>
    public static bool Same(JsonElement a, JsonElement b)
    {
        try
        {
            return JsonElement.DeepEquals(a, b);
        }
        catch (InvalidOperationException)
        {
            using JsonDocument one = Spelled(a.GetRawText()), other = Spelled(b.GetRawText());
            return Same(one.RootElement, other.RootElement);
        }
        catch (ArgumentOutOfRangeException)
        {
            return a.GetRawText() == b.GetRawText();
        }
    }

    /// <summary>The value written with these options, or as it was captured where it holds half a character, which no writer writes.</summary>
    public static string Write(JsonElement value, JsonSerializerOptions options)
    {
        try
        {
            return JsonSerializer.Serialize(value, options);
        }
        catch (Exception refused) when (refused is InvalidOperationException or JsonException)
        {
            return value.GetRawText();
        }
    }

    /// <summary>The JSON with each half of a character as the text of its escape, in lower case, so that one half is one text however it was written.</summary>
    private static JsonDocument Spelled(string json) => JsonDocument.Parse(WithHalvesAs(json, half => @"\" + half.ToLowerInvariant()));

    /// <summary>How the escape of every half begins, in either case.</summary>
    private const string HalfEscape = @"\ud";

    private static string WithHalvesAs(string json, Func<string, string> written) =>
        json.Contains(HalfEscape, StringComparison.OrdinalIgnoreCase)
            ? Escape().Replace(json, escape => escape.Groups["half"].Success ? written(escape.Value) : escape.Value)
            : json;

    /// <summary>One escape of a JSON string, taken whole and from the left, so an escaped backslash begins none: two halves that are a character, or a half alone, or any other.</summary>
    [GeneratedRegex(@"\\(?:u[dD][89abAB][0-9a-fA-F]{2}\\u[dD][c-fC-F][0-9a-fA-F]{2}|(?<half>u[dD][89a-fA-F][0-9a-fA-F]{2})|.)", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();
}
