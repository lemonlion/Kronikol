using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Kronikol.PlantUml;
using Kronikol.Tracking;

namespace Kronikol.Query;

/// <summary>A tracked assertion as a diagram's note draws it (#206).</summary>
/// <param name="Address">The note's address, <c>sN/dK/nJ</c>, which <c>note</c> reads.</param>
/// <param name="Text">The assertion as the note words it, without its mark.</param>
/// <param name="Failed">Whether the note's mark is the failing one.</param>
/// <param name="Message">Why it failed; null for one that passed, and for one that failed with nothing said.</param>
/// <param name="SourceFile">The bare file name the assertion was written in, when its tracker knew.</param>
/// <param name="SourceLine">Its line, when its tracker knew that too.</param>
/// <param name="Steps">How many of its scenario's step bars are drawn before it, which is which step it was made in, or after.</param>
internal sealed record DrawnAssertion(string Address, string Text, bool Failed, string? Message, string? SourceFile, int? SourceLine, int Steps);

/// <summary>
/// The tracked assertions a scenario's diagrams draw and its steps do not hold (#206). An assertion becomes a row of the
/// step list only when Kronikol has a step open as it runs (<see cref="Track"/>), so a test with no steps, or one that asserts before its
/// first step or after its last, has its assertions in the diagram alone. The file holds them there whole: the text, the result, the failure
/// message and the source line, which this reads back.
/// </summary>
internal static partial class DrawnAssertions
{
    /// <summary>What <paramref name="scenario"/>'s diagrams draw and no step of it holds, in the order they are drawn.</summary>
    internal static List<DrawnAssertion> OutsideSteps(ScenarioEntry scenario, Func<Slice, string?> read)
    {
        var drawn = new List<DrawnAssertion>();
        var steps = 0;
        for (var d = 0; d < scenario.Diagrams.Count; d++)
            if (read(scenario.Diagrams[d]) is { } diagram)
                drawn.AddRange(Read(diagram, $"{scenario.Address}/d{d}", scenario.ErrorMessage, ref steps));
        if (drawn.Count == 0)
            return drawn;

        // A step list's rows, each with how many steps of the top level there are down to its own, which is how many bars its note is under.
        var above = 0;
        return Unlisted(drawn, [.. scenario.AllSteps().Select(row => (row.Step, Steps: row.Depth == 0 ? ++above : above)).Where(row => row.Step.IsAssertion)]);
    }

    /// <param name="diagram">The diagram's source.</param>
    /// <param name="diagramAddress">Its address, which the notes' addresses continue.</param>
    /// <param name="error">What the scenario says it failed with, which tells a failing note's message from a label of several lines.</param>
    internal static List<DrawnAssertion> Read(string diagram, string diagramAddress, string? error)
    {
        var steps = 0;
        return Read(diagram, diagramAddress, error, ref steps);
    }

    /// <param name="steps">How many step bars the scenario's diagrams before this one draw, and then how many with this one.</param>
    private static List<DrawnAssertion> Read(string diagram, string diagramAddress, string? error, ref int steps)
    {
        var drawn = new List<DrawnAssertion>();
        OpeningOfAnError[]? openings = null;
        var notes = PayloadReader.NoteBlocks(diagram, IsAssertionNote, out var bars);
        foreach (var note in notes)
        {
            var text = note.Text;
            var failed = text.StartsWith(Track.FailSymbol, StringComparison.Ordinal);
            if (!failed && !text.StartsWith(Track.PassSymbol, StringComparison.Ordinal))
                continue;

            // A passing note is its label alone, which a value of several lines or, before the marked line joins (3.0.86), a long
            // token breaks. A failing one has its message from the line after the label on.
            var labelEnd = failed ? LabelEnd(text, openings ??= OpeningOfAnError.Of(error)) : -1;
            var message = labelEnd < 0 ? null : text[(labelEnd + 1)..].Trim();
            var source = note.Comment is { } comment ? SourceComment().Match(comment) : Match.Empty;
            drawn.Add(new DrawnAssertion($"{diagramAddress}/n{note.Index}", (labelEnd < 0 ? text : text[..labelEnd])[Track.PassSymbol.Length..].Trim(), failed,
                string.IsNullOrEmpty(message) ? null : message,
                source.Success ? source.Groups[1].Value : null,
                // A tracker that was given the file and no line writes L0.
                source.Success && int.TryParse(source.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var line) && line > 0 ? line : null,
                steps + note.Steps));
        }

        steps += bars;
        return drawn;
    }

    /// <summary>
    /// Where a failing note's label ends, which the note does not say: the first line break, unless a value in the label has breaks of its own. So
    /// it is the one after which the note goes on as the scenario's error opens, and the surest of those: one that is in no quotes of the label, and
    /// after which the two read alike the longest. Where the error is another failure's, as it is of every attempt of a poll but the last, it is the
    /// first break that is in no quotes. What a break leaves on the wrong side is still in the note: nothing is lost.
    /// </summary>
    /// <remarks>
    /// A label has two kinds of quotes: a string literal's, as the code has it, and the <c>'</c> <see cref="AssertionExpressionFormatter"/> puts round
    /// a compared value, which can have breaks, quotes and apostrophes of its own and can have been cut anywhere.
    /// </remarks>
    private static int LabelEnd(string text, OpeningOfAnError[] openings)
    {
        var first = text.IndexOf('\n');
        if (first < 0 || text.IndexOf('\n', first + 1) < 0)
            return first;

        // How many quotes end the literal the text is in, 0 outside one, and -1 in a value of Kronikol's own quotes.
        var literal = 0;
        int firstOutside = -1, surest = -1, alike = 0;
        var isOutside = false;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '\n':
                    if (literal == 0 && firstOutside < 0)
                        firstOutside = i;
                    // The text goes on after the blank lines here, if there are some, and reads the same from each of them.
                    var next = i + 1;
                    while (next < text.Length && char.IsWhiteSpace(text[next]))
                        next++;
                    var likeness = openings.Length == 0 ? 0 : openings.Max(opening => opening.Likeness(text.AsSpan(next)));
                    if (likeness > 0 && ((literal == 0 && !isOutside) || (literal == 0 == isOutside && likeness > alike)))
                        (surest, alike, isOutside) = (i, likeness, literal == 0);
                    i = next - 1;
                    break;
                case '\\' when literal == 1 && i + 1 < text.Length && text[i + 1] == '"':
                    i++;
                    break;
                // An apostrophe has a letter before it, or after it where it is in a value.
                case '\'' when literal == 0 && (i == 0 || !char.IsLetterOrDigit(text[i - 1])):
                    literal = -1;
                    break;
                case '\'' when literal == -1 && (i + 1 == text.Length || !char.IsLetterOrDigit(text[i + 1])):
                    literal = 0;
                    break;
                case '"' when literal >= 0:
                    var run = 1;
                    while (i + run < text.Length && text[i + run] == '"')
                        run++;
                    literal = literal switch
                    {
                        0 => run == 2 ? 0 : run,
                        1 => run % 2 == 1 ? 0 : 1,
                        _ => run >= literal ? 0 : literal
                    };
                    i += run - 1;
                    break;
            }
        }

        return surest >= 0 ? surest : firstOutside >= 0 ? firstOutside : first;
    }

    /// <summary>
    /// What an error opens with, without its spaces, as an adapter joins an error's lines in its own way: the error itself, or what follows the
    /// exception's type or the step that a framework writes before it. Only the opening is read: an error can be megabytes, and a part of one that is
    /// found further in it can be the end of another failure's message as well.
    /// </summary>
    /// <param name="Text">The opening's characters.</param>
    /// <param name="FirstLine">How many of them its first line has: a text that reads alike for less than that is not the error's.</param>
    private sealed record OpeningOfAnError(string Text, int FirstLine)
    {
        private const int Characters = 4000;

        public static OpeningOfAnError[] Of(string? error)
        {
            if (string.IsNullOrWhiteSpace(error))
                return [];
            // As the note has it: a control character is its picture there.
            var opening = PlantUmlCreator.ReplaceXmlInvalidCharacters(error.Length > Characters ? error[..Characters] : error).TrimStart();
            var named = WhatIsNamedFirst().Match(opening);
            return named.Success && named.Length < opening.Length ? [From(opening), From(opening[named.Length..])] : [From(opening)];

            static OpeningOfAnError From(string opening)
            {
                var lineEnd = opening.IndexOf('\n');
                return new OpeningOfAnError(Unspaced(opening), Unspaced(lineEnd < 0 ? opening : opening[..lineEnd]).Length);
            }
        }

        /// <summary>For how many characters <paramref name="text"/> reads as this opening does, or 0 where that is less than its first line.</summary>
        public int Likeness(ReadOnlySpan<char> text)
        {
            var alike = 0;
            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c))
                    continue;
                if (alike == Text.Length || Text[alike] != c)
                    break;
                alike++;
            }
            return alike >= FirstLine ? alike : 0;
        }

        private static string Unspaced(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
    }

    /// <summary>What a framework names before the message of the exception that was thrown: its type, and the test or the step it was thrown in.</summary>
    [GeneratedRegex(@"^(?:(?:Test method \S+ threw exception:|Step [\d.]+:|[\w.+`]+(?:Exception|Error)[\w`]*\s*:)\s*)+")]
    private static partial Regex WhatIsNamedFirst();

    /// <summary>
    /// The line that opens an assertion's note: a box across the diagram that carries the stereotype, or, as Kronikol4J writes
    /// it, one of the two colours and nothing else. So a box a test draws itself in one of those colours, opening with the mark, reads as one too.
    /// </summary>
    private static bool IsAssertionNote(ReadOnlySpan<char> opener)
    {
        const string across = "hnote across";
        if (!opener.StartsWith(across, StringComparison.Ordinal))
            return false;
        var rest = opener[across.Length..].Trim();
        return rest.StartsWith("<<assertionNote>>", StringComparison.Ordinal)
               || rest.Equals(Track.PassColor, StringComparison.OrdinalIgnoreCase)
               || rest.Equals(Track.FailColor, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <paramref name="drawn"/> less the ones a step row holds, each row accounting for one note. A row and a note are one
    /// assertion where their result, source line, text and message agree, the text and the message being compared where either has them. One that
    /// no row is like is listed: an assertion listed twice is a nuisance, and one left out is what #206 is about. So two failures with one text and
    /// two messages are two, though the row's own note is not in the diagram, as one inside a block the test opened itself is not.
    /// </summary>
    private static List<DrawnAssertion> Unlisted(List<DrawnAssertion> drawn, List<(StepEntry Step, int Steps)> rows)
    {
        var left = drawn.ConvertAll(d => new Side(d.Failed, d.Text, d.Message, d.SourceFile, d.SourceLine, d.Steps, d));
        var unmatched = rows.ConvertAll(row => new Side(row.Step.Failed, row.Step.Text, row.Step.FailureMessage, row.Step.SourceFile, row.Step.SourceLine, row.Steps));
        foreach (var alike in Likenesses)
        {
            if (left.Count == 0 || unmatched.Count == 0)
                break;
            unmatched.RemoveAll(row =>
            {
                // Of several that read alike, the one under the bar of the row's step: a helper asserts the same before a step and in it.
                var at = left.FindIndex(note => note.Steps == row.Steps && note.MayBe(row) && alike(note, row));
                if (at < 0)
                    at = left.FindIndex(note => note.MayBe(row) && alike(note, row));
                if (at < 0)
                    return false;
                left.RemoveAt(at);
                return true;
            });
        }

        return left.ConvertAll(note => note.Drawn!);
    }

    private static readonly Func<Side, Side, bool>[] Likenesses =
    [
        (note, row) => note.Words == row.Words && note.MessageWords == row.MessageWords,
        // A step row had no message before 3.0.47.
        (note, row) => note.Words == row.Words && row.MessageWords.Length == 0,
        // A label of several lines can end elsewhere in the note, and another version lost some of what the two say on its way there.
        (note, row) => note.Bare == row.Bare,
    ];

    /// <summary>A note or a step row, as the two are compared.</summary>
    private sealed class Side(bool failed, string text, string? message, string? file, int? line, int steps, DrawnAssertion? drawn = null)
    {
        private readonly bool _failed = failed;
        private readonly string? _file = file;
        private readonly int? _line = line;
        private string? _words, _messageWords, _bare;

        // An ingest's row carries the mark its note does and an in-process one does not, and a text can open with a mark of its own, behind
        // a line break or a tag, so neither is compared with any.
        private static readonly char[] Marks = [.. Track.PassSymbol, .. Track.FailSymbol, ' '];

        public DrawnAssertion? Drawn => drawn;
        public int Steps => steps;

        // The note capitalises what the row may not, and is drawn in lines the row does not have.
        public string Words => _words ??= WordsOf(text).TrimStart(Marks);
        public string MessageWords => _messageWords ??= WordsOf(message);
        public string Bare => _bare ??= BareOf(text + "\n" + message).TrimStart(Marks);

        // No source line is said where none was given, by a step row before 3.0.47, by an ingest's note before 4.14.0 and by
        // Kronikol4J. Then the text decides.
        public bool MayBe(Side other) =>
            _failed == other._failed
            && (_file is null || other._file is null || string.Equals(_file, other._file, StringComparison.Ordinal))
            && (_line is null || other._line is null || _line == other._line);
    }

    private static string WordsOf(string? text) => text is null ? "" : Spaces().Replace(Drawable(text).Trim(), " ").ToUpperInvariant();

    /// <summary>
    /// A text without what one version or another loses of it on its way into a note and back: the spaces it is broken at; a <c>~</c>, which escapes
    /// what follows it where the text was not escaped; the tags that style a text or a line of it; and, of a token cut between an escape and its
    /// character, the break's mark, which it gains. A code point it names is the character it names, as it was read where it was not escaped. Nothing
    /// else may differ: a sign alone can be all that tells two failures apart.
    /// </summary>
    private static string BareOf(string text) =>
        Lost().Replace(Drawable(text), lost => lost.Groups[1] is { Success: true } named && int.Parse(named.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) is var code
                                               && code is not (0x200B or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF)) ? char.ConvertFromUtf32(code) : "").ToUpperInvariant();

    [GeneratedRegex(@"\s|~|<U\+([0-9A-Fa-f]{4,6})>|</?(?:b|i|u|color|size|font)\b[^>]*>")]
    private static partial Regex Lost();

    /// <summary>
    /// A text with what XML cannot hold as the diagram has it, where a control character in a compared value is its picture, and what only names one as
    /// well. Both sides go through it, as the diagram has the name as its author wrote it, or the picture where a release before 5.17.0 drew it.
    /// </summary>
    private static string Drawable(string text) => PlantUmlCreator.ReplaceXmlInvalidCharacters(text);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>The comment <see cref="Track"/> writes under an assertion's note: its file and line, drawn nowhere.</summary>
    [GeneratedRegex(@"^'__\^\*__:(.+):L(\d+)\s*$")]
    private static partial Regex SourceComment();
}
