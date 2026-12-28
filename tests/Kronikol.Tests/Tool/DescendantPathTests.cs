using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kronikol.Query;

namespace Kronikol.Tests.Tool;

/// <summary>
/// <c>$..name</c> finds a field wherever a command puts it (#168, plans/TYPED_VALUES_PLAN.md R2). A MongoDB find answers with
/// <c>$[*].CurrentAmount</c>, a findAndModify with <c>$.value.CurrentAmount</c>, and an insert is asked with
/// <c>$.documents[*].CurrentAmount</c>, so one question about the field took a path for each command.
/// </summary>
public class DescendantPathTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-descend").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    /// <summary>One field as a find, a findAndModify and an update write it, and a reply without it.</summary>
    private string Loans() => Report(
        """[{ "CurrentAmount" : { "$numberDecimal" : "250.00" } }, { "CurrentAmount" : { "$numberDecimal" : "750.00" } }]""",
        """{ "lastErrorObject" : { "n" : 1 }, "value" : { "CurrentAmount" : { "$numberDecimal" : "1200.00" } } }""",
        """{ "updates" : [{ "q" : { }, "u" : { "$set" : { "CurrentAmount" : { "$numberDecimal" : "19.99" } } } }] }""",
        """{ "n" : 1 }""");

    [Fact]
    public void Two_dots_find_a_field_at_every_depth_with_the_path_to_each()
    {
        var report = Loans();

        var stats = Run("values", report, "--path", "$..CurrentAmount", "--stats").Output;
        Assert.Contains("count 4 · absent 1 · non-numeric 0 · distinct 4", stats);
        Assert.Contains("min 19.99 (s0/i5)", stats);
        Assert.Contains("max 1200 (s0/i3)", stats);

        var rows = Run("body", report, "s0/i1", "--path", "$..CurrentAmount").Output;
        Assert.Contains("$[0].CurrentAmount = { \"$numberDecimal\" : \"250.00\" }", rows);
        Assert.Contains("$[1].CurrentAmount = ", rows);
        Assert.Contains("2 values", rows);
        // One value is a row too: where it was found is the answer.
        Assert.Contains("$.updates[0].u.$set.CurrentAmount = ", Run("http", report, "s0/i5", "--path", "$..CurrentAmount").Output);
    }

    [Fact]
    public void A_clause_takes_two_dots()
    {
        var report = Loans();

        Assert.Equal("2", Run("interactions", report, "--where", "$..CurrentAmount > 500", "--count").Output.Trim());
        Assert.Equal("3", Run("interactions", report, "--where", "$..CurrentAmount exists", "--count").Output.Trim());
        Assert.Equal("1", Run("interactions", report, "--where", "$..CurrentAmount !exists", "--count").Output.Trim());
        Assert.Equal("1", Run("interactions", report, "--where", "$.value..CurrentAmount = 1200", "--count").Output.Trim());
        // The way into what it could not compare is a path it reads.
        var said = Run("interactions", report, "--where", "$..value = 1200", "--count").Error;
        Assert.Contains("($..value is an object: name a member, such as $..value.CurrentAmount)", said);
        Assert.Equal("1", Run("interactions", report, "--where", "$..value.CurrentAmount = 1200", "--count").Output.Trim());
    }

    [Theory]
    [InlineData("$..a..b", 1)] // reached through both a's, and one value
    [InlineData("$..b", 1)]
    [InlineData("$..['b']", 1)]
    [InlineData("$..list[*]", 2)]
    [InlineData("$..list.*", 2)]
    [InlineData("$..list.length()", 1)]
    [InlineData("$..[1]", 1)]
    [InlineData("$..[*]", 6)]
    [InlineData("$..*", 6)]
    [InlineData("$.*", 1)]
    [InlineData("$.a.*.*", 2)]
    [InlineData("a..b", 1)]
    public void Two_dots_select_each_value_once(string path, int values) =>
        Assert.Equal(values, int.Parse(Run("values", Report("""{"a":{"a":{"b":7,"list":[1,2]}}}"""), "--path", path, "--count").Output, CultureInfo.InvariantCulture));

    [Fact]
    public void Two_dots_give_both_values_of_a_key_written_twice()
    {
        // One path, and two values: told apart by it alone, the second was lost where two `..` reached it.
        var report = Report("""{"a":{"x":1},"a":{"x":2}}""");

        foreach (var path in new[] { "$..x", "$..*..x", "$.*.x" })
        {
            Assert.Equal("2", Run("values", report, "--path", path, "--count").Output.Trim());
            Assert.Equal("1", Run("interactions", report, "--where", path + " = 2", "--count").Output.Trim());
        }
    }

    [Fact]
    public void A_key_that_is_a_star_is_quoted()
    {
        // As JSONPath's shorthand for [*], a bare star is every member, so the one key it names is written in quotes.
        var report = Report("""{"allow":{"*":["read"],"a":["write"]}}""");

        Assert.Contains("$.allow['*'][0] = read", Run("grep", report, "read", "--values", "--in", "bodies").Output);
        Assert.Equal("1", Run("values", report, "--path", "$.allow['*'][0]", "--count").Output.Trim());
        Assert.Equal("2", Run("values", report, "--path", "$.allow.*[0]", "--count").Output.Trim());
    }

    [Fact]
    public void Two_dots_go_through_a_body_that_holds_half_a_character()
    {
        // .NET's lookup by name throws at a name that begins as the one asked for and holds half an emoji.
        var report = Report("""{ "i\ud83d" : { "in" : 7 }, "v" : "\ud83d" }""");

        Assert.Contains("""$.i\ud83d.in = 7""", Run("body", report, "s0/i1", "--path", "$..in").Output);
        Assert.Equal("1", Run("interactions", report, "--where", "$..in = 7", "--count").Output.Trim());
    }

    [Theory]
    [InlineData("$..")]
    [InlineData("$...x")]
    [InlineData("$.a..")]
    [InlineData("$..length()")]
    public void Two_dots_with_nothing_to_find_are_refused(string path)
    {
        foreach (var args in new[] { new[] { "values", Loans(), "--path", path }, ["body", Loans(), "s0/i1", "--path", path], ["interactions", Loans(), "--where", path + " = 5"] })
        {
            var (_, error, exit) = Run(args);

            Assert.Equal(2, exit);
            Assert.Contains("such as $..", error);
        }
    }

    [Fact]
    public void Two_dots_that_find_nothing_name_the_nearest_field()
    {
        var report = Loans();

        Assert.Contains("$..CurentAmount is nowhere in this body — nearest: $.value.CurrentAmount", Run("body", report, "s0/i3", "--path", "$..CurentAmount").Output);
        Assert.Contains("$..currentamount is nowhere in this body — nearest: $[0].CurrentAmount", Run("body", report, "s0/i1", "--path", "$..currentamount").Output);
        Assert.Contains("$.updates[0]..n is nowhere in this body", Run("body", report, "s0/i5", "--path", "$.updates[0]..n").Output);
        // The nearest of them all, and not the first that is near.
        Assert.Contains("nearest: $.y.totl", Run("body", Report("""{"x":{"tootaal":1},"y":{"totl":2}}"""), "s0/i1", "--path", "$..total").Output);
        Assert.Contains("nearest: $.b.Total", Run("body", Report("""{"a":{"totals":1},"b":{"Total":2}}"""), "s0/i1", "--path", "$..total").Output);
        // As it has to be typed: `$..a.b` is another path.
        Assert.Contains("$..['a.b'] is nowhere in this body — nearest: $.x['a.c']", Run("body", Report("""{"x":{"a.c":1}}"""), "s0/i1", "--path", "$..['a.b']").Output);
        // The name is there, and what follows it is not.
        Assert.Contains("$..value.Nothing is not in this body", Run("body", report, "s0/i3", "--path", "$..value.Nothing").Output);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_path_selects_what_rfc_9535_says_in_its_order_and_each_value_once(int seed)
    {
        // Section 2.5.2.2: a descendant segment visits the node and everything under it, each before what it holds, and
        // applies its selector to each. Read here to the letter, over a tree of another library, against the engine's walk.
        var random = new Random(9535 + seed);
        for (var i = 0; i < 250; i++)
        {
            var body = Tree(random, 0)!.ToJsonString();
            using var document = JsonDocument.Parse(body);
            for (var j = 0; j < 8; j++)
            {
                var segments = Enumerable.Range(0, random.Next(1, 5)).Select(_ => (Descend: random.Next(3) == 0, Selector: Pick(random, "a", "b", "c", "x.y", "it's", "0", "1", "*"))).ToArray();
                var path = "$" + string.Concat(segments.Select(s => (s.Descend ? ".." : "") + (s.Selector is "0" or "1" or "*" ? $"[{s.Selector}]" : s.Selector.Length > 1 ? $"['{s.Selector}']" : s.Descend ? s.Selector : "." + s.Selector)));

                var expected = new List<(string Path, JsonNode? Node)> { ("$", JsonNode.Parse(body)) };
                foreach (var (descend, selector) in segments)
                    expected = [.. expected.SelectMany(node => descend ? Under(node) : [node]).SelectMany(node => Children(node, selector)).DistinctBy(node => node.Path)];

                Assert.True(PathEngine.TryParse(path, out var parsed, out var error), $"{path}: {error}");
                var found = PathEngine.SelectAll(document.RootElement, parsed).ToList();
                Assert.True(expected.Select(e => e.Path).SequenceEqual(found.Select(f => f.Path)), $"{path} over {body}\nfound    {string.Join("  ", found.Select(f => f.Path))}\nexpected {string.Join("  ", expected.Select(e => e.Path))}");
                foreach (var ((_, node), (at, value)) in expected.Zip(found))
                {
                    Assert.True(JsonNode.DeepEquals(node, JsonNode.Parse(value.Compact())), $"{at} of {path} over {body}: {value.Compact()}");
                    // What a row prints reads back the one value it was printed for.
                    Assert.True(PathEngine.TryParse(at, out var concrete, out _));
                    Assert.Equal(at, Assert.Single(PathEngine.SelectAll(document.RootElement, concrete)).Path);
                }
                // A miss is explained, or is no miss.
                Assert.True(found.Count > 0 || PathEngine.MissMessage(document.RootElement, parsed) is not "");
            }
        }

        static IEnumerable<(string Path, JsonNode? Node)> Under((string Path, JsonNode? Node) node) =>
            Children(node, "*").SelectMany(Under).Prepend(node);

        static IEnumerable<(string Path, JsonNode? Node)> Children((string Path, JsonNode? Node) node, string selector) => node.Node switch
        {
            JsonObject o => o.Where(m => selector is not ("0" or "1") && (selector == "*" || m.Key == selector)).Select(m => (node.Path + (m.Key.Length > 1 ? $"['{m.Key}']" : "." + m.Key), m.Value)),
            JsonArray a => a.Select((item, n) => ($"{node.Path}[{n}]", item)).Where((_, n) => selector == "*" || selector == n.ToString(CultureInfo.InvariantCulture)),
            _ => []
        };

        static JsonNode? Tree(Random random, int depth) => random.Next(depth == 0 ? 4 : 7) switch
        {
            _ when depth == 4 => random.Next(10),
            0 or 1 or 2 => new JsonObject(new[] { "a", "b", "c", "x.y", "it's" }.Where(_ => random.Next(2) == 0).Select(key => KeyValuePair.Create(key, Tree(random, depth + 1)))),
            3 or 4 => new JsonArray([.. Enumerable.Range(0, random.Next(4)).Select(_ => Tree(random, depth + 1))]),
            5 => null,
            _ => random.Next(10)
        };
    }

    private static T Pick<T>(Random random, params T[] from) => from[random.Next(from.Length)];

    /// <summary>A report of one scenario whose calls were answered with these bodies, in order.</summary>
    private string Report(params string[] replies) =>
        TypedValueReport.Write(Path.Combine(_directory, $"{Guid.NewGuid():N}.json"), [.. replies.Select(reply => ((string?)"MongoDB", reply))]);

    private static (string Output, string Error, int Exit) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        return (output.ToString(), error.ToString(), exit);
    }
}
