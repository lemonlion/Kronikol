using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kronikol.Query;

/// <summary>
/// One <c>--where</c> predicate: <c>[req:]PATH OP LITERAL</c>. Repeated clauses compose as AND — OR is
/// deliberately absent (run the command twice). Wildcard paths use any-semantics: the agent asking
/// "which calls returned a negative price" wants <em>any</em> element to satisfy; all-semantics has no
/// natural question behind it here.
///
/// <para>A value with a type of its own keeps it: a JSON number, and a number or a date in a wrapper
/// (<see cref="ScalarValue"/>). A string has none, so the literal decides: a bare number or date reads the string as the
/// one it writes, and any other literal, a quoted one included, compares text. A comparison that could not be made is
/// never silent (#168): it is counted, and <see cref="Notes"/> says so with the answer.</para>
/// </summary>
internal sealed partial class WhereClause
{
    public const string Grammar =
        "--where \"[req:]PATH OP LITERAL\" — ops: = != < > <= >= ~ !~ exists !exists (exists takes no literal); " +
        "literals: null, true, false, numbers, dates (2026-12-27, 2026-12-27T09:41:43Z), quoted or bare strings";

    private static readonly string[] Operators = [">=", "<=", "!=", "!~", "=", "~", ">", "<"];

    public required string Raw { get; init; }

    /// <summary>The <c>req:</c> prefix — this clause reads the request body whatever the command's default is.</summary>
    public bool TargetsRequest { get; init; }

    /// <summary>The path as it was typed, for a note that names it.</summary>
    public required string Path { get; init; }

    public required IReadOnlyList<PathEngine.Segment> Segments { get; init; }
    public required string Operator { get; init; }
    public string? Literal { get; init; }

    /// <summary>Whether the literal was quoted, which makes it a string even when it reads as a number.</summary>
    public bool LiteralQuoted { get; init; }

    // What the literal writes, beside its own text. Read from a quoted one too, which a typed value is still compared with.
    private NumberLiteral? _number;
    private IReadOnlyList<NumberLiteral> _dressed = []; // what is meant by a literal that is no number here, as 1,000 and $500 are not
    private Instant? _instant;
    private JsonElement? _json;

    // What the clause met: values it could not compare, with the way into the first that was an object or an array, and
    // whether one was a string; values that are no text, where the literal is; numbers met by a literal that writes one with
    // separators; strings read as the numbers they write; times read as UTC for want of a zone; and times on the clause's
    // day, of which it takes the midnight.
    private int _notCompared, _notText, _notUndressed, _readAsNumbers, _readAsUtc, _onTheDay;
    private string? _wayIn;
    private bool _unreadText;

    // The literal as it was written, where it may hold a second comparison, and whether a value was that text or held it.
    private string? _mayHoldTwo;
    private bool _met;

    private bool IsEquality => Operator is "=" or "!=";

    /// <summary>Whether the literal is text to a string: any that is quoted, and a bare one that writes no number and no date.</summary>
    private bool LiteralIsText => LiteralQuoted || (_number is null && _instant is null);

    public static bool TryParse(string expression, out WhereClause? clause, out string? error)
    {
        clause = null;
        error = null;
        var text = expression.Trim();

        var targetsRequest = false;
        if (text.StartsWith("req:", StringComparison.OrdinalIgnoreCase))
        {
            targetsRequest = true;
            text = text[4..].Trim();
        }

        string path;
        string? literal = null, written = null;
        var quoted = false;
        JsonElement? json = null;

        // The first operator ends the path, and all that follows it is the literal: `~ already exists` was read as an
        // `exists`, and answered 0.
        var at = OperatorAt(text, out var op);
        if (at >= 0)
        {
            path = text[..at].Trim();
            literal = written = text[(at + op!.Length + 2)..].Trim();
            if (literal.Length >= 2 && (literal[0] == '"' && literal[^1] == '"' || literal[0] == '\'' && literal[^1] == '\''))
            {
                literal = literal[1..^1];
                quoted = true;
            }

            json = AsJson(literal);
            if (!quoted && op is "<" or ">" or "<=" or ">=" && Unorderable(literal, json) is { } why)
            {
                error = $"{op} cannot order anything against {why}, in \"{expression}\"";
                return false;
            }
        }
        else
        {
            op = new[] { "!exists", "exists" }.FirstOrDefault(form => text.EndsWith(" " + form, StringComparison.OrdinalIgnoreCase));
            if (op is null)
            {
                error = Operators.FirstOrDefault(o => text.EndsWith(" " + o, StringComparison.Ordinal)) is { } last
                    ? $"{last} needs a literal in \"{expression}\""
                    : $"no operator in \"{expression}\"";
                return false;
            }
            path = text[..^(op.Length + 1)].Trim();
        }

        // What follows the first operator is its literal, so a second comparison was text that no value equals: 0, and nothing
        // said. Between quotes it is text.
        var oneText = quoted && !literal!.Contains(text[^1]);
        var bare = QuotedKey().Replace(path, ""); // a quoted key may hold any of it
        var afterExists = AfterExists().Match(bare);
        if (afterExists is { Success: true, Groups: var groups } && !groups["more"].Success)
        {
            error = $"exists takes no literal, in \"{expression}\"; a key that holds the word is written ['file exists']";
            return false;
        }
        if (SecondComparison().IsMatch(oneText || written is null ? bare : $"{bare} {written}") || afterExists.Success)
        {
            error = $"one comparison to a --where, and \"{expression}\" holds two: repeat it for AND, run the command again for OR, or quote the literal if all of it is text";
            return false;
        }

        if (path.Length == 0)
        {
            error = $"no path in \"{expression}\"";
            return false;
        }

        if (!PathEngine.TryParse(path, out var segments, out var pathError))
        {
            error = pathError;
            return false;
        }

        clause = new WhereClause
        {
            Raw = expression,
            TargetsRequest = targetsRequest,
            Path = path,
            Segments = segments,
            Operator = op,
            Literal = literal,
            LiteralQuoted = quoted,
            _json = json,
            _number = literal is null ? null : NumberLiteral.Read(literal),
            _instant = literal is not null && Instant.TryParse(literal, out var instant) ? instant : null,
            _dressed = literal is null ? [] : NumberLiteral.Undressed(literal),
            // With no `$` it may be text, an SQL statement's for one, so it is compared, and said.
            _mayHoldTwo = !oneText && written is not null && Joined().IsMatch(written) ? written : null
        };
        return true;
    }

    /// <summary>What nothing is ordered against, and what to do instead; null for any other literal.</summary>
    private static string? Unorderable(string literal, JsonElement? json) =>
        json is not null ? "an object or an array; compare one value of it"
        : literal.ToLowerInvariant() is "null" or "true" or "false" ? $"{literal}; = and != compare with it"
        : NumberLiteral.Undressed(literal) is { Count: > 0 } meant ? $"{literal}, which is text here; write it {NumberLiteral.Either(meant)} to compare numbers, or quote it to compare text"
        : null;

    /// <summary>
    /// Where the first operator's leading space is, or -1. Operators are space-delimited, which makes the scan unambiguous:
    /// " = " never occurs inside " >= " or " != ". A bracket-quoted key may hold one, and is stepped over.
    /// </summary>
    private static int OperatorAt(string text, out string? op)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text.AsSpan(i).StartsWith("['") && text.IndexOf("']", i + 2, StringComparison.Ordinal) is >= 0 and var end)
                i = end + 1;
            else if (text[i] == ' ' && Operators.FirstOrDefault(o => text.AsSpan(i + 1).StartsWith(o) && text.AsSpan(i + 1 + o.Length).StartsWith(" ")) is { } found)
            {
                op = found;
                return i;
            }
        }
        op = null;
        return -1;
    }

    /// <summary>Whether a key written bare would end its path in a clause, as <c>a = b</c> and <c>file exists</c> do, or look with its child like the start of a second one, as <c>a, $</c> does.</summary>
    public static bool EndsAPath(string key) =>
        (key.Contains(' ') && OperatorAt(key + " ", out _) >= 0)
        || (key.Contains("exists", StringComparison.OrdinalIgnoreCase) && AfterExists().IsMatch(key))
        || (key.Contains('$') && SecondComparison().IsMatch(key + "."));

    // A word between two parts, or its sign, and a path after it. `$.99` is a price.
    [GeneratedRegex(@"(?:[\s)""'](?:AND|OR)\b|&&|\|\||,)\s*(?:(?:NOT|exists)\b\s*|!\s*|\(\s*)*(?:req:\s*)?\$(?:\.(?![0-9])|\[)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecondComparison();

    /// <summary>A word that joins two parts of a literal, or its sign. What follows it is not looked at: <c>AND w == 6</c> is as much a mistake as <c>AND w = 6</c>.</summary>
    [GeneratedRegex(@"[\s)""'](?:AND|OR)\b|&&|\|\|", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Joined();

    /// <summary>An <c>exists</c> before the operator, which ends a clause. It read as part of a key's name.</summary>
    [GeneratedRegex(@"\s!?exists(?:$|\s+(?<more>\S))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AfterExists();

    [GeneratedRegex(@"\['.*?'\]")]
    private static partial Regex QuotedKey();

    /// <summary>The literal as an object or an array, or null when it is neither.</summary>
    private static JsonElement? AsJson(string literal)
    {
        if (literal is not ['{' or '[', ..])
            return null;
        try
        {
            using var document = JsonDocument.Parse(literal);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether the body satisfies this clause. Any selected value passing is a pass.</summary>
    /// <param name="root">The body.</param>
    /// <param name="category">The dependency category of the call that carried it, which decides the wrappers read in it.</param>
    public bool Evaluate(JsonElement root, string? category)
    {
        switch (Operator)
        {
            case "exists":
                return PathEngine.SelectAll(root, Segments).Any();
            case "!exists":
                return !PathEngine.SelectAll(root, Segments).Any();
        }

        foreach (var (_, value) in PathEngine.SelectAll(root, Segments))
        {
            var holds = Compare(value, category);
            _met |= holds == (Operator is "=" or "~");
            if (holds)
                return true;
        }
        return false;
    }

    private bool Compare(PathValue value, string? category)
    {
        // Strings compare on their unescaped text so `= APPROVED` matches "APPROVED", and a wrapper on what it holds.
        var single = value.TryScalar(category, out var scalar);
        if (Operator is "~" or "!~")
        {
            var holds = (single ? scalar.Text : value.Element.GetRawText()).Contains(Literal!, StringComparison.OrdinalIgnoreCase) == (Operator == "~");
            if (single && IsMeantOtherwise(scalar, holds))
                _notUndressed++;
            return holds;
        }

        var asText = single ? string.Compare(scalar.Text, Literal, StringComparison.OrdinalIgnoreCase) : 1;
        // As JSON, so neither spacing nor the order of members matters: Kronikol writes MongoDB's empty filter `{ }`. A
        // wrapper too, so that what `values` printed can be pasted back.
        if (_json is { } json && IsEquality)
            return (asText == 0 || SameJson(value, json)) == (Operator == "=");

        if (!single)
        {
            // `!= null` asks whether there is one, and an object is. Any other literal is a single value, which an object
            // or an array cannot be compared with: read as text, `{` and `[` came after every digit, so `> 2099-01-01` held
            // for each of them and `= …` for none, with nothing said.
            if (!IsEquality || LiteralQuoted || !string.Equals(Literal, "null", StringComparison.OrdinalIgnoreCase))
            {
                _notCompared++;
                _wayIn ??= WayInto(value.Element, category);
            }
            return Operator == "!=";
        }

        if (_number is { } number && scalar.TryNumber(readText: !LiteralQuoted, out var own))
        {
            var order = number.Order(scalar, own);
            // Right for an amount ("1000.50" is 1000.5) and wrong for a version ("1.10" is not 1.1), so it is said where its
            // text would have answered otherwise.
            if (scalar.IsText && (!IsEquality || order == 0 != (asText == 0)))
                _readAsNumbers++;
            return Holds(order);
        }

        if (_instant is { } instant && scalar.TryInstant(readText: !LiteralQuoted, out var moment))
        {
            var order = moment.CompareTo(instant);
            if (moment.ZoneCouldDecide(instant))
                _readAsUtc++;
            // `= 2026-12-27` is asked of the day as often as of its midnight, and `>` takes in the day it names.
            if (moment.FallsOn(instant) && Holds(order) != Holds(0))
                _onTheDay++;
            return Holds(order);
        }

        // An ordering compares two of a kind. As text, 200 came before Ready, and null after any word up to N.
        var alike = IsEquality || (LiteralIsText && scalar.HoldsText);
        var answer = alike && Holds(asText);
        if (IsMeantOtherwise(scalar, answer))
        {
            _notUndressed++;
        }
        else if (!alike)
        {
            if (LiteralIsText)
                _notText++;
            else
                _notCompared++;
            _unreadText |= scalar.IsText;
        }
        return answer;
    }

    /// <summary>Whether a number the literal may mean answers otherwise than its text did: <c>1,000</c> is text to a clause, and a number to whoever wrote it.</summary>
    private bool IsMeantOtherwise(ScalarValue scalar, bool answer)
    {
        if (_dressed.Count == 0 || !scalar.TryNumber(readText: !LiteralQuoted, out var amount))
            return false;
        foreach (var meant in _dressed)
        {
            var holds = Operator is "~" or "!~" ? scalar.Text.Contains(meant.Number.ToString()) == (Operator == "~") : Holds(meant.Order(scalar, amount));
            if (holds != answer)
                return true;
        }
        return false;
    }

    private bool Holds(int order) => Operator switch
    {
        "=" => order == 0,
        "!=" => order != 0,
        "<" => order < 0,
        ">" => order > 0,
        "<=" => order <= 0,
        ">=" => order >= 0,
        _ => false
    };

    private static bool SameJson(PathValue value, JsonElement json) =>
        value.Kind == json.ValueKind
        && (JsonText.Same(value.Element, json)
            || string.Equals(value.Compact(), new PathValue(json).Compact(), StringComparison.OrdinalIgnoreCase));

    /// <summary>What to write in place of the clause's path, to reach a value it can compare.</summary>
    private string WayInto(JsonElement container, string? category)
    {
        if (container.ValueKind == JsonValueKind.Array)
            return container.GetArrayLength() == 0 ? $"{Path} is an empty array" : $"{Path} is an array: {Path}[*] reads each element";
        foreach (var member in container.EnumerateObject())
            if (ScalarValue.TryRead(member.Value, category, out _))
                return $"{Path} is an object: name a member, such as {PathEngine.Append(Path, JsonText.NameOf(member))}";
        return container.GetPropertyCount() == 0 ? $"{Path} is an empty object" : $"{Path} is an object: name one of its members";
    }

    /// <summary>
    /// What the clause has to say about the values it met, so a call that dropped out, or stayed in, for one it could not
    /// compare is not dropped or kept unseen.
    /// </summary>
    public IEnumerable<string> Notes()
    {
        if (_mayHoldTwo is not null && !(_met && Operator is "=" or "!=" or "~" or "!~"))
            yield return $"one comparison to a --where, and the literal of \"{Raw}\" is all of {_mayHoldTwo}: repeat --where for AND, or run the command again for OR";

        if (_notCompared > 0)
        {
            var what = LiteralIsText ? Counted(_notCompared, "value was an object or an array", "values were objects or arrays")
                : _number is not null ? Counted(_notCompared, "value was not a number", "values were not numbers")
                : Counted(_notCompared, "value was not a date", "values were not dates");
            yield return $"{what} for --where \"{Raw}\", and {(Operator == "!=" ? "passed" : "failed")} it"
                         + (_wayIn is not null ? $" ({_wayIn})" : _unreadText ? "; quote the literal to compare text" : "");
        }

        if (_notText > 0)
            yield return Counted(_notText, "value was not text", "values were not text") + $", as the literal is, for --where \"{Raw}\", and failed it";

        if (_notUndressed > 0)
            yield return Counted(_notUndressed, "value is a number", "values are numbers") + $", and the literal of --where \"{Raw}\" is text: write it {NumberLiteral.Either(_dressed)} to compare them";

        if (_readAsNumbers > 0)
            yield return Counted(_readAsNumbers, "string was read as the number it writes", "strings were read as the numbers they write")
                         + $" for --where \"{Raw}\"; quote the literal to compare text";

        if (_readAsUtc > 0)
            yield return _instant!.Value.LacksZone
                ? $"the {(_instant.Value.IsDay ? "day" : "time")} of --where \"{Raw}\" has no zone and was read as UTC"
                : Counted(_readAsUtc, "time had no zone and was read as UTC", "times had no zone and were read as UTC") + $" for --where \"{Raw}\"";

        if (_onTheDay > 0)
            yield return Counted(_onTheDay, "time", "times") + $" fell on the day of --where \"{Raw}\", which was read as the midnight it begins with"
                         + (IsEquality ? "; ~ finds the whole day" : "");

        static string Counted(int count, string one, string several) => $"{count} {(count == 1 ? one : several)}";
    }
}
