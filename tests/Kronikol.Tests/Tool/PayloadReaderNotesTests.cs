using Kronikol.Query;

namespace Kronikol.Tests.Tool;

/// <summary>
/// <see cref="PayloadReader.Notes"/> splits a diagram into its note payloads — the escape hatch behind
/// <c>query note</c>. Two classification bugs hid here:
/// <list type="bullet">
/// <item>the one-line/block decision looked for <c>" : "</c> with spaces, but a step-delimiter bar's
/// colon is unspaced (<c>#black:&lt;color:white&gt;</c> — and the styled body form's <c>&gt;&gt;: </c>
/// likewise), so a bar flipped the reader into note mode and swallowed every line up to the next
/// <c>end note</c> — including real payload notes;</item>
/// <item>an event note opens with <c>note&lt;&lt;eventNote&gt;&gt; right</c> — no space after
/// <c>note</c> — which the <c>StartsWith("note ")</c> check missed entirely, so event payloads never
/// reached <c>query note</c> at all.</item>
/// </list>
/// </summary>
public class PayloadReaderNotesTests
{
    [Fact]
    public void A_step_bar_does_not_swallow_the_notes_that_follow_it()
    {
        var diagram = """
            @startuml
            participant "Api" as api
            hnote across <<stepDelimiter>> #black:<color:white>Given a basket
            api -> api: POST /charge
            note right
            {"amount": 100}
            end note
            @enduml
            """;

        var notes = PayloadReader.Notes(diagram);

        Assert.Single(notes);
        Assert.Equal("{\"amount\": 100}", notes[0].Text);
    }

    [Fact]
    public void The_styled_step_bar_is_skipped_the_same_way()
    {
        var diagram = """
            @startuml
            hnote across <<stepDelimiter>><<stepBody>>: Given muffins\n\n|= name |\n| Blueberry |\n
            note right
            {"ok": true}
            end note
            @enduml
            """;

        var notes = PayloadReader.Notes(diagram);

        Assert.Single(notes);
        Assert.Equal("{\"ok\": true}", notes[0].Text);
    }

    [Fact]
    public void An_event_note_payload_is_extracted()
    {
        var diagram = """
            @startuml
            note<<eventNote>> right
            {"event": "charge.requested"}
            end note
            @enduml
            """;

        var notes = PayloadReader.Notes(diagram);

        Assert.Single(notes);
        Assert.Equal("{\"event\": \"charge.requested\"}", notes[0].Text);
    }

    [Fact]
    public void One_line_notes_with_a_spaced_colon_still_extract_their_text()
    {
        var diagram = """
            @startuml
            hnote across #lightyellow : Row 3
            note over api : inline text
            @enduml
            """;

        var notes = PayloadReader.Notes(diagram);

        Assert.Equal(2, notes.Count);
        Assert.Equal("Row 3", notes[0].Text);
        Assert.Equal("inline text", notes[1].Text);
    }

    [Fact]
    public void Assertion_note_blocks_still_read_as_blocks()
    {
        var diagram = """
            @startuml
            hnote across <<assertionNote>> #00AA00
            ✓ The response is valid
            end note
            @enduml
            """;

        var notes = PayloadReader.Notes(diagram);

        Assert.Single(notes);
        Assert.Equal("✓ The response is valid", notes[0].Text);
    }

    /// <summary>
    /// <c>assertions</c> prints a note's address after reading the assertions' notes alone, and <c>note</c> reads it back among all of
    /// them: the number is the note's place among every one, whichever were asked for (#206).
    /// </summary>
    [Fact]
    public void A_note_has_one_number_whichever_notes_are_asked_for()
    {
        var diagram = """
            @startuml
            hnote across <<stepDelimiter>> #black:<color:white>Given a basket
            hnote across <<stepDelimiter>><<stepBody>>: And a bar with
            api -> api: POST /charge
            note<<requestNote>> right
            {"amount": 100, "note": "hnote across <<assertionNote>> #d4edda"}
            end note
            hnote across <<assertionNote>> #d4edda
            ✓ Amount should be 100
            end note
            '__^*__:OrderTests.cs:L12

            hnote across #lightyellow : Row 1
            note<<eventNote>> right
            'not a comment of a note above
            end note
            hnote across <<stepDelimiter>> #black:<color:white>Then it is charged

            '__^*__:OrderTests.cs:L99
            hnote across <<assertionNote>> #f8d7da
            ✗ Amount should be 99
            Expected 99, but found 100.
            end note
            @enduml
            """.ReplaceLineEndings("\n");

        foreach (var ending in new[] { "\n", "\r\n" })
        {
            var source = diagram.Replace("\n", ending);
            var all = PayloadReader.Notes(source);
            var every = PayloadReader.NoteBlocks(source, wanted: null, out _);
            var some = PayloadReader.NoteBlocks(source, opener => opener.Contains("<<assertionNote>>", StringComparison.Ordinal), out var bars);

            Assert.Equal(5, all.Count);
            Assert.Equal(Enumerable.Range(0, 5), all.Select(n => n.Index));
            Assert.Equal(all, every.Select(n => (n.Index, n.Text)));
            Assert.Equal([1, 4], some.Select(n => n.Index));
            Assert.Equal(some, every.Where(n => n.Index is 1 or 4));
            // Only on the line right under the note, and only under that note.
            Assert.Equal(["'__^*__:OrderTests.cs:L12", null], some.Select(n => n.Comment));
            Assert.Null(every[3].Comment);
            // How many of the steps' bars are above it, whichever notes are asked for.
            Assert.Equal([2, 2, 2, 2, 3], every.Select(n => n.Steps));
            Assert.Equal(3, bars);
        }
    }
}
