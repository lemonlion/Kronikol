using System.Text;

namespace Kronikol.PlantUml;

/// <summary>
/// The one width budget every generated diagram holds to, and the wrapper that enforces it.
/// <para>
/// PlantUML's default <c>PLANTUML_LIMIT_SIZE</c> is 4096 pixels. A diagram wider than that is not
/// rejected — it is <b>cropped</b>, silently, keeping the top-left corner and discarding the rest,
/// with no error in the output and nothing in the log. Measured 2026-09-11, the limit is
/// <b>raster-only</b>: the same source drew SVG at 24 185 px uncropped and PNG at exactly 4 096. So
/// the crop bites <see cref="PlantUmlImageFormat.Png"/> rendering and a source a reader copies out of
/// the report and pastes into plantuml.com — never the in-report browser render, whose engine runs at
/// <c>maxSvgSize: 98304</c>.
/// </para>
/// <para>
/// The budget is nonetheless enforced for every renderer, because a crop is not the only cost of an
/// over-wide diagram: <c>.plantuml-browser svg { max-width: 100% }</c> scales a diagram that overflows
/// its container <em>down</em> rather than scrolling it, so past the container width more pixels mean
/// smaller text. A diagram that wants five thousand pixels is already unreadable in the report.
/// </para>
/// <para>
/// <c>skinparam wrapWidth</c> is no substitute. It does not reach message labels, group labels,
/// participant boxes, titles or activity diagrams at all in real Java PlantUML, and where it does
/// apply it only breaks at whitespace — and the text that gets long (locator chains, connection
/// strings, tokens, fully-qualified type names, minified payloads) frequently has none. The line
/// breaks therefore have to be in the source.
/// </para>
/// </summary>
internal static class DiagramWidth
{
    /// <summary>
    /// PlantUML's default <c>PLANTUML_LIMIT_SIZE</c> — the width every generated diagram stays under.
    /// </summary>
    internal const int PlantUmlLimitSize = 4096;

    /// <summary>
    /// The default <c>skinparam wrapWidth</c>, in pixels — how wide a note body or (on the JS build)
    /// an arrow label is drawn before the engine breaks it. It only ever breaks at whitespace, so it
    /// is a complement to the character budgets above, never a replacement for them.
    /// </summary>
    internal const int DefaultWrapWidthPx = 800;

    /// <summary>
    /// Narrowest <c>DiagramNoteWrapWidth</c> the generator accepts.
    /// <para>
    /// <c>PlantUmlCreator.MaxNoteChunkChars</c> is 80 because eighty characters is about 720 pixels at
    /// the note font size, which keeps a form-url-encoded chunk on one drawn line — if the engine has
    /// to break one it breaks it mid-line, and can cut one of Kronikol's own inline colour tags in
    /// half. Flooring the option at the width that arithmetic already assumes keeps that relationship
    /// true without making the chunk size (and therefore every form body's bytes) depend on it.
    /// </para>
    /// </summary>
    internal const int MinNoteWrapWidthPx = 720;

    /// <summary>
    /// Widest <c>DiagramNoteWrapWidth</c> the generator accepts: past
    /// <see cref="PlantUmlLimitSize"/> a note alone can crop a raster render.
    /// </summary>
    internal const int MaxNoteWrapWidthPx = PlantUmlLimitSize;

    /// <summary>Validates a configured note wrap width, naming the supported range when it is out of it.</summary>
    internal static int ValidateNoteWrapWidth(int wrapWidth) =>
        wrapWidth >= MinNoteWrapWidthPx && wrapWidth <= MaxNoteWrapWidthPx
            ? wrapWidth
            : throw new ArgumentOutOfRangeException(nameof(wrapWidth), wrapWidth,
                $"DiagramNoteWrapWidth must be between {MinNoteWrapWidthPx} and {MaxNoteWrapWidthPx} pixels. "
                + $"{MinNoteWrapWidthPx} is the width a form-url-encoded note chunk needs to stay on one drawn line; "
                + $"{MaxNoteWrapWidthPx} is PlantUML's own PLANTUML_LIMIT_SIZE, past which a rasterised diagram is cropped.");

    /// <summary>
    /// Longest display line a message/arrow label, an activity node label or a diagram title is drawn
    /// on. Roughly 600 pixels at the label font size — wide enough that ordinary labels are untouched
    /// and keep their exact bytes, and narrow enough that text at the 2 000-character statement cap
    /// draws as a block of about twenty short lines rather than one very long one.
    /// </summary>
    internal const int MaxLabelLineChars = 100;

    /// <summary>
    /// Longest display line a participant's name is drawn on. Sequence participant boxes never wrap —
    /// not at whitespace, not at <c>wrapWidth</c> — so this is the only bound they have. 80 is well
    /// past any real service name, so no existing diagram changes.
    /// </summary>
    internal const int MaxNameLineChars = 80;

    /// <summary>
    /// Longest display line the text of an injected marker note (a step-delimiter bar, an assertion
    /// note) is drawn on. Notes <em>do</em> honour <c>wrapWidth</c>, but only at whitespace, so this
    /// bounds the case that has none.
    /// </summary>
    internal const int MaxNoteTextLineChars = 110;

    /// <summary>
    /// Longest a single creole table cell is drawn before it is elided. Creole table cells are the one
    /// construct that never wraps <b>even at spaces</b>, so a cell cannot be broken — only shortened.
    /// </summary>
    internal const int MaxTableCellChars = 60;

    /// <summary>
    /// Characters that mean a word is creole markup — a link, a tag, an escape — and must never be cut
    /// part-way: half of <c>[[#anchor</c> is literal text, half of <c>&lt;size:10&gt;</c> is a broken
    /// tag, and a stranded <c>\</c> would eat the <c>n</c> of the break that follows it.
    /// </summary>
    private static readonly char[] UnsplittableMarkup = ['[', ']', '<', '>', '\\'];

    /// <summary>The escape PlantUML reads as a display-line break inside a label or a one-line note.</summary>
    internal const string EscapedBreak = @"\n";

    /// <summary>
    /// Ends a note-body line that Kronikol broke and whose next line continues it with <b>nothing</b>
    /// between — a token cut mid-way.
    /// <para>
    /// A break written into a note body is a display decision, but every path that hands note text
    /// back to a reader (Copy box text, Open box text in new tab, Copy all caller request payloads)
    /// reads those source lines. Without a marker they cannot be told from a newline the payload
    /// really had, so a copied token comes back in two pieces and does not parse.
    /// </para>
    /// <para>
    /// The <b>escape</b> form is deliberate, not a literal <c>U+200B</c>. <c>EscapeCreoleMarkup</c>
    /// escapes <c>&lt;</c>, so a payload that literally contains the text <c>&lt;U+200B&gt;</c>
    /// reaches the source as <c>~&lt;U+200B&gt;</c> — an <b>unescaped</b> marker is therefore provably
    /// Kronikol's own, the same argument the YAML view's reconstructor makes about focus-emphasis
    /// tags. A literal character would be indistinguishable from one in the captured bytes. Measured
    /// on real PlantUML, both forms resolve to the same zero-width space and a marked note draws at
    /// exactly the size of an unmarked one (668x145 either way), so the marker is free.
    /// </para>
    /// </summary>
    internal const string JoinMarker = "<U+200B>";

    /// <summary>
    /// Ends a note-body line whose next line continues it with <b>one space</b> between — a break
    /// taken at a word boundary, where the wrapper consumed the space that was there.
    /// <see cref="WrapOneLine"/> is the only wrapper that takes breaks of both kinds, and a rejoin
    /// that cannot tell them apart reassembles one of them wrong.
    /// </summary>
    internal const string JoinSpaceMarker = JoinMarker + JoinMarker;

    /// <summary>
    /// Undoes exactly the breaks Kronikol marked, leaving every newline the payload really had.
    /// <para>
    /// The reference implementation. <c>collapsible-notes-script.js</c> mirrors it for the browser
    /// and the two must agree, so keep the rules here and there in step: longest marker first, an
    /// escaped marker (<c>~</c> in front) is the payload's own text and is never a break, and CRLF is
    /// normalised so a line split on <c>\n</c> is not left with a <c>\r</c> between its text and the
    /// marker. A payload's own <c>&lt;U+200B&gt;</c> is written <c>&lt;U+003C&gt;&lt;U+200B&gt;U+200B&gt;</c> since
    /// DIAGRAM_COLOURS_PLAN §12.5 (<c>~&lt;U+200B&gt;</c> before, still read here), and the width bound never ends a
    /// line in an escape's zero-width space, so a marker at a line's end is Kronikol's own.
    /// </para>
    /// <para>
    /// Run this <b>before</b> reversing the creole escaping, never after: unescaping turns a payload's
    /// escaped <c>&lt;U+200B&gt;</c> text into a bare marker and the distinction this whole mechanism rests on
    /// is gone.
    /// </para>
    /// </summary>
    internal static string RejoinMarkedLines(string text)
    {
        if (text.IndexOf(JoinMarker, StringComparison.Ordinal) < 0) return text;

        var lines = LiftEmphasisOverJoins(text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));
        var sb = new StringBuilder(text.Length);

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var last = i == lines.Length - 1;

            if (!last && EndsWithOwnMarker(line, JoinSpaceMarker))
                sb.Append(line, 0, line.Length - JoinSpaceMarker.Length).Append(' ');
            else if (!last && EndsWithOwnMarker(line, JoinMarker))
                sb.Append(line, 0, line.Length - JoinMarker.Length);
            else
                sb.Append(line).Append(last ? "" : "\n");
        }

        return sb.ToString();
    }

    /// <summary>
    /// A run cut under Kronikol's emphasis (FocusFields with LF line ends, a failed answer's reason ink) wraps each piece
    /// whole, so a piece's marker sits inside its closing tags and the next piece opens the same tags again. Those tags come
    /// off, which leaves one pair around the joined line, as <c>collapsible-notes-script.js</c>'s <c>liftEmphasisOverJoins</c>
    /// does before the copies join a note's lines.
    /// </summary>
    private static string[] LiftEmphasisOverJoins(string[] lines)
    {
        for (var i = 0; i < lines.Length - 1; i++)
        {
            var closed = EmphasisClosedAfterMarker.Match(lines[i]);
            if (!closed.Success || !EndsWithOwnMarker(closed.Groups[1].Value, JoinMarker)) continue;
            var opened = EmphasisOpened.Match(lines[i + 1]);
            if (!opened.Success || !EmphasisNames(opened.Value).SequenceEqual(EmphasisNames(closed.Groups[2].Value).Reverse())) continue;
            lines[i] = closed.Groups[1].Value;
            lines[i + 1] = lines[i + 1][opened.Length..];
        }
        return lines;
    }

    private static readonly System.Text.RegularExpressions.Regex EmphasisClosedAfterMarker =
        new(@"^(.*?)((?:</(?:b|i|u|color|size)>)+)$", System.Text.RegularExpressions.RegexOptions.Singleline);

    private static readonly System.Text.RegularExpressions.Regex EmphasisOpened = new(@"^(?:<(?:b|i|u|color:[^>]+|size:\d+)>)+");

    private static readonly System.Text.RegularExpressions.Regex EmphasisName = new(@"</?(?:b|i|u|color|size)\b");

    private static IEnumerable<string> EmphasisNames(string tags) =>
        EmphasisName.Matches(tags).Select(m => m.Value.TrimStart('<', '/'));

    /// <summary>
    /// Whether <paramref name="line"/> ends with a marker Kronikol wrote, as opposed to one the
    /// payload happens to contain — which the escaper would have left a <c>~</c> in front of.
    /// </summary>
    private static bool EndsWithOwnMarker(string line, string marker) =>
        line.EndsWith(marker, StringComparison.Ordinal)
        && !(line.Length > marker.Length && line[line.Length - marker.Length - 1] == '~');

    /// <summary>
    /// Breaks <paramref name="text"/> onto display lines of at most <paramref name="budget"/>
    /// characters, and returns it <b>unchanged</b> when every line already fits — which is nearly
    /// always, and is what keeps ordinary diagrams byte-identical.
    /// <para>
    /// The text's existing breaks are structure, so each display line is wrapped independently and the
    /// breaks between them are preserved exactly. <paramref name="lineBreak"/> is <c>\n</c>-the-escape
    /// for labels and one-line notes, and a real newline for note bodies.
    /// </para>
    /// </summary>
    internal static string Wrap(string text, int budget, string lineBreak = EscapedBreak)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= budget)
            return text;

        var lines = text.Split(lineBreak);
        var wrapped = new List<string>(lines.Length);
        var changed = false;

        foreach (var line in lines)
        {
            var before = wrapped.Count;
            WrapOneLine(line, budget, wrapped);
            changed |= wrapped.Count - before != 1 || wrapped[before] != line;
        }

        return changed ? string.Join(lineBreak, wrapped) : text;
    }

    /// <summary>
    /// The body of a <c>note … end note</c> block, bounded to <see cref="MaxNoteTextLineChars"/>.
    /// <para>
    /// A block note's display lines are its <b>source</b> lines: measured on real PlantUML, a
    /// <c>\n</c> escape inside one draws as the two literal characters and breaks nothing (660 z's on
    /// one line drew 4 341 px; the same text carrying five <c>\n</c> escapes drew 4 395 px — wider, not
    /// narrower — and only real newlines brought it to 766). The single-line
    /// <c>hnote across &lt;&lt;stepBody&gt;&gt;: …</c> form is the opposite way round, which is why the
    /// two callers wrap with different break characters.
    /// </para>
    /// <para>
    /// A body line reading <c>end note</c> would close the note early, truncating the diagram and
    /// desynchronising the report's assertion-strip regex. Each finished line, the ones the wrap starts
    /// included, has its start escaped the way a payload's is (<see cref="PlantUmlCreator.EscapePreprocessorLine"/>):
    /// the terminator in any spelling, a comment, a directive, a diagram marker, a trailing backslash. Until
    /// 3.30.1 only an exact <c>end note</c> or <c>endnote</c> was, with a zero-width space, and a wrapped line
    /// that opened with a quote was dropped as a comment.
    /// </para>
    /// </summary>
    internal static string WrapBlockNoteBody(string text)
    {
        // Assertion text quoting an OpenIconic icon, an emoji or a sprite would make the engine load a
        // bundle it cannot, or drop the text (PlantUmlCreator.EscapeLoaderMarkup). Escaped before the
        // wrap, which never cuts a word holding a `<`.
        var lines = PlantUmlCreator.EscapeLoaderMarkup(text).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var wrapped = new List<string>(lines.Length);

        foreach (var line in lines)
        {
            // markJoins: an assertion note IS copied back out, unlike a label or a step bar, so its
            // breaks have to be reversible. The pieces come back already carrying their markers.
            var pieces = WrapLines(line, MaxNoteTextLineChars, markJoins: true);
            // A line the wrap starts is the middle of somebody's sentence, so what creole reads at a line's start is text there as well: an
            // assertion on `(m.Status == "Open")` lost its `==` and had the rest drawn as a heading (#206). The author's own line starts are theirs.
            for (var i = 0; i < pieces.Count; i++)
                wrapped.Add(PlantUmlCreator.EscapePreprocessorLine(i == 0 ? pieces[i] : PlantUmlCreator.EscapeAuthoredContinuationStart(pieces[i])));
        }

        return string.Join("\n", wrapped);
    }

    /// <summary>
    /// Captured text as the body of a block note, after a <paramref name="prefix"/> that is Kronikol's own: an assertion's label, and the message it
    /// failed with. <see cref="WrapBlockNoteBody"/>'s text holds markup its author wrote; this holds none, and is drawn as it was captured.
    /// <para>
    /// Each line is broken first and its pieces are escaped after that. The other way round, a token with one character of markup in it was never
    /// broken, because the wrap cuts no word that holds a tag: a URL with a <c>~</c>, 710 px wide, drew 3 584. And a cut that fell between an
    /// escape's <c>~</c> and its character left the break in the text that is read back (#206).
    /// </para>
    /// </summary>
    internal static string WrapCapturedNoteText(string prefix, string text)
    {
        // The loader's escapes come after creole's, which leaves the breaks a one-line statement ends at: a reader of the note's lines would take
        // them for line ends.
        static string Escaped(string piece) => PlantUmlCreator.EscapeLoaderMarkup(PlantUmlCreator.EscapeCreoleMarkup(piece));

        var wrapped = new List<string>();
        foreach (var line in (prefix + text).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            WrapOneLine(line, MaxNoteTextLineChars, wrapped, markJoins: true, escape: piece =>
                wrapped.Count == 0 && piece.StartsWith(prefix, StringComparison.Ordinal) ? prefix + Escaped(piece[prefix.Length..]) : Escaped(piece));
        return string.Join("\n", wrapped);
    }

    /// <summary>
    /// <paramref name="line"/> broken into display lines of at most <paramref name="budget"/>
    /// characters, as a list. Use this rather than <see cref="Wrap"/> wherever each resulting line has
    /// to be escaped separately afterwards — the step bar's escaping puts a zero-width space after
    /// every backslash, which would neutralise a <c>\n</c> the wrapper had already woven in.
    /// </summary>
    internal static List<string> WrapLines(string line, int budget, bool markJoins = false)
    {
        var into = new List<string>(1);
        WrapOneLine(line, budget, into, markJoins);
        return into;
    }

    /// <summary>
    /// The per-cell character budget for a creole table row of <paramref name="cellCount"/> cells. A
    /// row never wraps and is the sum of its cells, so bounding one cell is not enough: the row's
    /// budget is shared out, with a floor so that a very wide table still shows something in every
    /// column.
    /// </summary>
    internal static int TableCellBudget(int cellCount) =>
        cellCount <= 1 ? MaxTableCellChars : Math.Max(MinTableCellChars, MaxTableRowChars / cellCount);

    /// <summary>Longest a whole creole table row is drawn before its cells start being elided.</summary>
    internal const int MaxTableRowChars = 380;

    /// <summary>The floor <see cref="TableCellBudget"/> never elides below, however many columns there are.</summary>
    internal const int MinTableCellChars = 24;

    /// <summary>
    /// One creole table cell, shortened to <see cref="MaxTableCellChars"/> with a trailing ellipsis
    /// when it is longer. A cell is the one place a break is impossible — a newline inside a row tears
    /// the table apart — so eliding is the only way to bound it, and a row is the sum of its cells.
    /// </summary>
    internal static string ElideCell(string cell, int budget = MaxTableCellChars) =>
        cell.Length <= budget ? cell : cell[..(budget - 1)] + "…";

    /// <summary>
    /// Appends <paramref name="line"/> to <paramref name="into"/>, broken between its atoms. With <paramref name="escape"/> the line is captured text,
    /// which holds no markup and so can be cut in any word, and each piece goes through it before its marker is added.
    /// </summary>
    private static void WrapOneLine(string line, int budget, List<string> into, bool markJoins = false, Func<string, string>? escape = null)
    {
        string Written(string piece) => escape is null ? piece : escape(piece);

        if (line.Length <= budget)
        {
            into.Add(Written(line));
            return;
        }

        var spaceJoin = markJoins ? JoinSpaceMarker : "";
        var hardJoin = markJoins ? JoinMarker : "";
        var current = new StringBuilder();
        // Whether an atom has been written to the line being built. NOT `current.Length > 0`: an atom
        // may be the empty string (a run of spaces yields one per extra space), and an empty first
        // atom means the line began with a space that has to be kept.
        var started = false;

        foreach (var atom in Atoms(line, budget))
        {
            // A break between atoms consumes the space that separated them, so it is the space-marked
            // kind; a cut inside a word is not. A rejoin that cannot tell them apart puts a space
            // inside a token or loses one between words.
            if (started && current.Length + 1 + atom.Length > budget)
            {
                into.Add(Written(current.ToString()) + spaceJoin);
                current.Clear();
                started = false;
            }

            if (atom.Length <= budget || (escape is null && !CanSplit(atom)))
            {
                if (started) current.Append(' ');
                current.Append(atom);
                started = true;
                continue;
            }

            // A word no line could hold and no space in it to break at. Cutting it is the only way to
            // bound the width, and it is safe precisely because CanSplit ruled out markup. The pieces
            // are whole lines rather than words, so no space is introduced into the middle of a word. The
            // line before it has been written, as nothing fits beside a word like this.
            for (var at = 0; at < atom.Length;)
            {
                var length = Math.Min(budget, atom.Length - at);
                if (at + length < atom.Length)
                    length -= HeldBack(atom, at, at + length, isCaptured: escape is not null, isJoined: markJoins);
                var piece = atom.Substring(at, length);
                at += length;
                if (at < atom.Length)
                    into.Add(Written(piece) + hardJoin);
                else
                    current.Append(piece); // the tail carries on, so the next atom can join it
            }
            started = true;
        }

        if (started)
            into.Add(Written(current.ToString()));
    }

    /// <summary>
    /// How many of the characters before <paramref name="end"/>, where a line that starts at <paramref name="start"/> is about to be cut, belong on the
    /// next one, as they mean something only with what follows them: the first half of a character written as two code units (an emoji, say), each
    /// half of which alone draws as U+FFFD; a captured <c>&lt;</c>, which is escaped by what follows it, and which a reader that joins the two lines
    /// again would take for the start of a code point or a tag; and, where a reader does join them, the <c>~</c> an author escapes the next character
    /// with, a run of them whole, as it joins no line that ends in one. A step's bar is never joined, and an earlier release's has to be known by its
    /// breaks (<see cref="StepBarPlantUml.DrawsStep"/>).
    /// </summary>
    private static int HeldBack(string word, int start, int end, bool isCaptured, bool isJoined)
    {
        if (end - start < 2)
            return 0;
        if (char.IsHighSurrogate(word[end - 1]))
            return 1;
        if (isCaptured)
            return word[end - 1] == '<' ? 1 : 0;
        if (!isJoined)
            return 0;

        var tildes = 0;
        while (tildes < end - start && word[end - 1 - tildes] == '~')
            tildes++;
        return tildes < end - start ? tildes : 0;
    }

    /// <summary>
    /// The units a line may be broken between, largest first: one per comma-separated item — a list of
    /// whole operations, columns or arguments is what makes a wrapped label readable — falling back to
    /// words inside an item too long to stand alone.
    /// </summary>
    private static IEnumerable<string> Atoms(string line, int budget)
    {
        foreach (var item in CommaSeparatedItems(line))
        {
            if (item.Length <= budget)
            {
                yield return item;
                continue;
            }

            // NOT RemoveEmptyEntries: a run of several spaces is the padding that makes a table or
            // an aligned column readable, and collapsing it here would lose it BEFORE any break was
            // inserted — a loss no rejoin can undo, and one that silently defeated the monospace note
            // control. An empty atom rejoins as the extra space it stands for.
            foreach (var word in item.Split(' '))
                yield return word;
        }
    }

    /// <summary>Splits on <c>", "</c>, keeping each comma with the item it terminates.</summary>
    private static IEnumerable<string> CommaSeparatedItems(string line)
    {
        var start = 0;
        for (var i = 0; i + 1 < line.Length; i++)
        {
            if (line[i] != ',' || line[i + 1] != ' ') continue;
            yield return line[start..(i + 1)];
            start = i + 2;
        }

        if (start < line.Length)
            yield return line[start..];
    }

    /// <summary>Whether a word can be cut mid-way — see <see cref="UnsplittableMarkup"/>.</summary>
    private static bool CanSplit(string word) => word.IndexOfAny(UnsplittableMarkup) < 0;
}
