using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Kronikol.Query;

namespace Kronikol.Tests.Tool;

/// <summary>
/// The rule of #168 (plans/TYPED_VALUES_PLAN.md §4) over values nobody picked. A number, a moment or a word is written in
/// one of the forms the systems of a report write it in, and a clause over it answers, and says, what the value itself
/// does: worked out here from the <see cref="decimal"/> or the <see cref="DateTimeOffset"/>, never from the text.
/// </summary>
public class TypedValueWorldTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-typed-world").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    /// <summary>One value of a body: what it is, how it is written, and what a comparison may take it for.</summary>
    /// <param name="Json">The JSON the body holds.</param>
    /// <param name="Category">The kind of store whose call carried it.</param>
    /// <param name="Text">Its own text, or null for an object or an array that is no wrapper.</param>
    /// <param name="Number">The number it is, or that its text writes.</param>
    /// <param name="Moment">The moment it is, or that its text writes, in UTC.</param>
    /// <param name="Typed">Whether the number or the moment is a type of its own, and not a string's reading.</param>
    /// <param name="Zoned">For a moment: whether it was written with a zone; null for a day.</param>
    private sealed record Value(string Json, string Category, string? Text, decimal? Number = null, DateTimeOffset? Moment = null, bool Typed = false, bool? Zoned = null)
    {
        /// <summary>Whether it is text: a string, or a wrapper of one, and not a flag, null, a number or a date.</summary>
        public bool IsText => Text is not null && !Typed && Json is not ("true" or "null");

        /// <summary>Whether it is a double: MongoDB's, or a JSON number with a point or an exponent.</summary>
        public bool IsDouble => Typed && Number is not null && (Json.Contains("$numberDouble") || (Json == Text && Text.AsSpan().ContainsAny('.', 'e', 'E')));
    }

    /// <summary>The literal of a clause, and the same reading of it. <paramref name="Dressed"/> is what is meant by one that writes a number with separators or a currency.</summary>
    private sealed record Literal(string Text, bool Quoted, decimal? Number = null, DateTimeOffset? Moment = null, bool? Zoned = null, decimal[]? Dressed = null)
    {
        public bool IsDouble => Number is not null && Text.AsSpan().ContainsAny('.', 'e', 'E');
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void A_clause_answers_what_the_value_says_whatever_it_is_written_in(int seed)
    {
        var random = new Random(168_000 + seed);
        // A list to a call, so that a clause meets several values and passes on the first that holds.
        var calls = Enumerable.Range(0, 30).Select(_ =>
        {
            var category = random.Next(3) == 0 ? "DynamoDB" : random.Next(2) == 0 ? "MongoDB" : "CosmosDB";
            return Enumerable.Range(0, random.Next(1, 5)).Select(_ => AnyValue(random, category, doubles: true)).ToArray();
        }).ToArray();
        var report = TypedValueReport.Write(Path.Combine(_directory, "world.json"),
            [.. calls.Select(values => ((string?)values[0].Category, "{ \"v\" : [" + string.Join(", ", values.Select(v => v.Json)) + "] }"))]);
        var met = calls.SelectMany(values => values).ToArray();

        for (var i = 0; i < 40; i++)
        {
            var op = Pick(random, "=", "!=", "<", ">", "<=", ">=", "~", "!~");
            var literal = op.EndsWith('~') && random.Next(2) == 0 && PartOf(random, met) is { } part ? part : AnyLiteral(random, met);
            if (!literal.Quoted && (literal.Text == "true" || literal.Dressed is not null) && op is "<" or ">" or "<=" or ">=")
                continue; // refused
            var clause = $"$.v[*] {op} {(literal.Quoted ? $"\"{literal.Text}\"" : literal.Text)}";

            var said = new Said();
            var expected = calls.Count(values => values.Any(value => Holds(value, op, literal, said)));

            var (output, error, exit) = Run("interactions", report, "--where", clause, "--count");
            Assert.True(exit == 0, $"{clause}: {error}");
            Assert.True(expected == int.Parse(output, CultureInfo.InvariantCulture), $"seed {seed}: {clause}: {output.Trim()} calls, expected {expected}\n{error}");
            Assert.True(said.Lines(op, literal).SequenceEqual(Told(error)), $"seed {seed}: {clause}: said\n{error}\nexpected\n{string.Join("\n", said.Lines(op, literal))}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Stats_are_those_of_the_numbers_the_values_say(int seed)
    {
        var random = new Random(16_800 + seed);
        var values = Enumerable.Range(0, 60).Select(_ => AnyValue(random, Pick(random, "MongoDB", "DynamoDB", "CosmosDB"))).ToArray();
        var report = TypedValueReport.Write(Path.Combine(_directory, "stats.json"), [.. values.Select(v => ((string?)v.Category, $$"""{ "v" : {{v.Json}} }"""))]);
        var numbers = values.Select((v, n) => (v.Number, v.Typed, Address: $"s0/i{2 * n + 1}")).Where(v => v.Number is not null).Select(v => (Number: v.Number!.Value, v.Typed, v.Address)).ToList();
        var ordered = numbers.OrderBy(n => n.Number).ToList();
        var sum = numbers.Sum(n => n.Number);
        var mean = sum / numbers.Count;

        var (output, _, exit) = Run("values", report, "--path", "$.v", "--stats");

        Assert.Equal(0, exit);
        Assert.Contains($"count {numbers.Count} · absent 0 · non-numeric {values.Length - numbers.Count} · distinct {numbers.Select(n => n.Number).Distinct().Count()}\n", output.ReplaceLineEndings("\n"));
        Assert.Contains($"min {Plain(ordered[0].Number)} ({ordered[0].Address}) · median {Plain(ordered[ordered.Count / 2].Number)} · max {Plain(ordered[^1].Number)} "
                        + $"({ordered[^1].Address}) · sum {Plain(sum)} · mean {Plain(Short(mean))}", output);
        var text = numbers.Count(n => !n.Typed);
        Assert.Contains($"{text} of the numbers {(text == 1 ? "was" : "were")} written as text", output);

        static decimal Short(decimal mean) => Math.Abs(mean) >= 0.1m ? Math.Round(mean, 4)
            : decimal.Parse(mean.ToString("E3", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    // ─── What the answer is, from the value ────────────────────

    private sealed class Said
    {
        public int NotCompared, Containers, Unread, NotText, Dressed, ReadAsNumbers, ReadAsUtc, OnTheDay;

        public IEnumerable<string> Lines(string op, Literal literal)
        {
            if (NotCompared > 0)
                yield return $"{NotCompared} not {(literal.Quoted || (literal.Number ?? (object?)literal.Moment) is null ? "one value" : literal.Number is null ? "a date" : "a number")}, {(op == "!=" ? "passed" : "failed")}"
                             + (Containers > 0 ? ", with the way in" : Unread > 0 ? ", quote it" : "");
            if (NotText > 0)
                yield return $"{NotText} not text, failed";
            if (Dressed > 0)
                yield return $"{Dressed} numbers, write {string.Join(" or ", literal.Dressed!.Select(Plain))}";
            if (ReadAsNumbers > 0)
                yield return $"{ReadAsNumbers} read as numbers";
            if (ReadAsUtc > 0)
                yield return literal.Zoned is null ? "the literal's day read as UTC" : literal.Zoned == false ? "the literal read as UTC" : $"{ReadAsUtc} read as UTC";
            if (OnTheDay > 0)
                yield return $"{OnTheDay} on the day" + (op is "=" or "!=" ? ", ~ finds it" : "");
        }
    }

    private static readonly TimeSpan FurthestZone = TimeSpan.FromHours(14);

    private static bool Holds(Value value, string op, Literal literal, Said said)
    {
        var equality = op is "=" or "!=";
        if (op is "~" or "!~")
        {
            // What it holds as text: a wrapper's own, and an object's or an array's as the body writes it.
            var holds = (value.Text ?? value.Json).Contains(literal.Text, StringComparison.OrdinalIgnoreCase);
            if (!holds && value.Number is not null && (value.Typed || !literal.Quoted) && literal.Dressed is { } means && means.Any(m => value.Text!.Contains(Plain(m))))
                said.Dressed++;
            return holds == (op == "~");
        }
        if (value.Text is null)
        {
            said.NotCompared++;
            said.Containers++;
            return op == "!=";
        }

        var asText = string.Compare(value.Text, literal.Text, StringComparison.OrdinalIgnoreCase);
        var reads = value.Typed || !literal.Quoted; // a string is text against a quoted literal
        if (reads && value.Number is { } number && literal.Number is { } wanted)
        {
            var order = Order(value, number, wanted, literal.IsDouble);
            if (!value.Typed && (!equality || order == 0 != (asText == 0)))
                said.ReadAsNumbers++;
            return Is(order, op);
        }
        if (reads && value.Moment is { } moment && literal.Moment is { } at)
        {
            var order = moment.UtcTicks.CompareTo(at.UtcTicks);
            // A time with no zone could be in any. A day is asked of the calendar the other was written by, which its text shows.
            if (value.Zoned is { } one && literal.Zoned is { } other
                    ? one != other && (moment - at).Duration() <= FurthestZone
                    : order != Math.Sign(string.CompareOrdinal(Clock(value.Text), Clock(literal.Text))))
                said.ReadAsUtc++;
            // The clause took the day's midnight. A time written with that day's date is one the whole day would take as equal to it.
            if (literal.Zoned is null && value.Text.StartsWith(literal.Text, StringComparison.Ordinal) && Is(0, op) != Is(order, op))
                said.OnTheDay++;
            return Is(order, op);
        }
        if (!equality && !literal.Quoted && (literal.Number is not null || literal.Moment is not null))
        {
            said.NotCompared++;
            said.Unread += value.IsText ? 1 : 0;
            return false;
        }
        var answer = (equality || value.IsText) && Is(asText, op);
        if (reads && value.Number is { } amount && literal.Dressed is { } meant && meant.Any(m => Is(Order(value, amount, m, isDouble: decimal.Truncate(m) != m), op) != answer))
            said.Dressed++;
        else if (!equality && !value.IsText)
            said.NotText++;
        return answer;
    }

    /// <summary>Two numbers are one where a double is all that was written of one of them, and it is the other's too: a whole number's or a double's.</summary>
    private static int Order(Value value, decimal number, decimal wanted, bool isDouble) =>
        (value.IsDouble || (isDouble && decimal.Truncate(number) == number)) && (double)number == (double)wanted ? 0 : number.CompareTo(wanted);

    private static string Plain(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    /// <summary>The date and the time a text shows, with no zone and in one form, so that two of them order as text.</summary>
    private static string Clock(string text)
    {
        if (text.Length == 10)
            return text + "T00:00:00";
        var end = 20;
        while (text.Length > 19 && text[19] is '.' or ',' && end < text.Length && char.IsAsciiDigit(text[end]))
            end++;
        var fraction = text.Length > 19 && text[19] is '.' or ',' ? text[20..end].TrimEnd('0') : "";
        return $"{text[..10]}T{text[11..19]}{(fraction.Length > 0 ? "." + fraction : "")}";
    }

    private static bool Is(int order, string op) => op switch
    {
        "=" => order == 0,
        "!=" => order != 0,
        "<" => order < 0,
        ">" => order > 0,
        "<=" => order <= 0,
        _ => order >= 0
    };

    /// <summary>The notes of an answer, cut to what they count.</summary>
    private static IEnumerable<string> Told(string error)
    {
        foreach (var line in error.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var count = line.Split(' ')[0];
            var way = line.Contains(" ($.v[*] is an ") ? ", with the way in" : line.EndsWith("; quote the literal to compare text", StringComparison.Ordinal) ? ", quote it" : "";
            yield return line.Contains(" was an object or an array ") || line.Contains(" were objects or arrays ") ? $"{count} not one value, {Outcome(line)}{way}"
                : line.Contains(" not a number ") || line.Contains(" not numbers ") ? $"{count} not a number, {Outcome(line)}{way}"
                : line.Contains(" not a date ") || line.Contains(" not dates ") ? $"{count} not a date, {Outcome(line)}{way}"
                : line.Contains(" not text, as the literal is, ") ? $"{count} not text, {Outcome(line)}"
                : line.Contains(" is text: write it ") ? $"{count} numbers, write {line.Split(" is text: write it ")[1].Replace(" to compare them", "")}"
                : line.StartsWith("the time of ", StringComparison.Ordinal) ? "the literal read as UTC"
                : line.StartsWith("the day of ", StringComparison.Ordinal) ? "the literal's day read as UTC"
                : line.Contains("read as UTC") ? $"{count} read as UTC"
                : line.Contains("read as the number") ? $"{count} read as numbers"
                : line.Contains(" fell on the day of ") ? $"{count} on the day" + (line.EndsWith("; ~ finds the whole day", StringComparison.Ordinal) ? ", ~ finds it" : "")
                : line;
        }

        static string Outcome(string line) => line.Contains(", and passed it") ? "passed" : line.Contains(", and failed it") ? "failed" : "?";
    }

    // ─── Values, and the forms they are written in ─────────────

    private static readonly string[] Words = ["Ready", "ready", "Shipped", "07700900000", "1,000", "1234e567", "+5", "NaN", "2026-02-30", "2026-12-27T24:00:00Z", "", "true", "null"];

    private static Value AnyValue(Random random, string category, bool doubles = false) => random.Next(10) switch
    {
        < 4 => WriteNumber(random, AnyNumber(random), category, doubles),
        < 7 => WriteMoment(random, AnyMoment(random), category),
        7 => WriteWord(random, Pick(random, Words), category),
        8 => random.Next(2) == 0 ? new("true", category, "true") : new("null", category, "null"),
        _ => new(Pick(random, "{ }", "[]", "[1]", """{ "$gt" : 5 }""", """{"integerValue":"5"}""", """{ "a" : { "$numberInt" : "5" }, "b" : 1 }""",
            category == "DynamoDB" ? """{"M":{"a":{"N":"5"}}}""" : """{"N":"5"}"""), category, null)
    };

    private static decimal AnyNumber(Random random) => random.Next(8) == 0
        ? random.NextInt64(1L << 53, long.MaxValue) * (random.Next(2) * 2 - 1) // an id, past what a double tells from its neighbours
        : new decimal(random.Next(random.Next(1, 100_000)), random.Next(4) == 0 ? random.Next() : 0, 0, random.Next(2) == 0, (byte)random.Next(0, 6));

    private static DateTimeOffset AnyMoment(Random random)
    {
        var day = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero).AddDays(random.Next(-2, 3));
        return random.Next(4) == 0 ? day : day.AddMilliseconds(random.Next(86_400_000)).AddTicks(random.Next(3) == 0 ? random.Next(10_000) : 0);
    }

    private static Value WriteNumber(Random random, decimal number, string category, bool doubles)
    {
        // The 17 digits some write of a double, which are not the number's own: a double tells apart any two of fifteen.
        if (doubles && random.Next(6) == 0 && Math.Abs(number) < 1_000_000_000m && decimal.Truncate(number) != number)
        {
            var written = ((double)number).ToString("G17", CultureInfo.InvariantCulture);
            return new(random.Next(2) == 0 ? written : $$"""{ "$numberDouble" : "{{written}}" }""", category, written, number, Typed: true);
        }

        var plain = number.ToString(CultureInfo.InvariantCulture);
        var text = NumberText(random, number);
        var whole = decimal.Truncate(number) == number && Math.Abs(number) < long.MaxValue;
        return random.Next(category == "DynamoDB" ? 8 : 5) switch
        {
            0 => new(text, category, text, number, Typed: true),
            1 => Wrapped("$numberDecimal", text),
            2 => Wrapped("$numberDouble", text),
            3 when whole => Wrapped(random.Next(2) == 0 ? "$numberLong" : "$numberInt", decimal.Truncate(number).ToString("0", CultureInfo.InvariantCulture)),
            5 or 6 => new($$"""{"N":"{{text}}"}""", category, text, number, Typed: true),
            7 => new($$"""{"S":"{{plain}}"}""", category, plain, number),
            _ => new($"\"{plain}\"", category, plain, number)
        };

        Value Wrapped(string type, string written) => new($$"""{ "{{type}}" : "{{written}}" }""", category, written, number, Typed: true);
    }

    /// <summary>A number as JSON may write it: plain, or with an exponent.</summary>
    private static string NumberText(Random random, decimal number)
    {
        if (random.Next(3) > 0)
            return number.ToString(CultureInfo.InvariantCulture);
        var digits = new BigInteger(number * 100_000m);
        return $"{digits}{Pick(random, "e", "E")}-{Pick(random, "", "0")}5";
    }

    private static Value WriteMoment(Random random, DateTimeOffset moment, string category)
    {
        var milliseconds = moment.ToUnixTimeMilliseconds();
        var typed = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        var (text, zoned) = MomentText(random, moment);
        return random.Next(category == "DynamoDB" ? 6 : 5) switch
        {
            0 => new($$"""{ "$date" : "{{Iso(typed)}}Z" }""", category, Iso(typed) + "Z", Moment: typed, Typed: true, Zoned: true),
            1 => new($$"""{ "$date" : { "$numberLong" : "{{milliseconds}}" } }""", category, Iso(typed) + "Z", Moment: typed, Typed: true, Zoned: true),
            2 => new($$"""{ "$date" : {{milliseconds}} }""", category, Iso(typed) + "Z", Moment: typed, Typed: true, Zoned: true),
            5 => new($$"""{"S":"{{text}}"}""", category, text, Moment: moment, Zoned: zoned),
            _ => new($"\"{text}\"", category, text, Moment: moment, Zoned: zoned)
        };
    }

    private static string Iso(DateTimeOffset moment) =>
        moment.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + (moment.Millisecond == 0 ? "" : moment.ToString("'.'fff", CultureInfo.InvariantCulture));

    /// <summary>A moment as a service may write it: in UTC, at an offset, with no zone, or as a day when it is one.</summary>
    private static (string Text, bool? Zoned) MomentText(Random random, DateTimeOffset moment)
    {
        if (moment.TimeOfDay == TimeSpan.Zero && random.Next(2) == 0)
            return (moment.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null);
        var offset = TimeSpan.FromMinutes(15 * random.Next(-48, 57));
        var kind = random.Next(3);
        var local = kind == 1 ? moment.ToOffset(offset) : moment;
        var fraction = local.Ticks % TimeSpan.TicksPerSecond == 0 && random.Next(2) == 0 ? "" : local.ToString(Pick(random, "'.'fffffff", "'.'fffffff'00'", "','fffffff"), CultureInfo.InvariantCulture);
        var time = local.ToString(Pick(random, "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm:ss"), CultureInfo.InvariantCulture) + fraction;
        return kind switch
        {
            0 => (time + Pick(random, "Z", "z", "+00:00", " UTC", " GMT", "Z[UTC]", " +0000 UTC"), true),
            1 => (time + Pick(random, "", " ") + local.ToString("zzz", CultureInfo.InvariantCulture).Replace(":", Pick(random, ":", "")) + Pick(random, "", "", " SAST", "[Africa/Johannesburg]"), true),
            _ => (time, false)
        };
    }

    private static Value WriteWord(Random random, string word, string category) =>
        category == "DynamoDB" && random.Next(2) == 0 ? new($$"""{"S":"{{word}}"}""", category, word)
        : random.Next(4) == 0 && word.Length > 0 ? new($$"""{ "$symbol" : "{{word}}" }""", category, word)
        : new($"\"{word}\"", category, word);

    /// <summary>One of the values' own, written again, or any other.</summary>
    private static Literal AnyLiteral(Random random, Value[] met)
    {
        var quoted = random.Next(4) == 0;
        var like = Pick(random, met);
        if (like.Number is not null || random.Next(4) == 0)
        {
            var number = like.Number ?? AnyNumber(random);
            if (random.Next(3) == 0)
                return Dress(random, number, quoted);
            if (Math.Abs(number) > 1L << 53 && decimal.Truncate(number) == number && random.Next(3) > 0)
            {
                // Its neighbour, or the double of the two, as a service without 64-bit integers writes it.
                number += random.Next(-300, 300);
                if (random.Next(2) == 0)
                {
                    var rounded = ((double)number).ToString("R", CultureInfo.InvariantCulture);
                    return new(rounded, quoted, Number: decimal.Parse(rounded, NumberStyles.Float, CultureInfo.InvariantCulture));
                }
            }
            return new(NumberText(random, number), quoted, Number: number);
        }
        if (like.Moment is not null || random.Next(3) == 0)
        {
            var moment = like.Moment ?? AnyMoment(random);
            var (text, zoned) = MomentText(random, moment);
            return new(text, quoted, Moment: moment, Zoned: zoned);
        }
        var word = Pick(random, Words.Where(w => w.Length > 0 && w is not ("null" or "07700900000" or "+5" or "1234e567")).ToArray()); // bare, those write numbers
        return new(word, quoted, Dressed: word == "1,000" ? [1000m] : null);
    }

    /// <summary>A piece of a word or a moment among the values, which <c>~</c> looks for, or null where the one picked has no letter in it.</summary>
    private static Literal? PartOf(Random random, Value[] met)
    {
        var text = Pick(random, met) is { Number: null, Text: { Length: > 1 } whole } ? whole : "";
        var from = random.Next(text.Length);
        var part = text.Length == 0 ? "" : text.Substring(from, random.Next(1, text.Length - from + 1)).Trim();
        return part.Any(char.IsAsciiLetter) && !part.StartsWith('"') && !part.EndsWith('"') ? new(random.Next(2) == 0 ? part : part.ToUpperInvariant(), Quoted: random.Next(2) == 0) : null;
    }

    /// <summary>A number as a page, a spreadsheet or code writes it, and what its reader may take it for.</summary>
    private static Literal Dress(Random random, decimal number, bool quoted)
    {
        var (by, point) = Pick(random, (",", "."), (".", ","), (" ", ","), ("_", "."), ("'", "."));
        var (minus, size) = (number < 0 ? "-" : "", Math.Abs(number));
        var plain = size.ToString(CultureInfo.InvariantCulture).Split('.');
        var (whole, fraction) = (decimal.Truncate(size), plain.Length > 1 ? plain[1] : "");
        var digits = whole.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", by) + (fraction.Length > 0 ? point + fraction : "");
        // With nothing around it, one that needs no separator, or whose one separator is a point, is a plain number.
        var bare = whole >= 1000 && (by != "." || fraction.Length > 0 || whole >= 1_000_000) || (point == "," && fraction.Length > 0);
        var around = bare && random.Next(2) == 0 ? "{0}" : Pick(random, "${0}", "£{0}", "{0} €", "€ {0}", "{0} USD", "EUR {0}");
        var text = random.Next(2) == 0 ? minus + string.Format(CultureInfo.InvariantCulture, around, digits) : string.Format(CultureInfo.InvariantCulture, around, minus + digits);
        // Three digits after the only point are a fraction to one reader and a group to another; after the only comma they are taken for a group.
        var three = whole is >= 1 and < 1000 && fraction.Length == 3;
        decimal[] meant = three ? point == "." ? [number * 1000, number] : [number * 1000]
            : by == "." && fraction.Length == 0 && whole is >= 1000 and < 1_000_000 ? [number, number / 1000]
            : [number];
        return new(text, quoted, Dressed: meant);
    }

    private static T Pick<T>(Random random, params T[] from) => from[random.Next(from.Length)];

    private static (string Output, string Error, int Exit) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        return (output.ToString(), error.ToString(), exit);
    }

    // ─── The numbers and the moments themselves ────────────────

    [Fact]
    public void Two_exact_numbers_order_as_the_numbers_they_write()
    {
        var random = new Random(168);
        for (var i = 0; i < 20_000; i++)
        {
            var (a, first) = Any();
            var (b, second) = random.Next(4) == 0 ? Again(a) : Any();
            Assert.True(ExactNumber.TryParse(first, out var x), first);
            Assert.True(ExactNumber.TryParse(second, out var y), second);
            var expected = Compare(a, b);
            Assert.True(expected == Math.Sign(x.CompareTo(y)), $"{first} against {second}: {x.CompareTo(y)}, expected {expected}");
            Assert.Equal(expected == 0, x.Equals(y));
            Assert.True(expected != 0 || x.GetHashCode() == y.GetHashCode(), $"{first} and {second} are one number with two hashes");
            Assert.Equal((a.Exponent >= 0 ? BigInteger.Zero : BigInteger.Remainder(a.Digits, BigInteger.Pow(10, -a.Exponent))).IsZero, x.IsWhole);
            // What it prints is a number again, and the same one.
            Assert.True(ExactNumber.TryParse(x.ToString(), out var printed) && printed.Equals(x), $"{first} printed as {x}");
            if (x.TryDecimal(out var held))
                Assert.True(ExactNumber.TryParse(held.ToString(CultureInfo.InvariantCulture), out var back) && back.Equals(x), $"{first} held as {held}");
        }

        ((BigInteger Digits, int Exponent), string) Any()
        {
            var digits = new BigInteger(random.NextInt64(random.NextInt64(1, long.MaxValue))) * (random.Next(8) == 0 ? BigInteger.Pow(10, 15) + random.Next() : 1) * (random.Next(2) * 2 - 1);
            return Again((random.Next(20) == 0 ? BigInteger.Zero : digits, random.Next(4) == 0 ? random.Next(-400, 400) : random.Next(-12, 6)));
        }

        // The digits with a point anywhere among them, the exponent that makes up for it, and zeros that say nothing.
        ((BigInteger Digits, int Exponent), string) Again((BigInteger Digits, int Exponent) number)
        {
            var zeros = random.Next(3);
            var digits = Pick(random, "", "0", "000") + BigInteger.Abs(number.Digits) + new string('0', zeros);
            var point = random.Next(digits.Length + 1);
            var exponent = number.Exponent - zeros + digits.Length - point;
            return (number, (number.Digits.Sign < 0 ? "-" : Pick(random, "", "", "+"))
                            + digits[..point] + (point == digits.Length && random.Next(2) == 0 ? "" : ".") + digits[point..]
                            + (exponent == 0 && random.Next(2) == 0 ? "" : Pick(random, "e", "E") + (exponent < 0 ? "-" : Pick(random, "", "+")) + Pick(random, "", "0") + Math.Abs(exponent)));
        }

        static int Compare((BigInteger Digits, int Exponent) a, (BigInteger Digits, int Exponent) b)
        {
            var lowest = Math.Min(a.Exponent, b.Exponent);
            return (a.Digits * BigInteger.Pow(10, a.Exponent - lowest)).CompareTo(b.Digits * BigInteger.Pow(10, b.Exponent - lowest));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData(".")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData("e5")]
    [InlineData("1.2.3")]
    [InlineData("1,000")]
    [InlineData("0x10")]
    [InlineData("1 ")]
    [InlineData("--1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("٣")] // a digit, and not one JSON writes
    public void What_is_no_number_is_not_read_as_one(string text) => Assert.False(ExactNumber.TryParse(text, out _));

    [Theory]
    [InlineData("1", "1")]
    [InlineData("-0.00", "0")]
    [InlineData("100", "100")]
    [InlineData("1000.50", "1000.5")]
    [InlineData("0.00001234", "0.00001234")]
    [InlineData("1E+3", "1000")]
    [InlineData("1234567890123456789012345678901234567890", "1234567890123456789012345678901234567890")]
    [InlineData("1e40", "1E+40")]
    [InlineData("12e-50", "1.2E-49")]
    [InlineData("-1.5e300", "-1.5E+300")]
    public void An_exact_number_prints_every_digit_it_has(string written, string printed)
    {
        Assert.True(ExactNumber.TryParse(written, out var number));
        Assert.Equal(printed, number.ToString());
    }

    [Fact]
    public void Two_moments_order_as_the_times_they_write()
    {
        var random = new Random(168);
        for (var i = 0; i < 20_000; i++)
        {
            var a = AnyMoment(random);
            var b = random.Next(4) == 0 ? a : AnyMoment(random);
            var (first, zoned) = MomentText(random, a);
            var (second, otherZoned) = MomentText(random, b);
            Assert.True(Instant.TryParse(first, out var x), first);
            Assert.True(Instant.TryParse(second, out var y), second);
            var order = a.UtcTicks.CompareTo(b.UtcTicks);
            Assert.True(order == Math.Sign(x.CompareTo(y)), $"{first} against {second}");
            Assert.Equal(zoned != true, x.LacksZone);
            Assert.Equal(zoned is null, x.IsDay);
            Assert.True(x.FallsOn(y) == (otherZoned is null && first.StartsWith(second, StringComparison.Ordinal)), $"{first} on {second}");
            var apart = (a - b).Duration();
            if (zoned is null || otherZoned is null)
                Assert.True(x.ZoneCouldDecide(y) == (order != Math.Sign(string.CompareOrdinal(Clock(first), Clock(second)))), $"{first} against {second}");
            else if ((apart - FurthestZone).Duration() > TimeSpan.FromSeconds(1)) // it counts whole seconds
                Assert.Equal(zoned != otherZoned && apart < FurthestZone, x.ZoneCouldDecide(y));
            Assert.True(Instant.TryParse(x.ToString(), out var printed) && printed.CompareTo(x) == 0, $"{first} printed as {x}");
        }

        Assert.Equal(-1, Order("2026-12-27T09:41:43.138000001Z", "2026-12-27T09:41:43.138000002Z")); // Java and Go write nine digits
        Assert.Equal(0, Order("2026-12-27T09:41:43.100Z", "2026-12-27T09:41:43.1Z"));
        Assert.Equal(-1, Order("0001-01-01T00:00:00+05:00", "0001-01-01T00:00:00Z"));
        Assert.Equal(1, Order("2024-02-29", "2024-02-28T23:59:59.999Z"));

        static int Order(string a, string b)
        {
            Assert.True(Instant.TryParse(a, out var x) & Instant.TryParse(b, out var y));
            return x.CompareTo(y);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026")]
    [InlineData("2026-12")]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-30")]
    [InlineData("0000-01-01")]
    [InlineData("20261227")]
    [InlineData("27-12-2026")]
    [InlineData("2026-12-27-001")]
    [InlineData("2026-12-27T")]
    [InlineData("2026-12-27T09")]
    [InlineData("2026-12-27T24:00:00Z")]
    [InlineData("2026-12-27T09:60:00Z")]
    [InlineData("2026-12-27T09:41:60Z")]
    [InlineData("2026-12-27T09:41:")]
    [InlineData("2026-12-27T09:41:43.")]
    [InlineData("2026-12-27T09:41:43.Z")]
    [InlineData("2026-12-27T09:41.5Z")]
    [InlineData("2026-12-27T09:41:43+")]
    [InlineData("2026-12-27T09:41:43+2")]
    [InlineData("2026-12-27T09:41:43+02:")]
    [InlineData("2026-12-27T09:41:43+02:0")]
    [InlineData("2026-12-27T09:41:43+24:00")]
    [InlineData("2026-12-27T09:41:43+02:60")]
    [InlineData("2026-12-27T09:41:43+02:00Z")]
    [InlineData("2026-12-27T09:41:43Z ")]
    [InlineData("2026-12-27_09:41:43Z")]
    [InlineData("2026-12-27T09:41:43 ")]
    [InlineData("2026-12-27T09:41:43,")]
    [InlineData("2026-12-27 09:41:43 PM")] // letters are a zone after an offset alone
    [InlineData("2026-12-27 09:41:43 SAST")]
    [InlineData("2026-12-27T09:41:43[Europe/Paris]")] // which moment that is depends on the day's rules in Paris
    [InlineData("2026-12-27T09:41:43+02:00 ")]
    [InlineData("2026-12-27T09:41:43+02:00 later")]
    [InlineData("2026-12-27T09:41:43+02:00[Europe/Paris")]
    [InlineData("2026-12-27T09:41:43+02:00 SAST m=+0.01")]
    [InlineData("2026-12-27 UTC")]
    public void What_is_no_whole_date_is_not_read_as_one(string text) => Assert.False(Instant.TryParse(text, out _));

    [Theory]
    [InlineData(0, "1970-01-01T00:00:00Z")]
    [InlineData(-1, "1969-12-31T23:59:59.999Z")]
    [InlineData(1798364503138, "2026-12-27T09:41:43.138Z")]
    [InlineData(1798364503000, "2026-12-27T09:41:43Z")]
    [InlineData(1798364503100, "2026-12-27T09:41:43.100Z")]
    [InlineData(long.MaxValue, "9223372036854775.807 s since 1970")]
    [InlineData(long.MinValue, "-9223372036854776.192 s since 1970")]
    public void Milliseconds_are_read_as_the_moment_they_count_to(long milliseconds, string written) =>
        Assert.Equal(written, Instant.OfMilliseconds(milliseconds).ToString());
}
