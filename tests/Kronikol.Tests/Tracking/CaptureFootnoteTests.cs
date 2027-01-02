using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Sql;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// The line a capture writes after a document it capped is read by three readers: the page's note formatter (C#), the
/// page's YAML view (JavaScript) and the query tool. One definition serves the C# readers; these hold the page's script
/// and the writers to it (the #168 audit).
/// </summary>
public class CaptureFootnoteTests
{
    [Fact]
    public void The_pages_script_reads_the_footnote_by_the_same_pattern()
    {
        // The YAML view takes the footnote off before it rebuilds the JSON; a pattern that drifted from the C# one would
        // offer the toggle on one note and refuse it on the next.
        var script = DiagramContextMenu.GetCollapsibleNotesScript();
        var match = Regex.Match(script, @"var capFootnoteRegex = /\^(?<body>.+?)\$/;");

        Assert.True(match.Success, "collapsible-notes-script.js no longer declares capFootnoteRegex");
        Assert.Equal(CaptureFootnote.Pattern[@"\r?\n".Length..], match.Groups["body"].Value);
    }

    [Fact]
    public void A_sql_rows_body_the_formatter_capped_is_split_at_its_footnote()
    {
        var rows = new List<object> { new Dictionary<string, object?> { ["total"] = 5 }, new Dictionary<string, object?> { ["total"] = 7 } };
        var body = SqlRowFormatter.Format(SqlResponseDetail.FullRows, maxRows: 2, totalRows: 5, rows, columnNames: null);

        var split = CaptureFootnote.Split(body);

        Assert.NotNull(split);
        Assert.Equal("... (3 more rows not shown)", split.Value.Footnote);
        using var document = JsonDocument.Parse(split.Value.Document);
        Assert.Equal(2, document.RootElement.GetArrayLength());
    }

    [Theory]
    [InlineData("3 rows\n... (1 more rows not shown)")]
    [InlineData("first line\nsecond line\n... (3 more)")]
    public void A_text_body_is_not_split_whatever_its_last_line(string body)
    {
        // The page reads a footnote only after a JSON document (an object or an array).
        Assert.Null(CaptureFootnote.Split(body));
    }

    [Theory]
    [InlineData("[{ \"a\" : 1 }]\n... (3 more documents not shown)", "... (3 more documents not shown)")]
    [InlineData("{ \"updates\" : [] }\n... (2 more)", "... (2 more)")]
    [InlineData("  [1]\r\n... (12 more rows not shown)\n", "... (12 more rows not shown)")]
    public void A_document_is_split_at_each_footnote_a_writer_uses(string body, string footnote)
    {
        Assert.Equal(footnote, CaptureFootnote.Split(body)?.Footnote);
    }

    // ─── A note that is text (#203) ───────────────────────────

    /// <summary>A Spanner request's note, and its streamed answer's, are text that ends in a line saying what was left out. A reader is warned of it, and reads the text as it is.</summary>
    [Theory]
    [InlineData("INSERT Orders\n{OrderId: 1}\n... (4990 more rows not shown)")]
    [InlineData("UPDATE T SET A = @a\n-- Parameters: a=1\nUPDATE T SET A = @a\n... (1 more statements' parameters not shown)")]
    [InlineData("Read table: Orders\ncolumns Id\nkey (1)\n... (2 more keys not shown)")]
    [InlineData("Read table: Orders\ncolumns Id\nkey (1)\n... (2 more keys not shown)\nlimit 50")]
    [InlineData("3 rows [Id]\r\n{Id: 1}\n... (2 more)")]
    // And one with a value, a list or a statement's parameters cut in it, whatever comes behind: two that differ past the cut read alike.
    [InlineData("INSERT Orders\n{OrderId: 1, Doc: xxxx... (700 chars), Status: new}")]
    [InlineData("SELECT @ids\n-- Parameters: ids=[1, 2, ... (398 more)], b=1")]
    [InlineData("INSERT INTO T VALUES (@p0)\n-- Parameters: p0=1, p1=2, ... (998 more)")]
    public void A_text_note_that_was_capped_says_so_and_stays_text(string note)
    {
        Assert.True(BodyCache.CappedAtCapture(note, "Spanner"));
        // Any other text is what was sent, whatever its last line looks like (the #168 audit).
        Assert.False(BodyCache.CappedAtCapture(note, "HTTP"));
        Assert.False(BodyCache.CappedAtCapture(note, null));
        Assert.Null(CaptureFootnote.Split(note));
        Assert.Null(BodyCache.ParseJson(note));
    }

    [Theory]
    [InlineData("INSERT Orders\n{OrderId: 1}")]
    [InlineData("... (3 more rows not shown)")]
    [InlineData("INSERT Orders\n{Note: ... (3 more rows not shown)}")]
    [InlineData("and so on ... (3 more)")]
    [InlineData("INSERT Orders; ... (5 more: 5 INSERT Orders)\n{OrderId: 1}")]
    [InlineData("SELECT '... (many chars)'")]
    [InlineData("... (3 more rows not shown)\nand then a line")]
    public void A_text_that_only_mentions_such_a_line_was_not_capped(string note) => Assert.False(BodyCache.CappedAtCapture(note, "Spanner"));
}
