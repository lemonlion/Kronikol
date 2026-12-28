using System.Globalization;
using System.Text.Json;
using Kronikol.Query;

namespace Kronikol.Tests.Tool;

/// <summary>
/// A comparison reads what a value says, whatever it is written in (#168, plans/TYPED_VALUES_PLAN.md). MongoDB, DynamoDB
/// and Protocol Buffers write amounts, ids and dates in types JSON has not got, and the query tool read only JSON's own:
/// until this release a clause over any other was answered wrongly, and in five cases of six with nothing said.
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
    [InlineData("""{ "$date" : { "$numberLong" : "8640000000000000" } }""", "$.v > 2026-12-27", 1)] // JavaScript's last date, in a year ISO 8601 cannot write
    [InlineData("""{ "$date" : { "$numberLong" : "-62135596800001" } }""", "$.v < 0001-01-01", 1)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v = 65A1B2C3D4E5F60718293A4B", 1)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v != 65a1b2c3d4e5f60718293a4b", 0)]
    [InlineData("""{ "$oid" : "650102030405060708091011" }""", "$.v > 5", 0)] // an id of digits alone is still an id
    [InlineData("""{ "$uuid" : "0f8fad5b-d9cb-469f-a165-70867728950e" }""", "$.v = 0f8fad5b-d9cb-469f-a165-70867728950e", 1)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v ~ oid", 0)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v !~ oid", 1)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v ~ 65a1", 1)]
    public void A_clause_reads_the_value_a_mongodb_wrapper_holds(string value, string clause, int calls) =>
        Assert.Equal(calls, Count(value, clause));

    [Theory]
    [InlineData("""{"N":"1000.50"}""", "$.v > 500", 1)]
    [InlineData("""{"N":"1000.50"}""", "$.v != 1000.5", 0)]
    [InlineData("""{"S":"Ready"}""", "$.v = ready", 1)]
    [InlineData("""{"S":"2026-12-27T09:41:43Z"}""", "$.v < 2099-01-01", 1)] // DynamoDB has no date: a string holds one
    [InlineData("""{"S":"1000.50"}""", "$.v = 1000.5", 1)]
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
    [InlineData("""{ "$date" : { "$numberLong" : 5 } }""")]
    [InlineData("""{ "$ref" : "1000.50" }""")]
    [InlineData("""{ "$gt" : 1000 }""")] // a filter's operator, not a value
    [InlineData("""{ "amount" : "1000.50" }""")]
    public void An_object_that_only_looks_like_a_wrapper_is_an_object(string value)
    {
        Assert.Equal(0, Count(value, "$.v > 500", out var said));
        Assert.Contains("1 value was not a number for --where \"$.v > 500\", and failed it ($.v is an object", said);
    }

    [Theory]
    [InlineData("""{"N":1000.50}""")]
    [InlineData("""{"S":5}""")]
    [InlineData("""{"BOOL":"true"}""")]
    [InlineData("""{"NULL":false}""")]
    [InlineData("""{"SS":["Ready"]}""")]
    [InlineData("""{"S":"Ready","N":"5"}""")]
    public void An_object_that_only_looks_like_an_attribute_is_an_object_to_dynamodb_too(string value)
    {
        Assert.Equal(1, Count(value, "$.v != Ready", out var said, "DynamoDB"));
        Assert.Contains("1 value was an object or an array for --where \"$.v != Ready\", and passed it ($.v is an object", said);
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
        Assert.Contains(clause.Contains("!=") ? "and passed it" : "and failed it", said);
        Assert.Equal(clause.Contains("!=") ? 0 : 1, Count(value, clause.Replace("$.v", "$.v." + member)));
    }

    [Fact]
    public void What_could_not_be_compared_is_named_by_the_first_of_its_kind()
    {
        // The way in is the first member that is a value, and not one that is an object again.
        Count("""{"meta":{"a":1},"id":5}""", "$.v = 5", out var said);
        Assert.Contains("1 value was not a number for --where \"$.v = 5\", and failed it ($.v is an object: name a member, such as $.v.id)", said);

        Count("""{"meta":{"a":1}}""", "$.v = Ready", out said);
        Assert.Contains("1 value was an object or an array for --where \"$.v = Ready\", and failed it ($.v is an object: name one of its members)", said);

        Count("{ }", "$.v = Ready", out said);
        Assert.Contains("($.v is an empty object)", said);
        Count("[]", "$.v = Ready", out said);
        Assert.Contains("($.v is an empty array)", said);
        Count("[1,2]", "$.v = Ready", out said);
        Assert.Contains("($.v is an array: $.v[*] reads each element)", said);
        Assert.Equal(1, Count("[1,2]", "$.v[*] = 2"));

        Count("""[{"a":1},{"b":[]}]""", "$.v[*] > 2026-01-01", out said);
        Assert.Contains("2 values were not dates for --where \"$.v[*] > 2026-01-01\", and failed it ($.v[*] is an object: name a member, such as $.v[*].a)", said);
    }

    // ─── What a string writes ──────────────────────────────────

    [Theory]
    [InlineData("\"1000.50\"", "$.v = 1000.5", 1)]
    [InlineData("\"1000.50\"", "$.v > 500", 1)]
    [InlineData("\"-3\"", "$.v < 0", 1)]
    [InlineData("\"2026-12-27T09:41:43.138Z\"", "$.v > 2026-12-27T09:41:43Z", 1)]
    [InlineData("\"2026-12-27T11:41:43.138+02:00\"", "$.v = 2026-12-27T09:41:43.138Z", 1)]
    [InlineData("\"2026-12-27T11:41:43.138+02:00\"", "$.v > 2026-12-27T10:00:00Z", 0)]
    [InlineData("\"2026-12-27 09:41:43.1380000\"", "$.v = 2026-12-27T09:41:43.138Z", 1)]
    [InlineData("\"2026-12-27\"", "$.v = 2026-12-27", 1)]
    [InlineData("\"2026-12-27T00:00:00Z\"", "$.v >= 2026-12-27", 1)]
    [InlineData("\"2026-12-27 11:41:43 +0200 SAST\"", "$.v = 2026-12-27T09:41:43Z", 1)]
    [InlineData("\"2026-12-27T11:41:43+02:00[Europe/Paris]\"", "$.v = 2026-12-27 09:41:43 UTC", 1)]
    public void A_bare_literal_reads_a_string_as_what_it_writes(string value, string clause, int calls) =>
        Assert.Equal(calls, Count(value, clause));

    [Theory]
    [InlineData("\"1000.50\"", "$.v = \"1000.5\"", 0)]
    [InlineData("\"600\"", "$.v > \"500\"", 1)]
    [InlineData("\"1000\"", "$.v > \"500\"", 0)]
    [InlineData("\"2026-12-27T11:41:43+02:00\"", "$.v = '2026-12-27T09:41:43Z'", 0)]
    public void A_quoted_literal_reads_a_string_as_text(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("1000", "$.v > \"500\"", 1)] // as it always did: only a string has no type of its own to go by
    [InlineData("1.0", "$.v = \"1\"", 1)]
    [InlineData("""{ "$numberDecimal" : "1000.50" }""", "$.v > \"500\"", 1)]
    [InlineData("""{ "$date" : "2026-12-27T09:41:43.138Z" }""", "$.v > \"2099-01-01\"", 0)]
    [InlineData("""{ "$date" : "2026-12-27T09:41:43.138Z" }""", "$.v = '2026-12-27T11:41:43.138+02:00'", 1)]
    public void A_typed_value_keeps_its_type_against_a_quoted_literal(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("200", "$.v < Ready")]
    [InlineData("200", "$.v >= \"1,000\"")]
    [InlineData("""{ "$numberDecimal" : "200" }""", "$.v < Ready")]
    [InlineData("""{ "$date" : "2027-01-05T00:00:00Z" }""", "$.v < 27/12/2026")]
    [InlineData("""{ "$date" : "2027-01-05T00:00:00Z" }""", "$.v > 2026-12")]
    [InlineData("true", "$.v > A")]
    [InlineData("null", "$.v > M")]
    public void A_value_that_is_no_text_is_not_ordered_against_text(string value, string clause)
    {
        // As text, 200 came before Ready and null after M, and nothing said that it was not the question.
        Assert.Equal(0, Count(value, clause, out var said));
        Assert.Contains($"1 value was not text, as the literal is, for --where \"{clause}\", and failed it", said);
    }

    [Theory]
    [InlineData("1000", "$.v = 1,000", 0, "1000")]
    [InlineData("1000", "$.v != $1,000.00", 1, "1000")]
    [InlineData("2000", "$.v > \"1,000\"", 0, "1000")]
    [InlineData("4173", "$.v = 4.173,00", 0, "4173")] // the later of a point and a comma is the decimal's
    [InlineData("1000", "$.v ~ 1,000", 0, "1000")]
    [InlineData("21000.5", "$.v !~ 1,000", 1, "1000")]
    [InlineData("\"1000.50\"", "$.v ~ 1,000", 0, "1000")] // a string that writes one is read as one, as it is for `=`
    [InlineData("\"1000\"", "$.v = 1,000", 0, "1000")]
    [InlineData("""{ "$numberDecimal" : "19.99" }""", "$.v = 19,99", 0, "19.99")]
    [InlineData("1000000", "$.v = 1_000_000", 0, "1000000")]
    [InlineData("1000", "$.v = €1.000,00", 0, "1000")]
    [InlineData("500", "$.v = £500", 0, "500")]
    [InlineData("1000", "$.v = €1.000", 0, "1000 or 1")] // only its writer knows which
    [InlineData("599.595", "$.v = €599.595", 0, "599595 or 599.595")]
    [InlineData("19.989999999999998", "$.v = $19.99", 0, "19.99")] // one double, as it is to 19.99
    [InlineData("-1234.5", "$.v = -$1,234.50", 0, "-1234.5")]
    [InlineData("-5", "$.v = $-5", 0, "-5")]
    [InlineData("1234.5", "$.v = 1.234,50 €", 0, "1234.5")]
    [InlineData("1234.5", "$.v = 1,234.50 USD", 0, "1234.5")]
    [InlineData("1234.5", "$.v = CHF 1'234.50", 0, "1234.5")]
    [InlineData("1000", "$.v = USD1,000", 0, "1000")]
    [InlineData("1000", "$.v = 1,000usd", 0, "1000")]
    [InlineData("1000", "$.v = US$1,000", 0, "1000")]
    [InlineData("1000", "$.v = R$ 1.000,00", 0, "1000")]
    [InlineData("1000", "$.v = 1 000", 0, "1000")]
    [InlineData("1234.5", "$.v = 1’234,50", 0, "1234.5")]
    [InlineData("1234.567", "$.v = 1234,567", 0, "1234.567")] // four digits are no group
    [InlineData("1234567890", "$.v = 1,234,567,890", 0, "1234567890")]
    [InlineData("0.5", "$.v = $.50", 0, "0.5")]
    [InlineData("1234.567", "$.v = $1,234.567", 0, "1234.567")]
    [InlineData("1000000", "$.v = 1.000.000", 0, "1000000")]
    [InlineData("100000", "$.v = 1,00,000", 0, "100000")] // a lakh
    [InlineData("0.5", "$.v = 0,500", 0, "0.5")] // no group begins with a zero
    [InlineData("1000", "$.v = \"1,000\"", 0, "1000")] // quotes make no text of a number
    public void A_number_written_with_separators_is_text_and_a_clause_that_misses_for_it_says_so(string value, string clause, int calls, string written)
    {
        // grep --number reads 4,173.00, so a clause is asked with it, and answered 0 with nothing said.
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Equal($"1 value is a number, and the literal of --where \"{clause}\" is text: write it {written} to compare them", said.Trim());
    }

    [Fact]
    public void An_amount_with_the_code_of_a_currency_is_one_in_any_of_the_most_traded()
    {
        foreach (var code in "USD EUR GBP JPY CHF CAD AUD NZD CNY INR SEK NOK DKK PLN CZK HUF ZAR BRL MXN SGD HKD KRW ILS AED".Split(' '))
            foreach (var literal in new[] { $"{code} 1,000", $"1,000{code.ToLowerInvariant()}" })
            {
                Assert.Equal(0, Count("1000", $"$.v = {literal}", out var said));
                Assert.Contains("write it 1000 to compare them", said);
            }
    }

    [Theory]
    [InlineData("$.v > 1,000", "1000")]
    [InlineData("$.v <= 4.173,00", "4173")]
    [InlineData("$.v >= $19.99", "19.99")]
    [InlineData("$.v < 1,234.50 USD", "1234.5")]
    [InlineData("$.v > €599.595", "599595 or 599.595")]
    public void An_ordering_against_a_number_written_with_separators_is_refused_with_what_to_write(string clause, string written)
    {
        // Against text it was text, where "N/A" comes after every number and "10,000" before "9,000".
        var (_, error, exit) = Run("interactions", Report(("MongoDB", """{ "v" : "N/A" }""")), "--where", clause);

        Assert.Equal(2, exit);
        Assert.Contains($"which is text here; write it {written} to compare numbers, or quote it to compare text", error);
    }

    [Theory]
    [InlineData("200", "$.v = 1,000", 0)] // which is right of the number too
    [InlineData("\"9,000\"", "$.v > \"10,000\"", 1)] // quoted, the text was asked for
    [InlineData("5", "$.v = try 5", 0)]
    [InlineData("\"1000\"", "$.v = \"1,000\"", 0)] // two texts
    [InlineData("123", "$.v = 1.2.3", 0)] // a version
    [InlineData("5", "$.v = 5 apples", 0)]
    [InlineData("5", "$.v = ABC5", 0)] // a code of something
    [InlineData("1234.5", "$.v = 1.234.5", 0)]
    [InlineData("\"4,173.00\"", "$.v = 4,173.00", 1)] // a string that writes it so
    [InlineData("\"Ready\"", "$.v != 1,000", 1)]
    [InlineData("1000", "$.v = 1,00,0", 0)] // no number to anybody
    [InlineData("5", "$.v ~ 1,000", 0)]
    [InlineData("\"1000\"", "$.v ~ \"1,000\"", 0)]
    public void And_says_nothing_where_it_answers_the_same(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("\"Shipped\"", "$.v > Ready", 1)]
    [InlineData("""{ "$oid" : "65a1b2c3d4e5f60718293a4b" }""", "$.v > 65a0", 1)]
    [InlineData("200", "$.v = Ready", 0)]
    [InlineData("null", "$.v != M", 1)]
    public void Text_is_ordered_against_text_and_anything_can_differ_from_it(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Fact]
    public void A_string_that_could_not_be_read_as_the_literal_is_says_how_to_compare_its_text()
    {
        Assert.Equal(0, Count("\"soon\"", "$.v > 2026-12-27", out var said));
        Assert.Contains("1 value was not a date for --where \"$.v > 2026-12-27\", and failed it; quote the literal to compare text", said);
        // Which is no help with a null, and with an object the way into it is.
        Count("null", "$.v > 2026-12-27", out said);
        Assert.DoesNotContain("quote the literal", said);
        Count("[\"soon\",{\"a\":1}]", "$.v[*] > 5", out said);
        Assert.Contains("2 values were not numbers for --where \"$.v[*] > 5\", and failed it ($.v[*] is an object: name a member, such as $.v[*].a)", said);
        Assert.DoesNotContain("quote the literal", said);
    }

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
        // An ordering says so whatever it answers: as text "600" and "1000" order otherwise.
        Assert.Equal(1, Count("[\"3\",\"600\"]", "$.v[*] > 500", out said));
        Assert.Contains("2 strings were read as the numbers they write for --where \"$.v[*] > 500\"", said);
    }

    [Theory]
    [InlineData("\"07700900000\"")] // a phone number
    [InlineData("\"1234e567\"")] // a hash
    [InlineData("\"1,000\"")]
    [InlineData("\"+5\"")]
    [InlineData("\"5.\"")]
    [InlineData("\" 5\"")]
    [InlineData("\"\"")]
    [InlineData("\"-\"")]
    [InlineData("\"Ready\"")]
    [InlineData("true")]
    [InlineData("null")]
    public void What_writes_no_amount_is_counted_and_not_ordered(string value)
    {
        Assert.Equal(0, Count(value, "$.v > 4", out var said));
        Assert.Contains("1 value was not a number for --where \"$.v > 4\", and failed it", said);
        Assert.Equal(0, Count(value, "$.v > 2026-01-01", out said));
        Assert.Contains("1 value was not a date for --where \"$.v > 2026-01-01\", and failed it", said);
    }

    // ─── A time with no zone ───────────────────────────────────

    [Theory]
    [InlineData("\"2026-12-27T09:41:43\"", "$.v > 2026-12-27T09:00:00Z", "1 time had no zone and was read as UTC for --where")]
    [InlineData("\"2026-12-27T09:41:43\"", "$.v > 2026-12-27T11:00:00+02:00", "1 time had no zone and was read as UTC for --where")]
    [InlineData("\"2026-12-27T09:41:43Z\"", "$.v > 2026-12-27T09:00:00", "the time of --where \"$.v > 2026-12-27T09:00:00\" has no zone and was read as UTC")]
    [InlineData("""{ "$date" : "2026-12-27T09:41:43Z" }""", "$.v > 2026-12-27T09:00:00", "has no zone and was read as UTC")]
    [InlineData("\"2026-12-27T01:00:00+02:00\"", "$.v < 2026-12-27", "the day of --where \"$.v < 2026-12-27\" has no zone and was read as UTC")] // the 27th there, and the 26th in UTC
    [InlineData("\"2026-12-26T20:00:00-05:00\"", "$.v >= 2026-12-27", "the day of --where \"$.v >= 2026-12-27\" has no zone and was read as UTC")]
    [InlineData("\"2026-12-27T00:00:00+02:00\"", "$.v != 2026-12-27", "the day of --where \"$.v != 2026-12-27\" has no zone and was read as UTC")]
    [InlineData("\"2026-12-27\"", "$.v > 2026-12-27T01:00:00+02:00", "1 time had no zone and was read as UTC for --where")]
    public void A_time_read_as_utc_is_said_where_its_zone_could_decide(string value, string clause, string note)
    {
        Assert.Equal(1, Count(value, clause, out var said));
        Assert.Contains(note, said);
    }

    [Theory]
    [InlineData("\"2026-12-27T09:41:43\"", "$.v < 2099-01-01T00:00:00Z")] // no zone there is could move it that far
    [InlineData("\"2026-12-27T09:41:43\"", "$.v > 2026-12-27T09:00:00")] // neither has one
    [InlineData("\"2026-12-27T09:41:43Z\"", "$.v >= 2026-12-27")]
    [InlineData("\"2026-12-27T15:00:00+02:00\"", "$.v >= 2026-12-27")] // on that day there and in UTC
    [InlineData("\"2026-12-27\"", "$.v < 2026-12-27T09:00:00Z")]
    public void A_time_whose_zone_could_not_decide_is_not_mentioned(string value, string clause)
    {
        Assert.Equal(1, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("\"2026-12-27T09:41:43Z\"", "$.v = 2026-12-27", 0, "; ~ finds the whole day")]
    [InlineData("\"2026-12-27T09:41:43Z\"", "$.v != 2026-12-27", 1, "; ~ finds the whole day")]
    [InlineData("""{ "$date" : "2026-12-27T00:00:00.001Z" }""", "$.v > 2026-12-27", 1, "")]
    [InlineData("\"2026-12-27T23:59:59\"", "$.v <= 2026-12-27", 0, "")]
    [InlineData("\"2026-12-27T23:00:00-05:00\"", "$.v = 2026-12-27", 0, "; ~ finds the whole day")] // the 28th in UTC, and the 27th to whoever reads it
    [InlineData("\"2026-12-27T19:30:00-05:00\"", "$.v <= 2026-12-27", 0, "")]
    public void A_time_on_the_day_of_a_clause_is_said_where_the_whole_day_would_answer_otherwise(string value, string clause, int calls, string way)
    {
        // `= 2026-12-27` asks for the day as often as for its midnight, and answered 0 with nothing said.
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Equal($"1 time fell on the day of --where \"{clause}\", which was read as the midnight it begins with{way}", said.Trim());
        Assert.Equal(1, Count(value, "$.v ~ 2026-12-27"));
    }

    [Theory]
    [InlineData("\"2026-12-27T00:00:00Z\"", "$.v = 2026-12-27")] // its midnight
    [InlineData("\"2026-12-27\"", "$.v = 2026-12-27")]
    [InlineData("\"2026-12-28T00:00:00Z\"", "$.v > 2026-12-27")] // the next day's
    [InlineData("\"2026-12-26T23:59:59Z\"", "$.v <= 2026-12-27")]
    [InlineData("\"2026-12-28T01:00:00+02:00\"", "$.v != 2026-12-27")] // the 27th in UTC, and no 27th that ~ would find
    [InlineData("\"2026-12-27T09:41:43Z\"", "$.v > 2026-12-27T00:00:00Z")] // a literal that says which moment
    public void A_time_on_another_day_or_a_clause_with_a_time_says_nothing_of_the_day(string value, string clause)
    {
        Assert.Equal(1, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    // ─── What was right and must stay ──────────────────────────

    [Theory]
    [InlineData("""{"code":"X"}""", "$.v != null", 1)]
    [InlineData("""{"code":"X"}""", "$.v != NULL", 1)]
    [InlineData("""{"code":"X"}""", "$.v = null", 0)]
    [InlineData("[1,2]", "$.v != null", 1)]
    [InlineData("null", "$.v = null", 1)]
    [InlineData("true", "$.v = true", 1)]
    [InlineData("\"07700900000\"", "$.v = 07700900000", 1)]
    [InlineData("\"1234e567\"", "$.v = 1234e567", 1)]
    [InlineData("\"Ready\"", "$.v != 5", 1)]
    [InlineData("\"Ready\"", "$.v > apple", 1)]
    [InlineData("\"2026-12-27T09:41:43Z\"", "$.v > 2026-12", 1)] // no whole date, so text, and ISO 8601 orders as text
    [InlineData("""{"code":"X"}""", "$.v ~ x", 1)] // a substring of what the body writes
    [InlineData("[1,2]", "$.v !~ 3", 1)]
    public void A_question_the_value_can_answer_is_answered_with_nothing_said(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("[]", "$.v = []", 1)]
    [InlineData("{ }", "$.v = {}", 1)] // Kronikol's MongoDB notes write an empty filter this way
    [InlineData("[1]", "$.v != []", 1)]
    [InlineData("{ }", "$.v = \"{ }\"", 1)] // quotes for the shell's sake
    [InlineData("""{"a":1,"b":[1,2]}""", """$.v = { "b" : [1, 2], "a" : 1.0 }""", 1)]
    [InlineData("""["EUR"]""", """$.v = ["eur"]""", 1)] // text ignores case here as everywhere
    [InlineData("""["EUR"]""", """$.v = ["GBP"]""", 0)]
    [InlineData("\"[]\"", "$.v = []", 1)] // a string that writes it
    [InlineData("5", "$.v = [5]", 0)]
    [InlineData("""{ "$numberDecimal" : "1000.50" }""", """$.v = { "$numberDecimal" : "1000.50" }""", 1)] // as `values` prints it
    [InlineData("""{ "$numberDecimal" : "1000.50" }""", """$.v != {"$numberDecimal":"1000.50"}""", 0)]
    [InlineData("1000.50", """$.v = { "$numberDecimal" : "1000.50" }""", 0)] // the type is part of that literal
    public void An_object_or_an_array_is_compared_as_json_with_a_literal_that_is_one(string value, string clause, int calls)
    {
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("""$.v > { "$numberDecimal" : "500" }""")]
    [InlineData("$.v <= []")]
    public void An_ordering_against_an_object_or_an_array_is_refused(string clause)
    {
        // As text, `{` comes after every letter and digit, so the answer was about punctuation.
        var (_, error, exit) = Run("interactions", Report(("MongoDB", """{ "v" : 1000 }""")), "--where", clause);

        Assert.Equal(2, exit);
        Assert.Contains("cannot order anything against an object or an array; compare one value of it, in", error);
    }

    [Theory]
    [InlineData("$.v > null")] // asked of a date, whether there is one: as text it is before the word, so 0
    [InlineData("$.v >= TRUE")]
    [InlineData("$.v < false")]
    public void An_ordering_against_null_or_a_flag_is_refused(string clause)
    {
        var (_, error, exit) = Run("interactions", Report(("MongoDB", """{ "v" : "2026-12-27T09:41:43Z" }""")), "--where", clause);

        Assert.Equal(2, exit);
        Assert.Contains($"cannot order anything against {clause.Split(' ')[2]}; = and != compare with it, in", error);
        Assert.Equal(1, Count("\"zebra\"", "$.v > \"null\"")); // quoted, it is a word
    }

    // ─── What a clause says ────────────────────────────────────

    [Theory]
    [InlineData("The email already exists", "$.v ~ already exists", 1)] // read as `$.v ~ already` and no operator but exists
    [InlineData("The email already exists", "$.v = The email already exists", 1)]
    [InlineData("The email is new", "$.v !~ already exists", 1)]
    [InlineData("The email is new", "$.v exists", 1)]
    [InlineData("The email is new", "$.w !exists", 1)]
    [InlineData("", "$.v = \"\"", 1)]
    [InlineData("x", "$.v != ''", 1)]
    public void A_literal_is_all_that_follows_the_operator(string text, string clause, int calls) =>
        Assert.Equal(calls, Count(JsonSerializer.Serialize(text), clause));

    [Theory]
    [InlineData("$.v = 5 AND $.w = 6")]
    [InlineData("$.v > 5 and req:$.w exists")]
    [InlineData("$.v = \"a\" || $['w'] = \"b\"")]
    [InlineData("$.v ~ a OR $[0] = 6")]
    [InlineData("$.v exists AND $.w = 6")]
    [InlineData("$.v = 5 AND NOT $.w = 6")]
    [InlineData("($.v = 5) AND ($.w = 6)")]
    [InlineData("$.v = 5 && !($.w = 6)")]
    [InlineData("$.v = 5 AND NOT($.w = 6)")]
    [InlineData("$.v = 5 AND($.w = 6)")]
    [InlineData("($.v = 5)AND($.w = 6)")]
    [InlineData("$.v = 5&&$.w = 6")]
    [InlineData("$.v = 5 AND req: $.w = 7")]
    [InlineData("$.v = 'x'AND $.w = 'y'")]
    [InlineData("$.v = \"x\"AND $.w = \"y\"")]
    [InlineData("$.v = 5 AND ( $.w = 6 )")]
    [InlineData("$.v = 5 && ! $.w = 6")]
    [InlineData("$.v = 5, $.w = 6")]
    [InlineData("$.v = 5 AND exists $.w")]
    [InlineData("$['v'] exists AND w = 6")]
    [InlineData("$['v'] exists AND ['w'] = 6")]
    [InlineData("$['v'] !exists AND w exists")]
    [InlineData("v exists AND w = 6")] // which read a key named `v exists AND w`
    [InlineData("v exists and w exists")]
    [InlineData("$.v !exists || w = 6")]
    public void A_second_comparison_in_a_clause_is_refused(string clause)
    {
        // All of it was the first one's literal, which nothing equals: 0, with nothing said.
        var (_, error, exit) = Run("interactions", Report(("MongoDB", """{ "v" : 5, "w" : 6 }""")), "--where", clause);

        Assert.Equal(2, exit);
        Assert.Contains("one comparison to a --where", error);
        Assert.Contains("repeat it for AND", error);
        Assert.Contains("quote the literal", error);
    }

    [Theory]
    [InlineData("$.v exists = true")]
    [InlineData("$['v'] !exists = 5")]
    [InlineData("$.v EXISTS = true")]
    public void Exists_takes_no_literal(string clause)
    {
        var (_, error, exit) = Run("interactions", Report(("MongoDB", """{ "v" : 5 }""")), "--where", clause);

        Assert.Equal(2, exit);
        Assert.Contains($"exists takes no literal, in \"{clause}\"", error);
        // A key may hold the word, or be it.
        Assert.Equal(1, Count("""{"it exists":5}""", "$.v['it exists'] = 5"));
        Assert.Equal(1, Count("""{"it exists now":5}""", "$.v['it exists now'] = 5"));
        Assert.Equal(1, Count("""{"exists":5}""", "$.v.exists = 5"));
    }

    [Theory]
    [InlineData("v != 9 AND w == 1", "9 AND w == 1", 1)]
    [InlineData("v != 9 AND w=1", "9 AND w=1", 1)]
    [InlineData("v = 5 AND w <> 6", "5 AND w <> 6", 0)]
    [InlineData("v = 5 AND w is null", "5 AND w is null", 0)]
    [InlineData("v = 5 and req: w = 6", "5 and req: w = 6", 0)]
    [InlineData("$.v = 5 AND ['w x'] = 6", "5 AND ['w x'] = 6", 0)]
    [InlineData("v = 5 or 6", "5 or 6", 0)]
    [InlineData("v = 5 AND w = 6", "5 AND w = 6", 0)]
    [InlineData("v != 5 AND w = 6", "5 AND w = 6", 1)]
    [InlineData("v > 4 and w = 6", "4 and w = 6", 0)]
    [InlineData("v = 5 AND NOT w = 6", "5 AND NOT w = 6", 0)]
    [InlineData("v = 5 AND (w = 6)", "5 AND (w = 6)", 0)]
    [InlineData("v = 5 && w exists", "5 && w exists", 0)]
    [InlineData("v = 5 || w = 6", "5 || w = 6", 0)]
    [InlineData("v = (5)AND w = 6", "(5)AND w = 6", 0)]
    [InlineData("v = '5'AND w = '6'", "'5'AND w = '6'", 0)]
    [InlineData("v = \"5\"AND w = \"6\"", "\"5\"AND w = \"6\"", 0)]
    [InlineData("v !~ 5 or req:w[0].x >= 6", "5 or req:w[0].x >= 6", 1)]
    [InlineData("v = \"5\" AND w = \"6\"", "\"5\" AND w = \"6\"", 0)]
    public void A_second_comparison_with_no_dollar_may_be_text_so_it_is_said(string clause, string literal, int calls)
    {
        // A path needs no `$`, so this is asked as often, and what follows the operator may be a statement of SQL. All of it
        // was compared, which answered 0 with nothing said.
        var (output, said, exit) = Run("interactions", Report(("MongoDB", """{ "v" : 5, "w" : 6 }""")), "--where", clause, "--count");

        Assert.Equal((0, calls.ToString(CultureInfo.InvariantCulture)), (exit, output.Trim()));
        Assert.Contains($"one comparison to a --where, and the literal of \"{clause}\" is all of {literal}: repeat --where for AND, or run the command again for OR", said);
    }

    [Theory]
    [InlineData("WHERE a = 1 AND b = 2", "$.v = WHERE a = 1 AND b = 2", 1)] // it was text
    [InlineData("WHERE a = 1 AND b = 2", "$.v ~ a = 1 AND b = 2", 1)]
    [InlineData("WHERE a = 1 AND b = 2", "$.v != WHERE a = 1 AND b = 2", 0)]
    [InlineData("WHERE a = 1 AND b = 2", "$.v !~ a = 1 AND b = 2", 0)]
    [InlineData("salt and pepper", "$.v = salt and pepper", 1)]
    [InlineData("salt", "$.v = sand order", 0)] // no word of its own
    [InlineData("a", "$.v = \"a AND b = 2\"", 0)]
    public void And_nothing_is_said_of_text_that_was_met_or_quoted_or_joins_nothing(string text, string clause, int calls)
    {
        Assert.Equal(calls, Count(JsonSerializer.Serialize(text), clause, out var said));
        Assert.Empty(said);
    }

    [Theory]
    [InlineData("a AND $.b", "$.v = \"a AND $.b\"")] // quoted, it is text
    [InlineData("salt and pepper", "$.v = salt and pepper")]
    [InlineData("WHERE a = 1 AND b = $1", "$.v = WHERE a = 1 AND b = $1")]
    [InlineData("Buy 1 and $.99 for the next", "$.v = Buy 1 and $.99 for the next")] // a price, and no path
    [InlineData("a brand $.x", "$.v = a brand $.x")]
    public void A_literal_may_hold_the_word(string text, string clause) =>
        Assert.Equal(1, Count(JsonSerializer.Serialize(text), clause));

    [Theory]
    [InlineData("$.v['a = b'] = 5")]
    [InlineData("$.v['a = b'] > 4")]
    [InlineData("$.v['a = b'] exists")]
    [InlineData("$.v['it's'] = 6")]
    [InlineData("$.v['a, $.b'] = 7")]
    [InlineData("$.v['file exists'] = true")]
    public void A_key_may_hold_an_operator_or_a_quote(string clause) =>
        Assert.Equal(1, Count("""{"a = b":5,"it's":6,"a, $.b":7,"file exists":true}""", clause));

    [Fact]
    public void A_key_that_would_end_a_clauses_path_is_printed_as_a_clause_reads_it()
    {
        Count("""{"a = b":{"$numberInt":"5"}}""", "$.v > 4", out var said);
        Assert.Contains("($.v is an object: name a member, such as $.v['a = b'])", said);
        var (output, _, _) = Run("body", Report(("MongoDB", """{"file exists":true,"Full Name":"A B"}""")), "s0/i1", "--keys");
        Assert.Contains("$['file exists']", output);
        Assert.Contains("$.Full Name", output); // which ends nothing
        // Typed bare, it is told from an `exists` that was given a literal.
        var (_, error, exit) = Run("interactions", Report(("MongoDB", """{"file exists":true}""")), "--where", "$.file exists = true");
        Assert.Equal(2, exit);
        Assert.Contains("a key that holds the word is written ['file exists']", error);
    }

    [Theory]
    [InlineData("$.v['a','b'] = 5")] // JSONPath's union, which read as one key would miss and say nothing
    [InlineData("$.v['a', 'b'] exists")]
    [InlineData("$.v['a exists")]
    [InlineData("$.v['a' = 5")]
    public void A_bracket_holds_one_key(string clause)
    {
        var (_, error, exit) = Run("interactions", Report(("MongoDB", """{ "v" : { "a" : 5 } }""")), "--where", clause);

        Assert.Equal(2, exit);
        Assert.Contains("['", error);
    }

    [Theory]
    [InlineData("$.v =")]
    [InlineData("$.v = ")]
    [InlineData("= 5")]
    [InlineData("$.v")]
    public void A_clause_that_lacks_a_part_is_refused(string clause) =>
        Assert.Equal(2, Run("interactions", Report(("MongoDB", """{ "v" : 1 }""")), "--where", clause).Exit);

    [Fact]
    public void Every_path_the_tool_prints_reads_back_the_value_it_was_printed_for()
    {
        // Three keys to an object, made of the characters a path is written with, and of what ends one in a clause.
        var random = new Random(168);
        for (var i = 0; i < 300; i++)
        {
            var body = JsonSerializer.Serialize(Any(0));
            using var document = JsonDocument.Parse(body);
            foreach (var line in PathEngine.PathsContaining(body, "leaf"))
            {
                var at = line.LastIndexOf(" = leaf", StringComparison.Ordinal);
                Assert.True(PathEngine.TryParse(line[..at], out var segments, out var error), $"{line}: {error}");
                var (path, value) = Assert.Single(PathEngine.SelectAll(document.RootElement, segments));
                Assert.Equal(line, $"{path} = {value.Element.GetString()}");
                Assert.True(WhereClause.TryParse(line, out var clause, out error), $"{line}: {error}");
                Assert.True(clause!.Evaluate(document.RootElement, category: null), line);
            }
        }

        object Any(int depth) => depth == 3 || random.Next(4) == 0 ? "leaf" + random.Next(1000)
            : random.Next(3) == 0 ? Enumerable.Range(0, 3).Select(_ => Any(depth + 1)).ToArray()
            : Enumerable.Range(0, 3).Select(_ => Key()).Distinct().ToDictionary(key => key, _ => Any(depth + 1));

        string Key()
        {
            var key = string.Concat(Enumerable.Range(0, random.Next(5)).Select(_ => random.Next(4) == 0
                ? new[] { " = ", " >", " !~ ", " exists", " EXISTS now", " !exists", "exists", ", $", " and $" }[random.Next(9)]
                : "ab$.[*]'() 0"[random.Next(12)].ToString()));
            return key.Contains("']") ? "a" : key; // the one pair that ends a quoted key
        }
    }

    // ─── Exactly ───────────────────────────────────────────────

    [Theory]
    [InlineData("9007199254740993", "$.v = 9007199254740992", 0)]
    [InlineData("9007199254740993", "$.v > 9007199254740992", 1)]
    [InlineData("1234567890123456789", "$.v = 1234567890123456780", 0)]
    [InlineData("1e400", "$.v < 2e400", 1)]
    [InlineData("1E0", "$.v = 1.0", 1)]
    [InlineData("-0", "$.v = 0", 1)]
    [InlineData("0.1", "$.v = .1", 1)]
    [InlineData("5", "$.v = +5.", 1)]
    public void Two_numbers_compare_by_their_digits(string value, string clause, int calls) => Assert.Equal(calls, Count(value, clause));

    [Theory]
    [InlineData("19.989999999999998", "$.v = 19.99", 1)]
    [InlineData("19.989999999999998", "$.v != 19.99", 0)]
    [InlineData("19.989999999999998", "$.v >= 19.99", 1)]
    [InlineData("19.989999999999998", "$.v < 19.99", 0)]
    [InlineData("19.99", "$.v = 19.989999999999998", 1)]
    [InlineData("5E-324", "$.v = 4.9E-324", 1)] // one double as .NET and as Java write it, with no point in the first
    [InlineData("5e-324", "$.v = 4.9E-324", 1)]
    [InlineData("1.9989999999999998E+1", "$.v = \"19.99\"", 1)]
    [InlineData("""{ "$numberDouble" : "19.989999999999998" }""", "$.v = 19.99", 1)]
    [InlineData("9007199254740993.0", "$.v = 9007199254740992", 1)] // with a point it is a double, whatever wrote it
    [InlineData("19.98", "$.v = 19.99", 0)]
    [InlineData("""{ "$numberDecimal" : "19.989999999999998" }""", "$.v = 19.99", 0)] // a decimal is its digits
    [InlineData("\"19.989999999999998\"", "$.v = 19.99", 0)]
    [InlineData("1e400", "$.v = 2e400", 0)] // past the largest double, and below the smallest
    [InlineData("1e-400", "$.v = 0", 0)]
    public void A_fraction_in_json_is_the_double_it_was_written_from(string value, string clause, int calls)
    {
        // 17 digits of the double of 19.99, as MongoDB.Driver 3.x writes it: four in five amounts of two decimals read so.
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
    }

    [Fact]
    public void A_number_with_an_exponent_past_all_reason_is_still_compared()
    {
        Assert.Equal(1, Count("[1e99999999999]", "$.v = [1e99999999999]"));
        Assert.Equal(0, Count("[1e99999999999]", "$.v = [1]"));
        Assert.Equal(1, Count("1e99999999999", "$.v > 5"));
        var output = Run("diff", Report((null, """{"a":1e99999999999,"b":[1e99999999999]}"""), (null, """{"a":2e99999999999,"b":[1e99999999999]}""")), "s0/i1", "s0/i3").Output;
        Assert.Contains("$.a: 1e99999999999 → 2e99999999999", output);
        Assert.DoesNotContain("$.b", output);
    }

    // ─── The other readers ─────────────────────────────────────

    [Fact]
    public void Stats_reads_the_same_numbers_and_says_which_were_text()
    {
        var output = Values(["""{ "$numberDecimal" : "250.00" }""", "\"1000.50\"", "75000.25", "\"Ready\""], "--stats");

        Assert.Contains("count 3 · absent 0 · non-numeric 1 · distinct 3", output);
        Assert.Contains("min 250 (s0/i1) · median 1000.5 · max 75000.25 (s0/i5) · sum 76250.75 · mean 25416.9167", output);
        Assert.Contains("1 of the numbers was written as text", output);
        Assert.DoesNotContain("written as text", Values(["1", "2"], "--stats"));
        Assert.Contains("2 of the numbers were written as text", Values(["\"1\"", "\"2\""], "--stats"));
        // One double in the digits of three writers, and a decimal beside it.
        Assert.Contains("count 4 · absent 0 · non-numeric 0 · distinct 2", Values(["19.99", "19.989999999999998", "1.9989999999999998E+1", "19.98"], "--stats"));
        // A whole number is its digits, whoever wrote it.
        Assert.Contains("distinct 1", Values(["1234567890123456789.0", "1234567890123456789"], "--stats"));
        Assert.Contains("distinct 2", Values(["1.2345678901234568E18", "1234567890123456789"], "--stats"));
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
        Assert.Contains("sum 2469135780246913579", ids);
        Assert.Contains("sum 0.3 · mean 0.15", Values(["0.1", "0.2"], "--stats"));
        Assert.Contains("sum -1 · mean -0.3333", Values(["-2", "0", "1"], "--stats"));
        Assert.Contains("sum 0 · mean 0", Values(["-1", "1"], "--stats"));
        Assert.Contains("max 2E+300 (s0/i3) · sum 3E+300", Values(["1e300", "2e300"], "--stats")); // past what a decimal holds
    }

    [Fact]
    public void Values_counts_two_values_alike_in_their_first_sixty_characters_as_two()
    {
        // Two duplicate-key messages that name different keys were one row, ×3.
        var alike = new string('x', 80);
        var output = Values([$"\"{alike}1\"", $"\"{alike}2\"", $"\"{alike}2\""]);

        Assert.Contains("2 values", output);
        Assert.Matches(@"×2\s+s0/i3, s0/i5", output);
        Assert.Contains("2 values", Values(["\"a b\"", "\"a  b\""]));
        // The spaces a writer puts between the parts of an object are no part of it.
        Assert.Contains("1 values", Values(["""{"a":1,"b":[1,2]}""", """{ "a" : 1, "b" : [ 1, 2 ] }"""]));
    }

    [Fact]
    public void Keys_shows_a_wrapper_as_one_value_with_its_type()
    {
        var output = Run("body", Report(("MongoDB", """{ "a" : { "b" : { "At" : { "$date" : "2026-12-27T09:41:43.138Z" }, "Id" : { "$oid" : "65a1b2c3d4e5f60718293a4b" } } } }""")), "s0/i1", "--keys").Output;

        Assert.Contains("$.a.b.At  date = 2026-12-27T09:41:43.138Z", output);
        Assert.Contains("$.a.b.Id  objectId = 65a1b2c3d4e5f60718293a4b", output);
    }

    [Fact]
    public void Keys_names_an_object_that_holds_nothing()
    {
        // A find with no filter: the view said nothing of `filter`, as if the command had none.
        var output = Run("body", Report(("MongoDB", """{ "filter" : { }, "limit" : 5 }""")), "s0/i1", "--keys").Output;

        Assert.Contains("$.filter  object (0 keys)", output);
        Assert.Contains("$.limit  number = 5", output);
    }

    [Fact]
    public void Keys_shows_a_dynamodb_attribute_as_one_value_in_a_dynamodb_call()
    {
        const string item = """{"Item":{"price":{"N":"1000.50"},"name":{"S":"Ready"},"gone":{"NULL":true},"list":{"L":[]}}}""";
        var report = Report(("DynamoDB", item));
        var address = System.Text.RegularExpressions.Regex.Match(Run("http", report, "s0/i1").Output, "b:[0-9a-f]+").Value;

        foreach (var output in new[] { Run("http", report, "s0/i1", "--keys").Output, Run("body", report, "s0/i1", "--keys").Output, Run("body", report, address, "--keys").Output })
        {
            Assert.Contains("$.Item.price  number = 1000.50", output);
            Assert.Contains("$.Item.name  string = Ready", output);
            Assert.Contains("$.Item.gone  null = null", output);
            Assert.Contains("$.Item.list.L[]  array (0)", output);
        }
        Assert.Contains("$.Item.price.N  string = 1000.50", Run("http", Report(("CosmosDB", item)), "s0/i1", "--keys").Output);
    }

    [Theory]
    [InlineData("1234567890123456789", "$.v = 1.2345678901234568E18", 1)]
    [InlineData("1234567890123456789", "$.v != 1.2345678901234568E18", 0)]
    [InlineData("1234567890123456789", "$.v >= 1.2345678901234568E18", 1)]
    [InlineData("1234567890123456789", "$.v > 1.2345678901234568E18", 0)]
    [InlineData("""{ "$numberLong" : "1234567890123456789" }""", "$.v = 1234567890123456780.0", 1)]
    [InlineData("1234567890123456789", "$.v = 1.2345678901234E18", 0)] // another double
    [InlineData("""{ "$numberDecimal" : "1234567890123456789.5" }""", "$.v = 1.2345678901234568E18", 0)] // a decimal is its digits
    [InlineData("0", "$.v = 1e-400", 0)] // nearer to zero than any double but zero
    public void A_literal_written_as_a_double_finds_the_whole_number_it_rounds(string value, string clause, int calls)
    {
        // As `grep --number` does, and as 5.37.0 did, which compared every two numbers as doubles.
        Assert.Equal(calls, Count(value, clause, out var said));
        Assert.Empty(said);
        Assert.Equal(0, Count("1" + new string('0', 400), "$.v = 2e400")); // two numbers past the largest double are two
    }

    [Fact]
    public void A_number_search_tells_two_long_ids_apart()
    {
        // One part in a billion of a 19-digit id is a billion other ids.
        var report = Report((null, """{"id":1234567890123456789}"""), (null, """{"id":1234567890123456780}"""), (null, """{"id":"1234567890123456789"}"""), (null, """{"at":1798364503}"""));

        Assert.Equal("2", Run("grep", report, "1234567890123456789", "--number", "--in", "bodies", "--count").Output.Trim());
        Assert.Equal("0", Run("grep", report, "1798364504", "--number", "--in", "bodies", "--count").Output.Trim());
        Assert.Equal("1", Run("grep", report, "1798364504", "--number", "--in", "bodies", "--count", "--tolerance", "1").Output.Trim());
        // Written with an exponent it is a double, and names every whole number that double stands for, as a clause has it.
        var asDouble = Report((null, """{"id":1.2345678901234568E18}"""));
        Assert.Equal("1", Run("grep", asDouble, "1234567890123456789", "--number", "--in", "bodies", "--count").Output.Trim());
        Assert.Equal("1", Run("interactions", asDouble, "--where", "$.id = 1234567890123456789", "--count").Output.Trim());
        Assert.Equal("0", Run("grep", asDouble, "1234567890999999999", "--number", "--in", "bodies", "--count").Output.Trim());
        // A fraction a double could not hold is still the number that was meant.
        Assert.Contains("(≈ 0.3)", Run("grep", Report((null, """{"rate":0.30000000000000004}""")), "0.3", "--number", "--in", "bodies").Output);
    }

    // ─── Fixture ───────────────────────────────────────────────

    private int Count(string value, string clause, string category = "MongoDB") => Count(value, clause, out _, category);

    private int Count(string value, string clause, out string said, string category = "MongoDB")
    {
        var (output, error, exit) = Run("interactions", Report((category, $$"""{ "v" : {{value}} }""")), "--where", clause, "--count");
        Assert.True(exit == 0, error);
        said = error;
        return int.Parse(output, CultureInfo.InvariantCulture);
    }

    private string Values(string[] values, params string[] flags) =>
        Run(["values", Report([.. values.Select(v => ((string?)null, $$"""{ "v" : {{v}} }"""))]), "--path", "$.v", .. flags]).Output;

    /// <summary>A report of one scenario whose calls were answered with these bodies, in order.</summary>
    private string Report(params (string? Category, string Body)[] replies) =>
        TypedValueReport.Write(Path.Combine(_directory, $"{Guid.NewGuid():N}.json"), replies);

    private static (string Output, string Error, int Exit) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        return (output.ToString(), error.ToString(), exit);
    }
}

/// <summary>A report written by hand, so a body is the bytes a fact names.</summary>
internal static class TypedValueReport
{
    public static string Write(string path, params (string? Category, string Body)[] replies)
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
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            formatVersion = 1,
            kronikolVersion = "5.37.0",
            features = new[] { new { name = "F", scenarios = new[] { new { id = "t0", stableId = "aaaaaaaaaaaaaaaa", name = "S", result = "Passed", httpInteractions = interactions } } } }
        }));
        return path;
    }
}
