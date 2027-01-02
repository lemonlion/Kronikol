using Kronikol.PlantUml;

namespace Kronikol.Tests.PlantUml;

/// <summary>
/// NOTE_COPY_FIDELITY_PLAN M1. A break Kronikol writes into a note body is a display decision, and
/// every path that hands note text back to a reader — Copy box text, Open box text in new tab, Copy
/// all caller request payloads — reads those source lines. Without a marker they are
/// indistinguishable from a newline the payload really had, so a token cut mid-way comes back
/// corrupted. These facts pin the marker onto every site that inserts one.
/// </summary>
public class NoteCopyFidelityTests
{
    private const string Join = DiagramWidth.JoinMarker;
    private const string JoinSpace = DiagramWidth.JoinSpaceMarker;

    private const string Jwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9."
        + "eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkFkYSBMb3ZlbGFjZSIsImlhdCI6MTUxNjIzOTAyMiwicm9sZXMiOlsiYWRtaW4iXX0"
        + ".SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";

    // ── The marker itself ──────────────────────────────────────────────────

    [Fact]
    public void The_join_markers_are_the_escape_form_so_a_payloads_own_text_can_never_be_mistaken_for_one()
    {
        // EscapeCreoleMarkup writes the '<' of a captured code point as its own code point and a zero-width
        // space (DIAGRAM_COLOURS_PLAN §12.5: the `~<U+200B>` it wrote before was decoded by both engines), so a
        // payload literally containing "<U+200B>" reaches the source as "<U+003C><U+200B>U+200B>". The width
        // bound never ends a line in an escape's zero-width space, so a marker at a line's end is provably
        // Kronikol's own. A literal U+200B character would be indistinguishable from one in the captured bytes.
        Assert.Equal("<U+200B>", Join);
        Assert.Equal("<U+200B><U+200B>", JoinSpace);
        Assert.StartsWith(Join, JoinSpace);
        Assert.Equal("<U+003C><U+200B>U+200B>", PlantUmlCreator.EscapeCreoleMarkup("<U+200B>"));
    }

    // ── Site 1 & 2: WrapUnbreakableRuns (payload notes, user-action notes) ──

    [Fact]
    public void A_token_cut_mid_way_carries_the_no_space_marker()
    {
        var wrapped = PlantUmlCreator.WrapUnbreakableRuns(Jwt);
        var lines = wrapped.Split('\n');

        Assert.True(lines.Length > 1, "the fixture must actually wrap");
        Assert.All(lines[..^1], l => Assert.EndsWith(Join, l));
        Assert.DoesNotContain(JoinSpace, wrapped);
        Assert.Equal(Jwt, DiagramWidth.RejoinMarkedLines(wrapped));
    }

    [Fact]
    public void A_payload_that_never_wraps_is_byte_identical_to_before()
    {
        // What keeps every ordinary report unchanged: no wrap, no marker, same reference.
        const string sql = "SELECT o.id, o.placed_at FROM orders AS o WHERE o.status = 'PENDING'";
        Assert.Same(sql, PlantUmlCreator.WrapUnbreakableRuns(sql));
    }

    [Fact]
    public void A_real_newline_in_the_payload_is_left_unmarked_and_survives_the_rejoin()
    {
        var json = "{\n  \"token\": \"" + Jwt + "\",\n  \"expiresIn\": 3600\n}";
        var wrapped = PlantUmlCreator.WrapUnbreakableRuns(json);

        Assert.NotEqual(json, wrapped);
        Assert.Equal(json, DiagramWidth.RejoinMarkedLines(wrapped));
    }

    // ── Site 6: WrapBlockNoteBody (assertion notes) ─────────────────────────

    [Fact]
    public void An_assertion_note_broken_between_words_carries_the_space_marker()
    {
        var message = "Expected the audit header " + string.Join(" ", Enumerable.Range(0, 24)
            .Select(i => $"field{i:00}")) + " to be present";

        var wrapped = DiagramWidth.WrapBlockNoteBody(message);

        Assert.True(wrapped.Contains('\n'), "the fixture must actually wrap");
        Assert.Contains(JoinSpace, wrapped);
        Assert.Equal(message, DiagramWidth.RejoinMarkedLines(wrapped));
    }

    [Fact]
    public void An_assertion_note_that_hard_cuts_a_token_carries_the_no_space_marker()
    {
        var wrapped = DiagramWidth.WrapBlockNoteBody("Expected: " + Jwt);

        Assert.Contains(Join, wrapped);
        Assert.Equal("Expected: " + Jwt, DiagramWidth.RejoinMarkedLines(wrapped));
    }

    [Fact]
    public void A_long_padded_line_keeps_its_runs_of_spaces()
    {
        // The monospace note control exists so padded columns line up. Atoms used to split with
        // RemoveEmptyEntries, which collapsed every run of spaces to one BEFORE any break was
        // inserted — a loss no rejoin can undo, and one that silently defeated that control.
        var padded = "id      name                 status\n"
            + "1       " + new string('x', 60) + "       ACTIVE   " + new string('y', 60);

        var wrapped = DiagramWidth.WrapBlockNoteBody(padded);

        Assert.Equal(padded, DiagramWidth.RejoinMarkedLines(wrapped));
    }

    [Fact]
    public void Multi_line_assertion_messages_keep_their_own_line_breaks()
    {
        const string body = "✗ Expected the response to contain the audit header\nActual:   <missing>";
        var wrapped = DiagramWidth.WrapBlockNoteBody(body);

        Assert.Equal(body, wrapped);
        Assert.Equal(body, DiagramWidth.RejoinMarkedLines(wrapped));
    }

    /// <summary>
    /// An assertion's label and its message are captured text: each line is broken as it was captured and escaped after that. Escaped first, a token
    /// that holds one character of markup was never broken, as the wrap cuts no word with a tag in it, and a cut between an escape's tilde and its
    /// character read back as text (#206).
    /// </summary>
    [Theory]
    [InlineData("a url with a tilde")]
    [InlineData("minified JSON with references")]
    [InlineData("minified JSON with arrays")]
    [InlineData("XML")]
    [InlineData("a path")]
    [InlineData("pairs")]
    [InlineData("emoji")]
    public void A_captured_line_is_broken_to_the_width_whatever_it_holds(string what)
    {
        var token = what switch
        {
            "a url with a tilde" => "https://files.example.com/~ann/" + string.Join("/", Enumerable.Range(0, 70).Select(i => $"part{i:000}")),
            "minified JSON with references" => "{" + string.Join(",", Enumerable.Range(0, 60).Select(i => $"\"name{i}\":\"O&#39;Brien\"")) + "}",
            "minified JSON with arrays" => "[" + string.Join(",", Enumerable.Range(0, 60).Select(i => $"{{\"id\":{i},\"tags\":[[1,2],[3]]}}")) + "]",
            "XML" => "<orders>" + string.Concat(Enumerable.Range(0, 60).Select(i => $"<order><id>{i}</id></order>")) + "</orders>",
            "a path" => @"C:\temp\" + string.Join("\\", Enumerable.Range(0, 60).Select(i => $"folder{i:00}")) + "\\",
            "pairs" => string.Concat(Enumerable.Repeat("a__b//c**d\"\"e[[f]]g~h", 30)),
            _ => string.Concat(Enumerable.Repeat("\U0001F4A5", 300)),
        };
        foreach (var text in new[] { token, "Expected **it** to be <b>x</b>, but found " + token + " __here__", token + "\nand\n" + token })
        {
            var wrapped = DiagramWidth.WrapCapturedNoteText("✗ ", text);

            Assert.All(wrapped.Split('\n'), line => Assert.True(NoteSourceText.Decode(line).Length <= DiagramWidth.MaxNoteTextLineChars, line));
            Assert.Equal("✗ " + text, NoteSourceText.Decode(wrapped));
        }
    }

    /// <summary>
    /// Text that keeps its author's markup is cut short of an escape of theirs, whose <c>~</c> says what the character after it is. The marker after
    /// one was text, so the line never joined again.
    /// </summary>
    [Theory]
    [InlineData("~_rest")]
    [InlineData("~~~_rest")]
    [InlineData("~~rest")]
    [InlineData("rest~_")]
    public void An_authors_escape_is_not_cut_in_two(string tail)
    {
        // So many characters before it that the last of its tildes falls on the line's last place.
        var before = DiagramWidth.MaxNoteTextLineChars - tail.TakeWhile(c => c == '~').Count();
        var text = new string('a', before) + tail;

        var lines = DiagramWidth.WrapBlockNoteBody(text).Split('\n');

        Assert.Equal(text[..before] + Join, lines[0]);
        Assert.Equal(text, DiagramWidth.RejoinMarkedLines(string.Join("\n", lines)));
        // A line of nothing else is still broken to the width.
        Assert.All(DiagramWidth.WrapBlockNoteBody(new string('~', 400)).Split('\n'), line => Assert.InRange(NoteSourceText.Decode(line).Length, 30, DiagramWidth.MaxNoteTextLineChars + Join.Length));
    }

    [Theory]
    [InlineData("== \"Processed\")")]
    [InlineData("* 4 is twelve")]
    [InlineData("# 4 of them")]
    [InlineData("| a | b |")]
    [InlineData("..x..")]
    [InlineData("' quoted")]
    public void A_line_the_wrap_starts_is_text_and_not_what_creole_reads_there(string tail)
    {
        // The engine drew the rest of the assertion large and bold, without its ==. The author's own line starts stay as they were: a heading is theirs.
        var head = string.Join(" ", Enumerable.Repeat("word", 21)) + " xxxxx";
        Assert.Equal(DiagramWidth.MaxNoteTextLineChars, head.Length);

        var captured = DiagramWidth.WrapCapturedNoteText("", head + " " + tail).Split('\n');
        var authored = DiagramWidth.WrapBlockNoteBody("= mine\n" + head + " " + tail).Split('\n');

        Assert.Equal(PlantUmlCreator.EscapeContinuationStart(tail), captured[1]);
        Assert.NotEqual(tail, captured[1]);
        Assert.Equal(["= mine", captured[0], captured[1]], authored);
        Assert.Equal(head + " " + tail, NoteSourceText.Decode(string.Join("\n", captured)));
    }

    /// <summary>Bold an author opens a wrapped line with is theirs and is no bullet, which a <c>**</c> that nothing closes is (measured on the page's engine).</summary>
    [Theory]
    [InlineData("**quite empty**", "**quite empty**")]
    [InlineData("**quite** empty", "**quite** empty")]
    [InlineData("**quite empty", "~**quite empty")]
    [InlineData("** quite empty**", "~** quite empty**")]
    public void Bold_that_opens_a_line_the_wrap_starts_is_the_authors(string tail, string drawn)
    {
        var head = string.Join(" ", Enumerable.Repeat("word", 21)) + " xxxxx";

        Assert.Equal(drawn, DiagramWidth.WrapBlockNoteBody(head + " " + tail).Split('\n')[1]);
        Assert.EndsWith(@"\n" + drawn, StepBarPlantUml.Build(head + " " + tail));
    }

    [Fact]
    public void A_font_tag_of_the_texts_own_is_read_back_and_a_form_bodys_divider_is_not()
    {
        // The divider is Kronikol's, and a captured tag is escaped: the tag went with the divider's, and its tilde stayed.
        const string html = "<p><font color=\"red\">late</font></p>";

        Assert.Equal(html, NoteSourceText.Decode(PlantUmlCreator.EscapeCreoleMarkup(html)));
        Assert.Equal("a=1&\nb=2", NoteSourceText.Decode("a=1<font color=\"lightgray\">&\nb=2"));
    }

    // ── Sites 3, 4, 5: the 80-character chunkers ───────────────────────────

    [Fact]
    public void A_chunked_full_path_rejoins_to_the_original_url()
    {
        var url = "/api/v2/tenants/7f3a9c21-4b8e-4d55-9a10-c6e2f8b13d47/orders?" + string.Join("&",
            Enumerable.Range(0, 12).Select(i => $"include{i:00}=lineItems.product.category"));

        var note = PlantUmlCreator.AppendFullPathToNote("", url);

        Assert.Contains(Join, note);
        var payload = DiagramWidth.RejoinMarkedLines(note).Split('\n')[^1];
        Assert.Equal(url, payload);
    }

    [Fact]
    public void A_chunked_form_field_rejoins_but_the_field_divider_does_not()
    {
        // The `&` divider is a deliberate, visible decomposition of the captured body into fields;
        // the 80-character chunking inside one value is the arbitrary break that corrupts. Only the
        // second is marked.
        var value = new string('v', 200);
        var formatted = PlantUmlCreator.FormatFormUrlEncodedContent($"alpha={value}&beta=2");

        Assert.Contains(Join, formatted);
        var rejoined = DiagramWidth.RejoinMarkedLines(formatted);
        Assert.Contains($"alpha={value}", rejoined);
        Assert.True(rejoined.Contains('\n'), "the field divider stays a real line break");
    }

    [Fact]
    public void A_chunked_header_value_rejoins_to_the_original_value()
    {
        var value = "Bearer " + Jwt;
        var lines = PlantUmlCreator.BatchGray(value).ToArray();

        Assert.True(lines.Length > 1, "the fixture must actually chunk");
        Assert.All(lines[..^1], l => Assert.EndsWith(Join, l));

        // A consumer strips the per-line header tag first, then rejoins - which is why the rejoin needs
        // no knowledge of it.
        Assert.All(lines, l => Assert.StartsWith(NotePalette.HeaderTag, l));
        var stripped = lines.Select(l => l[NotePalette.HeaderTag.Length..]);
        Assert.Equal(value, DiagramWidth.RejoinMarkedLines(string.Join("\n", stripped)));
    }

    // ── The rejoin itself ──────────────────────────────────────────────────

    [Theory]
    [InlineData("plain text", "plain text")]
    [InlineData("a\nb", "a\nb")]
    [InlineData("ab<U+200B>\ncd", "abcd")]
    [InlineData("ab<U+200B><U+200B>\ncd", "ab cd")]
    [InlineData("ab<U+200B>\ncd<U+200B>\nef", "abcdef")]
    [InlineData("a~<U+200B>\nb", "a~<U+200B>\nb")]
    // No marker, nothing to undo: the bytes are returned as they came, CRLF included.
    [InlineData("ab\r\ncd", "ab\r\ncd")]
    [InlineData("ab<U+200B>\r\ncd", "abcd")]
    [InlineData("ab<U+200B>\r\ncd\r\nef", "abcd\nef")]
    public void RejoinMarkedLines_undoes_exactly_the_marked_breaks(string marked, string expected)
    {
        Assert.Equal(expected, DiagramWidth.RejoinMarkedLines(marked));
    }
}
