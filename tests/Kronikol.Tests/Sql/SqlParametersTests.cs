using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Sql;
using static Kronikol.Constants.DependencyCategories;
using static Kronikol.Tests.History.StatementReadingTests;

namespace Kronikol.Tests.Sql;

/// <summary>
/// What a statement's parameters say under it (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md F3). Until 5.47.0 each of nine packages wrote them for
/// itself: a list as its .NET type, <c>ids=System.Int64[]</c>, and a null as nothing, which is how an empty text reads.
/// </summary>
public class SqlParametersTests
{
    // ─── A value ─────────────────────────────────────────────

    [Fact]
    public void A_list_a_map_and_a_document_read_as_they_do_in_a_row()
    {
        using var document = JsonDocument.Parse("""{ "a" : [1, null], "b" : "ü" }""");
        foreach (var (value, text) in new (object, string)[]
        {
            (new long[] { 1, 2, 3 }, "[1,2,3]"),
            (new List<string> { "red", "it's \"blue\"" }, """["red","it's \"blue\""]"""),
            (new int?[] { 1, null, 3 }, "[1,null,3]"),
            (new HashSet<Guid> { Guid.Empty }, $"[\"{Guid.Empty}\"]"),
            (new[] { new DateTime(2026, 10, 7, 11, 50, 57) }, "[\"2026-10-07T11:50:57\"]"),
            (new Dictionary<string, decimal> { ["price"] = 2.5m }, """{"price":2.5}"""),
            (document, """{"a":[1,null],"b":"ü"}"""),
            // It is no number to JSON, and a row that held one in a list cost the note every row of it.
            (new[] { 1.5, double.NaN, double.NegativeInfinity }, """[1.5,"NaN","-Infinity"]"""),
            (Array.Empty<int>(), "[]")
        })
        {
            Assert.Equal(text, SqlRowFormatter.ValueText(value));
            // The row writes the value itself, so the two are one rule.
            Assert.Equal($$"""[{"c":{{text}}}]""", SqlRowFormatter.Format(SqlResponseDetail.FullRows, 10, 1, [new Dictionary<string, object?> { ["c"] = SqlRowFormatter.FormatCellValue(value, 500) }], null));
        }
    }

    [Fact]
    public void A_value_that_is_no_plain_one_keeps_its_own_text()
    {
        Assert.Equal("True", SqlRowFormatter.ValueText(true));
        Assert.Equal("x", SqlRowFormatter.ValueText('x'));
        Assert.Equal("[bytes: 2]", SqlRowFormatter.ValueText(new byte[] { 1, 2 }));
        // A provider's own list: its text is its own affair, and its members are not read.
        Assert.Equal("POINT(1 2)", SqlRowFormatter.ValueText(new Geometry()));
    }

    /// <summary>A list is its values whatever they are. One of a provider's own numbers or dates, or of anything, was its .NET type still.</summary>
    [Fact]
    public void A_list_of_what_is_no_plain_value_has_the_text_of_each()
    {
        foreach (var (value, text) in new (object, string)[]
        {
            (new List<Amount> { new(12), new(-3) }, "[12 EUR,-3 EUR]"),
            (new object?[] { 1, "red", null, DBNull.Value, 2.5, new Amount(1) }, """[1,"red",null,null,2.5,1 EUR]"""),
            (new List<object> { new[] { 1, 2 }, new Hashtable { ["a"] = null } }, """[[1,2],{"a":null}]"""),
            (new Dictionary<int, Amount> { [7] = new(1) }, """{"7":1 EUR}"""),
            (new BitArray([true, false]), "[true,false]"),
            (new object[] { new byte[] { 1, 2 } }, "[[bytes: 2]]"),
            (new ArrayList(), "[]"),
            (new Counted(), "[1,2]")
        })
        {
            Assert.Equal(text, SqlRowFormatter.ValueText(value));
            Assert.Equal(text, SqlRowFormatter.FormatCellValue(value, 500));
        }

        // Within itself without end, it is written to a depth.
        var endless = new ArrayList();
        endless.Add(endless);
        Assert.InRange(SqlRowFormatter.ValueText(endless).Length, 5, 40);
    }

    /// <summary>A list that says how many it has and is no <c>ICollection</c> of any kind, as a client's own can be.</summary>
    private sealed class Counted : IReadOnlyCollection<int>
    {
        public int Count => 2;
        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)[1, 2]).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed record Amount(int Value)
    {
        public override string ToString() => $"{Value} EUR";
    }

    private sealed class Geometry : List<Geometry>
    {
        public override string ToString() => "POINT(1 2)";
    }

    /// <summary>A command can be given what makes its values as they are asked for. Asked by Kronikol first, it would have none left for the driver, or do its work twice.</summary>
    [Fact]
    public void A_sequence_that_makes_its_values_as_it_is_read_is_left_to_the_driver()
    {
        var asked = 0;
        IEnumerable<int> Ids()
        {
            asked++;
            yield return 1;
        }

        Assert.DoesNotContain("[1]", SqlRowFormatter.Parameter("ids", Ids()), StringComparison.Ordinal);
        Assert.DoesNotContain("[1]", SqlRowFormatter.Parameter("lists", new object[] { Ids() }), StringComparison.Ordinal);
        Assert.Equal(0, asked);
    }

    [Fact]
    public void A_long_list_as_a_scalar_is_cut_once_and_says_its_own_length()
    {
        var list = Enumerable.Range(0, 1_000).ToArray();
        var whole = JsonSerializer.Serialize(list);

        Assert.Equal($"{whole[..500]}... ({whole.Length} chars)", SqlRowFormatter.ScalarText(list, 500));
        Assert.Equal(whole, SqlRowFormatter.ValueText(list));
    }

    [Theory]
    [InlineData(499)]
    [InlineData(500)]
    public void A_cut_never_falls_within_a_character(int before)
    {
        var text = new string('x', before) + "😀" + new string('y', 20);

        var (scalar, cell) = (SqlRowFormatter.ScalarText(text, 500), SqlRowFormatter.FormatCellValue(text, 500));

        // A half is no character, and a file that holds one cannot be written.
        Assert.Equal($"{new string('x', before)}... ({text.Length} chars)", scalar);
        Assert.Equal(scalar, cell);
    }

    // ─── A parameter ─────────────────────────────────────────

    [Fact]
    public void A_parameter_says_null_for_a_null_and_nothing_for_an_empty_text()
    {
        Assert.Equal("@p=null", SqlRowFormatter.Parameter("@p", null));
        Assert.Equal("@p=null", SqlRowFormatter.Parameter("@p", DBNull.Value));
        Assert.Equal("@p=", SqlRowFormatter.Parameter("@p", ""));
        Assert.Equal("@p=2.5", CultureRun.Under("de-DE", () => SqlRowFormatter.Parameter("@p", 2.5)));
        Assert.Equal("@ids=[1,2,3]", SqlRowFormatter.Parameter("@ids", new[] { 1, 2, 3 }));
    }

    [Fact]
    public void A_parameters_text_is_whole_and_a_list_is_cut()
    {
        var (text, list) = (new string('x', 2_000), Enumerable.Range(0, 1_000).ToArray());

        Assert.Equal("@p=" + text, SqlRowFormatter.Parameter("@p", text));
        Assert.Equal("@p=" + SqlRowFormatter.ScalarText(list, 500), SqlRowFormatter.Parameter("@p", list));
        // Where every value is, as in a note at the default verbosity.
        Assert.Equal("@p=" + SqlRowFormatter.ScalarText(text, 500), SqlRowFormatter.Parameter("@p", text, 500));
        // One of a provider's own values is a list too.
        Assert.InRange(SqlRowFormatter.Parameter("@p", Enumerable.Range(0, 1_000).Select(i => new Amount(i)).ToList()).Length, 503, 530);
    }

    /// <summary>A diagram draws a note of which a tenth is control characters as <c>[binary content]</c>, and with it went the statement that had such a value.</summary>
    [Fact]
    public void A_control_character_is_written_and_a_line_break_is_one()
    {
        Assert.Equal("""@k=a\u0001\u001Fb""", SqlRowFormatter.Parameter("@k", "a\u0001\u001fb"));
        Assert.Equal("""\u0000""", SqlRowFormatter.ScalarText("\0", 500));
        Assert.Equal("@k=a\tb\r\nc", SqlRowFormatter.Parameter("@k", "a\tb\r\nc"));

        var note = SqlRowFormatter.WithParameters("SELECT * FROM T WHERE K = @k", SqlRowFormatter.Parameter("@k", new string('\u0001', 20)));
        Assert.False(Kronikol.PlantUml.PlantUmlCreator.IsBinaryContent(note));
    }

    // ─── The lines under the statement ───────────────────────

    /// <summary>A key or a certificate has line breaks, and a suite that redacts it looks for it as it was sent.</summary>
    [Fact]
    public void The_parameters_stand_under_their_statement_as_they_were_sent()
    {
        Assert.Equal("SELECT @a\n-- Parameters: a=1, b=2", SqlRowFormatter.WithParameters("SELECT @a", "a=1, b=2"));
        Assert.Equal("SELECT @a\n-- Parameters: a=one\ntwo\r\n\r\nthree\r, b=2", SqlRowFormatter.WithParameters("SELECT @a", "a=one\ntwo\r\n\r\nthree\r, b=2"));

        // A blank one has no line for them to stand under: theirs would be the first of the note, and what the call is known by.
        Assert.Equal(" \n", SqlRowFormatter.WithParameters(" \n", "a=1"));
        Assert.Null(SqlRowFormatter.WithParameters(null, "a=1"));
    }

    /// <summary>
    /// What a call is known by holds nothing of what it was sent with. Rule 13 asks the whole of a note how the statement is written, and read on into
    /// the parameters: text with a <c>from "</c> or a backtick in it changed what the first line's own strings were taken for, and a quote in one
    /// closed a string that the statement ends and another dialect leaves open, which put the value itself in the key.
    /// </summary>
    [Theory]
    [InlineData(MySQL, "SELECT * FROM T WHERE a = \"x\" AND b = @p")]
    [InlineData(Spanner, "SELECT * FROM T WHERE a = \"x\" AND b = @p")]
    [InlineData(BigQuery, "SELECT * FROM T WHERE a = \"x\" AND b = @p")]
    [InlineData(SQL, "SELECT \"Id\" FROM T WHERE b = @p")]
    [InlineData(Database, "SELECT \"Id\" FROM T WHERE a = 'it\\'s' AND b = @p")]
    [InlineData(PostgreSQL, "SELECT \"Id\" FROM T WHERE b = @p")]
    [InlineData(SqlServer, "SELECT [Id] FROM T WHERE b = @p")]
    [InlineData(SQL, "SELECT * FROM T WHERE a LIKE '%\\%%' ESCAPE '\\' AND b = @p")]
    [InlineData(Database, "UPDATE T SET a = 'x\\', b = \"it\" WHERE c = @p")]
    // Spanner's PostgreSQL dialect, in which a backslash is a character like any other and $$ a quote.
    [InlineData(Spanner, "UPDATE files SET path = replace(path, '\\', '/') WHERE owner = $1")]
    [InlineData(Spanner, "SELECT $$Dianne's horse$$ FROM T WHERE owner = $1")]
    [InlineData(MySQL, "SELECT 'it''s' /* don't */ FROM T WHERE a = @p -- don't")]
    public void No_parameter_moves_what_its_statement_is_known_by(string category, string statement)
    {
        foreach (var value in (string[])["one", "' secret", "O'Brien 555-0100", "\"", "x\n-- Parameters: @p='\n'", "two\nlines", "copied\nfrom \"Orders\"", "copied\r\nfrom `Orders`", "a\n`b` it\\'s \\\"", "*/ '''\n\"", "x\n-- Parameters: @q=1\nupdate \"T\" set a = `b`"])
            foreach (var version in InteractionShape.KeptVersions)
                Assert.Equal(Head(statement, category, version), Head(SqlRowFormatter.WithParameters(statement, SqlRowFormatter.Parameter("@p", value)), category, version));
    }

    /// <summary>A statement of <c>SET</c> lines alone is what it is, whatever it was sent with: the rules before 13 took the parameters' line for the statement.</summary>
    [Fact]
    public void A_statement_of_settings_alone_is_known_by_itself()
    {
        foreach (var value in (string[])["one", "' secret", "two\nlines; SELECT 1"])
            Assert.Equal(Head("SET x = @p;", SQL), Head(SqlRowFormatter.WithParameters("SET x = @p;", SqlRowFormatter.Parameter("@p", value)), SQL));
    }

    // ─── One writer ──────────────────────────────────────────

    /// <summary>Nine packages wrote a parameter in twelve places, alike and each for itself, so a fault in one was in all and a repair of one in none of the others.</summary>
    [Fact]
    public void No_tracker_writes_a_parameter_by_itself()
    {
        var sources = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(file => (Name: Path.GetFileName(file), Text: File.ReadAllText(file))).ToArray();

        // `p0=` with its value behind it, and the line that the parameters stand on.
        var writes = new Regex("""Name\}=\{|name\}=\{|DBNull \? ""|\$".*\\n-- Parameters: """);
        Assert.Equal(["SqlRowFormatter.cs"], sources.Where(s => writes.IsMatch(s.Text)).Select(s => s.Name).Order(StringComparer.Ordinal));

        // And it is what they write them with: a scan that finds no use of it would pass on an empty tree.
        Assert.InRange(sources.Count(s => s.Name != "SqlRowFormatter.cs" && s.Text.Contains("SqlRowFormatter.Parameter(", StringComparison.Ordinal)), 12, 40);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Kronikol.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Kronikol.sln not found above " + AppContext.BaseDirectory);
    }
}
