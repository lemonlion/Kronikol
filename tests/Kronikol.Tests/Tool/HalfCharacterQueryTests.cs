using Kronikol.Query;

namespace Kronikol.Tests.Tool;

/// <summary>
/// A string of a body may hold half a character. JavaScript's <c>slice</c> and <c>substring</c> count UTF-16 units, so a
/// service that cuts text to a length leaves one where the cut falls inside an emoji, and <c>JSON.stringify</c> writes it
/// as <c>"abc\ud83d"</c>: legal JSON, which .NET parses and then refuses to read. Every verb that read such a string ended
/// in an unhandled exception, whatever was asked of the rest of the body. Each now shows the escape the body holds, which
/// says the text was cut where U+FFFD would say it could not be decoded.
/// </summary>
public class HalfCharacterQueryTests : IDisposable
{
    private const string Body =
        """
        { "v" : "say \"abc\" \ud83d", "n" : 5, "id" : { "$oid" : "x\uDE00" }, "o" : { "a" : "\ud83d", "b" : 1 }, "ky" : 8, "k\ud83d" : { "in" : 7 }, "one" : { "\ud83d" : 1 }, "whole" : "\ud83d\ude00!", "spelled" : "\\ud83d", "mixed" : "\\ud83d \ud83d\ude00 \ud83d" }
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-half").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("$.v ~ say \"abc\"", 1)]
    [InlineData("$.v !~ say \"abc\"", 0)]
    [InlineData("""$.v = say "abc" \ud83d""", 1)]
    [InlineData("""$.v != say "abc" \ud83d""", 0)]
    [InlineData("""$.v = say "abc" \ud83c""", 0)] // the other half of the plane's emoji is another character
    [InlineData("$.v > sax", 1)]
    [InlineData("$.v > 5", 0)]
    [InlineData("""$.id = x\ude00""", 1)]
    [InlineData("""$.o.a = \ud83d""", 1)]
    [InlineData("""$.o = { "b" : 1, "a" : "\ud83d" }""", 1)]
    [InlineData("""$.o != { "b" : 1, "a" : "\ud83d" }""", 0)]
    [InlineData("""$.o = { "b" : 1, "a" : "\ud83c" }""", 0)]
    [InlineData("$.o ~ ud83d", 1)]
    [InlineData("$.n = 5", 1)]
    [InlineData("$[*].in = 7", 1)]
    [InlineData("""$.k\ud83d.in = 7""", 1)]
    [InlineData("$.kx exists", 0)]
    [InlineData("$.ky = 8", 1)] // the lookup by name throws at its neighbour, and has to go on past it
    [InlineData("$.v.length() = 11", 1)] // half a character is one unit of the length, as JavaScript counts it
    [InlineData("$.whole.length() = 3", 1)]
    [InlineData("$.whole = 😀!", 1)]
    [InlineData("""$.spelled = \ud83d""", 1)]
    [InlineData("""$.mixed = \ud83d 😀 \ud83d""", 1)] // the escape written out, a whole character, and half of one
    public void A_clause_reads_a_body_that_holds_half_a_character(string clause, int calls)
    {
        var (output, error, exit) = Run("interactions", Report(Body), "--where", clause, "--count");

        Assert.True(exit == 0, error);
        Assert.Equal(calls, int.Parse(output));
    }

    [Fact]
    public void What_it_could_not_compare_is_named_by_a_path_that_reads_back()
    {
        var (output, error, _) = Run("interactions", Report(Body), "--where", "$.one = 5", "--count");

        Assert.Equal("0", output.Trim());
        Assert.Contains("""$.one is an object: name a member, such as $.one.\ud83d""", error);
    }

    [Theory]
    [InlineData("$.v", """say "abc" \ud83d""")]
    [InlineData("$.id", "\"$oid\"")]
    [InlineData("$.o", """{ "a" : "\ud83d", "b" : 1 }""")]
    [InlineData("""$.k\ud83d.in""", "7")]
    [InlineData("$.whole", "😀!")]
    [InlineData("$.spelled", """\ud83d""")]
    public void A_path_into_it_prints_what_the_body_holds(string path, string printed) =>
        Assert.Contains(printed, Answer("body", Report(Body), "s0/i1", "--path", path));

    [Fact]
    public void The_whole_body_is_printed_as_it_was_captured() =>
        Assert.Contains(Body, Answer("body", Report(Body), "s0/i1"));

    [Fact]
    public void A_body_with_a_footnote_keeps_it()
    {
        var output = Answer("body", Report("""[ { "a" : "\ud83d" } ]""" + "\n... (2 more documents not shown)"), "s0/i1");

        Assert.Contains("""[ { "a" : "\ud83d" } ]""", output);
        Assert.Contains("... (2 more documents not shown)", output);
    }

    [Fact]
    public void Its_keys_are_listed_with_paths_that_read_back()
    {
        var report = Report(Body);
        var output = Answer("body", report, "s0/i1", "--keys");

        Assert.Contains("""$.v  string = say "abc" \ud83d""", output);
        Assert.Contains("""$.id  objectId = x\ude00""", output);
        Assert.Contains("""$.k\ud83d.in  number = 7""", output);
        Assert.Contains("$.n  number = 5", output);
        Assert.Contains("nearest: $.v", Run("body", report, "s0/i1", "--path", "$.vv").Output);
        Assert.Contains("""$.k\ud83d.no is not in this body""", Run("body", report, "s0/i1", "--path", """$.k\ud83d.no""").Output);
    }

    [Theory]
    [InlineData("$.v", "\"say \\\"abc\\\" \\ud83d\"")]
    [InlineData("$.o", """{ "a" : "\ud83d", "b" : 1 }""")]
    [InlineData("$.o.a", "\"\\ud83d\"")]
    public void Its_values_are_listed_as_they_are_written(string path, string value) =>
        Assert.Contains(value, Answer("values", Report(Body), "--path", path));

    [Fact]
    public void Values_that_differ_in_the_half_alone_are_two()
    {
        var output = Answer("values", Report("""{ "v" : "a\ud83d" }""", """{ "v" : "a\ud83c" }""", """{ "v" : "a\ud83c" }"""), "--path", "$.v");

        Assert.Contains("2 values", output);
        Assert.Matches(@"×2\s+s0/i3, s0/i5", output);
    }

    [Fact]
    public void Its_text_and_its_numbers_can_be_searched()
    {
        var report = Report(Body);

        Assert.Contains("""$.v = say "abc" \ud83d""", Answer("grep", report, "abc", "--values"));
        Assert.Contains("""$.k\ud83d.in = 7""", Answer("grep", report, "7", "--values"));
        Assert.Contains("$.n = 5", Answer("grep", report, "5", "--number", "--in", "bodies"));
        Assert.Contains("$.v = ", Answer("grep", Report("""{ "v" : "total 41.5 \ud83d" }"""), "41.5", "--number", "--in", "bodies"));
    }

    [Fact]
    public void Two_of_them_can_be_compared()
    {
        var output = Answer("diff", Report(Body, Body.Replace("\"n\" : 5", "\"n\" : 6").Replace("""\"abc\" \ud83d""", """\"abc\" \ud83c""")), "s0/i1", "s0/i3");

        Assert.Contains("$.n", output);
        Assert.Contains("$.v", output);
        Assert.DoesNotContain("$.o", output);
        Assert.DoesNotContain("$.whole", output);
    }

    [Fact]
    public void Two_of_them_are_compared_in_a_list_under_a_repeated_name_and_in_what_was_added()
    {
        var output = Answer("diff", Report(
            """{ "list" : [ "\ud83d", "x" ], "d" : "\ud83d", "d" : 1, "e" : "\ud83d", "e" : 1 }""",
            """{ "list" : [ "\uD83D", "y" ], "d" : "\ud83d", "d" : 2, "e" : "\uD83D", "e" : 1, "more" : { "k\ud83d" : 1 } }"""), "s0/i1", "s0/i3");

        Assert.Contains("""$.list[1]: "x" → "y" """.TrimEnd(), output);
        Assert.Contains("$.d: ", output);
        Assert.Contains("""$.more: (absent) → {k\ud83d}""", output);
        // The same half, whichever case its escape is written in.
        Assert.DoesNotContain("$.list[0]", output);
        Assert.DoesNotContain("$.e", output);
    }

    private static string Answer(params string[] args)
    {
        var (output, error, exit) = Run(args);
        Assert.True(exit == 0, error);
        return output;
    }

    private string Report(params string[] bodies) =>
        TypedValueReport.Write(Path.Combine(_directory, $"{Guid.NewGuid():N}.json"), [.. bodies.Select(body => ((string?)"MongoDB", body))]);

    private static (string Output, string Error, int Exit) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        return (output.ToString(), error.ToString(), exit);
    }
}
