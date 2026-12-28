using System.Globalization;
using System.Text.Json;
using Kronikol.Query;

namespace Kronikol.Tests.Tool;

/// <summary>
/// A comparison reads what a value says, whatever it is written in (#168, plans/TYPED_VALUES_PLAN.md). MongoDB, DynamoDB
/// and Protocol Buffers write amounts, ids and dates in types JSON has not got, and the query tool read only JSON's own:
/// on 5.35.2 a clause over any other was wrong, and said nothing in five cases of six.
/// </summary>
public class TypedValueQueryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-typed").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    // ─── What a wrapper holds ──────────────────────────────────

    [Theory]
    [InlineData("""{ "$numberDecimal" : "1000.50" }""", "$.v = 1000.5", 1)]
    [InlineData("""{ "$numberDecimal" : "1000.50" }""", "$.v != 1000.50", 0)]
    [InlineData("""{ "$numberDecimal" : "1000.50" }""", "$.v > 500", 1)]
    [InlineData("""{ "$numberDecimal" : "1000.50" }""", "$.v <= 500", 0)]
    [InlineData("""{ "$numberDecimal" : "1E+3" }""", "$.v = 1000", 1)]
    [InlineData("""{ "$numberLong" : "1000" }""", "$.v = 1000", 1)]
    [InlineData("""{ "$numberInt" : "1000" }""", "$.v > 999", 1)]
    [InlineData("""{ "$numberDouble" : "1000.5" }""", "$.v != 1000.50", 0)]
    [InlineData("""{ "$numberDouble" : "NaN" }""", "$.v = NaN", 1)]
    [InlineData("""{ "$date" : "2026-12-27T09:41:43.138Z" }""", "$.v > 2099-01-01", 0)]
    [InlineData("""{ "$date" : "2026-12-27T09:41:43.138Z" }""", "$.v < 2099-01-01", 1)]
    [InlineData("""{ "$date" : "2026-12-27T09:41:43.138Z" }""", "$.v = 2026-12-27T09:41:43.138Z", 1)]
    [InlineData("""{ "$date" : { "$numberLong" : "1798364503138" } }""", "$.v = 2026-12-27T09:41:43.138Z", 1)]
    [InlineData("""{ "$date" : { "$numberLong" : "-1" } }""", "$.v < 1970-01-01", 1)]
    [InlineData("""{ "$date" : 1798364503138 }""", "$.v != 2026-12-27T09:41:43.138Z", 0)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v = 65A1B2C3D4E5F60718293A4B", 1)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v != 65a1b2c3d4e5f60718293a4b", 0)]
    [InlineData("""{ "$uuid" : "0f8fad5b-d9cb-469f-a165-70867728950e" }""", "$.v = 0f8fad5b-d9cb-469f-a165-70867728950e", 1)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v ~ oid", 0)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v ~ 65a1", 1)]
    public void A_clause_reads_the_value_a_mongodb_wrapper_holds(string value, string clause, int calls) =>
        Assert.Equal(calls, Count(value, clause));

    [Theory]
    [InlineData("""{"N":"1000.50"}""", "$.v > 500", 1)]
    [InlineData("""{"N":"1000.50"}""", "$.v != 1000.5", 0)]
    [InlineData("""{"S":"Ready"}""", "$.v = ready", 1)]
    [InlineData("""{"BOOL":true}""", "$.v = true", 1)]
    [InlineData("""{"NULL":true}""", "$.v = null", 1)]
    public void A_clause_reads_a_dynamodb_attribute_in_a_dynamodb_call_only(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, "DynamoDB"));
        // The same object in another service's body is an object with a member of that name.
        Assert.NotEqual(calls, Count(value, clause, "CosmosDB"));
    }

    [Theory]
    [InlineData("""{ "$numberDecimal" : "1000.50", "note" : "x" }""")]
    [InlineData("""{ "$numberDecimal" : 1000.5 }""")]
    [InlineData("""{ "$oid" : { "x" : 1 } }""")]
    [InlineData("""{ "$ref" : "1000.50" }""")]
    [InlineData("""{ "amount" : "1000.50" }""")]
    public void An_object_that_only_looks_like_a_wrapper_is_an_object(string value)
    {
        Assert.Equal(0, Count(value, "$.v > 500", out var said));
        Assert.Contains("1 value was not a number for --where \"$.v > 500\", and failed it ($.v is an object", said);
    }

    [Theory]
    [InlineData("""{"integerValue":"5"}""", "$.v = 5", "integerValue")]
    [InlineData("""{"integerValue":"5"}""", "$.v != 5", "integerValue")]
    [InlineData("""{"booleanValue":true}""", "$.v = true", "booleanValue")]
    [InlineData("""{"timestampValue":"2026-12-27T09:41:43Z"}""", "$.v > 2026-01-01", "timestampValue")]
    [InlineData("""{"stringValue":"Ready"}""", "$.v = Ready", "stringValue")]
    public void A_wrapper_nobody_listed_is_said_with_the_member_to_name(string value, string clause, string member)
    {
        // Firestore's, as its documentation writes them. No list of wrappers is ever complete, so none fails in silence.
        Count(value, clause, out var said);
        Assert.Contains($"$.v is an object: name a member, such as $.v.{member}", said);
        Assert.Equal(clause.Contains("!=") ? 0 : 1, Count(value, clause.Replace("$.v", "$.v." + member)));
    }

    // ─── What a string writes ──────────────────────────────────

    [Theory]
    [InlineData("\"1000.50\"", "$.v = 1000.5", 1)]
    [InlineData("\"1000.50\"", "$.v > 500", 1)]
    [InlineData("\"-3\"", "$.v < 0", 1)]
    [InlineData("\"1000.50\"", "$.v = \"1000.5\"", 0)]
    [InlineData("\"600\"", "$.v > \"500\"", 1)]
    [InlineData("\"2026-12-27T09:41:43.138Z\"", "$.v > 2026-12-27T09:41:43Z", 1)]
    [InlineData("\"2026-12-27T11:41:43.138+02:00\"", "$.v = 2026-12-27T09:41:43.138Z", 1)]
    [InlineData("\"2026-12-27T11:41:43.138+02:00\"", "$.v > 2026-12-27T10:00:00Z", 0)]
    [InlineData("\"2026-12-27 09:41:43.1380000\"", "$.v = 2026-12-27T09:41:43.138Z", 1)]
    [InlineData("\"2026-12-27\"", "$.v = 2026-12-27", 1)]
    public void A_bare_literal_reads_a_string_as_what_it_writes_and_a_quoted_one_as_text(string value, string clause, int calls) =>
        Assert.Equal(calls, Count(value, clause));

    [Fact]
    public void A_string_whose_reading_and_not_its_text_decided_is_said()
    {
        // An amount and a version are written alike. The clause cannot tell them apart, so it says which it took.
        Assert.Equal(1, Count("\"1.10\"", "$.v = 1.1", out var said));
        Assert.Contains("1 string was read as the number it writes for --where \"$.v = 1.1\"; quote the literal to compare text", said);
        Assert.Equal(0, Count("\"1.10\"", "$.v = \"1.1\"", out said));
        Assert.Empty(said);
        Assert.Equal(1, Count("\"1.10\"", "$.v = 1.10", out said));
        Assert.Empty(said);
        Assert.Equal(1, Count("{ \"$numberDecimal\" : \"1.10\" }", "$.v = 1.1", out said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("\"07700900000\"")] // a phone number
    [InlineData("\"1234e567\"")] // a hash
    [InlineData("\"1,000\"")]
    [InlineData("\"Ready\"")]
    public void A_string_that_writes_no_amount_is_counted_and_not_ordered(string value)
    {
        Assert.Equal(0, Count(value, "$.v > 5", out var said));
        Assert.Contains("1 value was not a number", said);
    }

    // ─── What must stay ────────────────────────────────────────

    [Theory]
    [InlineData("""{"code":"X"}""", "$.v != null", 1)]
    [InlineData("[1,2]", "$.v != null", 1)]
    [InlineData("null", "$.v = null", 1)]
    [InlineData("true", "$.v = true", 1)]
    [InlineData("\"07700900000\"", "$.v = 07700900000", 1)]
    [InlineData("\"Ready\"", "$.v != 5", 1)]
    [InlineData("[]", "$.v = []", 1)]
    [InlineData("{ }", "$.v = {}", 1)] // Kronikol's MongoDB notes write an empty filter this way
    [InlineData("[1]", "$.v != []", 1)]
    public void A_question_an_object_or_a_null_can_answer_is_answered_with_nothing_said(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.DoesNotContain("not a", said);
    }

    // ─── Exactly ───────────────────────────────────────────────

    [Theory]
    [InlineData("9007199254740993", "$.v = 9007199254740992", 0)]
    [InlineData("9007199254740993", "$.v > 9007199254740992", 1)]
    [InlineData("1234567890123456789", "$.v = 1234567890123456780", 0)]
    [InlineData("1e400", "$.v < 2e400", 1)]
    [InlineData("1E0", "$.v = 1.0", 1)]
    [InlineData("-0", "$.v = 0", 1)]
    public void Two_numbers_compare_by_their_digits(string value, string clause, int calls) => Assert.Equal(calls, Count(value, clause));

    [Fact]
    public void An_exact_number_orders_as_a_decimal_does()
    {
        var random = new Random(168);
        for (var i = 0; i < 20_000; i++)
        {
            decimal a = Any(), b = random.Next(4) == 0 ? a : Any();
            Assert.True(ExactNumber.TryParse(a.ToString(CultureInfo.InvariantCulture), out var x));
            Assert.True(ExactNumber.TryParse(b.ToString(CultureInfo.InvariantCulture), out var y));
            Assert.Equal(a.CompareTo(b), x.CompareTo(y));
            Assert.Equal(a, decimal.Parse(x.ToString(), CultureInfo.InvariantCulture));
        }

        decimal Any() => new(random.Next(random.Next(1, 100_000)), random.Next(3) == 0 ? random.Next() : 0, 0, random.Next(2) == 0, (byte)random.Next(0, 12));
    }

    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("2026-12-27T24:00:00Z")]
    [InlineData("2026-12-27T09")]
    [InlineData("2026-12-27T09:41:43.Z")]
    [InlineData("2026-12-27-001")]
    [InlineData("20261227")]
    public void What_is_not_a_whole_date_is_not_read_as_one(string text) => Assert.False(Instant.TryParse(text, out _));

    // ─── The other readers ─────────────────────────────────────

    [Fact]
    public void Stats_reads_the_same_numbers_and_says_which_were_text()
    {
        var output = Values(["""{ "$numberDecimal" : "250.00" }""", "\"1000.50\"", "75000.25", "\"Ready\""], "--stats");

        Assert.Contains("count 3 · absent 0 · non-numeric 1 · distinct 3", output);
        Assert.Contains("min 250 (s0/i1) · median 1000.5 · max 75000.25 (s0/i5) · sum 76250.75 · mean 25416.9167", output);
        Assert.Contains("1 of the numbers was written as text", output);
    }

    [Fact]
    public void Stats_prints_the_numbers_the_bodies_hold()
    {
        // At four decimals these read `min 0 · max 0.0001`, and through a double the ids read 1234567890123460000.
        Assert.Contains("min 0.00001234 (s0/i1) · median 0.00005678 · max 0.00005678 (s0/i3) · sum 0.00006912 · mean 0.00003456",
            Values(["0.00001234", "0.00005678"], "--stats"));
        var ids = Values(["1234567890123456789", "1234567890123456790"], "--stats");
        Assert.Contains("distinct 2", ids);
        Assert.Contains("min 1234567890123456789 (s0/i1)", ids);
    }

    [Fact]
    public void Values_counts_two_values_alike_in_their_first_sixty_characters_as_two()
    {
        var alike = new string('x', 80);
        var output = Values([$"\"{alike}1\"", $"\"{alike}2\"", $"\"{alike}2\""]);

        Assert.Contains("2 values", output);
        Assert.Matches(@"×2\s+s0/i3, s0/i5", output);
        Assert.Contains("2 values", Values(["\"a b\"", "\"a  b\""]));
    }

    [Fact]
    public void Keys_shows_a_wrapper_as_one_value_with_its_type()
    {
        var output = Run("body", Report([("MongoDB", """{ "a" : { "b" : { "At" : { "$date" : "2026-12-27T09:41:43.138Z" }, "Id" : { "$oid" : "65a1b2c3d4e5f60718293a4b" } } } }""")]), "s0/i1", "--keys").Output;

        Assert.Contains("$.a.b.At  date = 2026-12-27T09:41:43.138Z", output);
        Assert.Contains("$.a.b.Id  objectId = 65a1b2c3d4e5f60718293a4b", output);
    }

    // ─── One field, wherever a command puts it ─────────────────

    private string Loans() => Report(
    [
        ("MongoDB", """[{ "CurrentAmount" : { "$numberDecimal" : "250.00" } }, { "CurrentAmount" : { "$numberDecimal" : "750.00" } }]"""),
        ("MongoDB", """{ "lastErrorObject" : { "n" : 1 }, "value" : { "CurrentAmount" : { "$numberDecimal" : "1200.00" } } }"""),
        ("MongoDB", """{ "updates" : [{ "q" : { }, "u" : { "$set" : { "CurrentAmount" : { "$numberDecimal" : "19.99" } } } }] }"""),
        ("MongoDB", """{ "n" : 1 }"""),
    ]);

    [Fact]
    public void Two_dots_find_a_field_at_every_depth_with_the_path_to_each()
    {
        var report = Loans();

        Assert.Contains("count 4 · absent 1", Run("values", report, "--path", "$..CurrentAmount", "--stats").Output);
        Assert.Equal("2", Run("interactions", report, "--where", "$..CurrentAmount > 500", "--count").Output.Trim());
        var rows = Run("body", report, "s0/i1", "--path", "$..CurrentAmount").Output;
        Assert.Contains("$[0].CurrentAmount = ", rows);
        Assert.Contains("$[1].CurrentAmount = ", rows);
        Assert.Contains("$.updates[0].u.$set.CurrentAmount = ", Run("body", report, "s0/i5", "--path", "$..CurrentAmount").Output);
    }

    [Theory]
    [InlineData("$..a..b", 1)] // reached through both a's, and one value
    [InlineData("$..b", 1)]
    [InlineData("$..['b']", 1)]
    [InlineData("$..list[*]", 2)]
    [InlineData("$..list.length()", 1)]
    [InlineData("$..[1]", 1)]
    public void Two_dots_select_each_value_once(string path, int values) =>
        Assert.Equal(values, int.Parse(Run("values", Report([(null, """{"a":{"a":{"b":7,"list":[1,2]}}}""")]), "--path", path, "--count").Output, CultureInfo.InvariantCulture));

    [Theory]
    [InlineData("$..")]
    [InlineData("$...x")]
    [InlineData("$..length()")]
    public void Two_dots_with_nothing_to_find_are_refused(string path)
    {
        var (_, error, exit) = Run("values", Loans(), "--path", path);

        Assert.Equal(2, exit);
        Assert.Contains("..", error);
    }

    [Fact]
    public void Two_dots_that_find_nothing_name_the_nearest_field()
    {
        Assert.Contains("$..CurentAmount is nowhere in this body — nearest: $.value.CurrentAmount",
            Run("body", Loans(), "s0/i3", "--path", "$..CurentAmount").Output);
    }

    // ─── Fixture ───────────────────────────────────────────────

    private int Count(string value, string clause, string category = "MongoDB") => Count(value, clause, out _, category);

    private int Count(string value, string clause, out string said, string category = "MongoDB")
    {
        var (output, error, exit) = Run("interactions", Report([(category, $$"""{ "v" : {{value}} }""")]), "--where", clause, "--count");
        Assert.Equal(0, exit);
        said = error;
        return int.Parse(output, CultureInfo.InvariantCulture);
    }

    private string Values(string[] values, params string[] flags) =>
        Run(["values", Report([.. values.Select(v => ((string?)null, $$"""{ "v" : {{v}} }"""))]), "--path", "$.v", .. flags]).Output;

    /// <summary>A report of one scenario whose calls were answered with these bodies, in order.</summary>
    private string Report((string? Category, string Body)[] replies)
    {
        var interactions = replies.SelectMany((reply, n) => new[] { "Request", "Response" }.Select(type => new Dictionary<string, object?>
        {
            ["type"] = type,
            ["method"] = "Find",
            ["uri"] = "db:///app/loans",
            ["serviceName"] = "store",
            ["callerName"] = "Api",
            ["dependencyCategory"] = reply.Category,
            ["requestResponseId"] = $"00000000-0000-0000-0000-{n:D12}",
            ["traceId"] = "00000000-0000-0000-0000-0000000000aa",
            ["timestamp"] = "2026-12-27T10:00:00.0000000+00:00",
            ["statusCode"] = type == "Response" ? 200 : null,
            ["content"] = type == "Response" ? reply.Body : null
        }.Where(member => member.Value is not null).ToDictionary()));
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            formatVersion = 1,
            kronikolVersion = "5.35.2",
            features = new[] { new { name = "F", scenarios = new[] { new { id = "t0", stableId = "aaaaaaaaaaaaaaaa", name = "S", result = "Passed", httpInteractions = interactions } } } }
        }));
        return path;
    }

    private static (string Output, string Error, int Exit) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        return (output.ToString(), error.ToString(), exit);
    }
}
