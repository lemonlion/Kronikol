using Jint;

namespace Kronikol.Tests.SearchEngine;

/// <summary>
/// <c>feature:</c> over a merged report of several test projects (#152, plans/MERGED_SUITES_PLAN.md 5.5), where two features can
/// have one name: <c>feature:"Messages (Orders.Tests)"</c>, as the query builder writes it for the feature the reader is in, is the
/// one project's, and a plain name is every project's. What only a suite's name holds is no part of a feature's name, so it finds
/// nothing with this key: whose tests to show is asked with <c>suite:</c> (plans/MERGED_SUITES_PLAN.md 6), which is a key on such a page alone.
/// </summary>
public class SearchSuitesTests
{
    private static PageScenario Test(string name) => new(name, "Passed", [], [], ["it runs"]);

    private static readonly PageFeature[] Features =
    [
        new("Messages", "/api/messages", ["api"], [Test("S1"), Test("S2")], "Orders.Tests"),
        new("Messages", null, [], [Test("S3")], "Payments.Tests"),
        new("Messages", null, [], [Test("S4")], ""),
        new("Orders", null, [], [Test("S5")], "Payments.Tests"),
        new("Reorders, late", null, [], [Test("S6")], "Orders, nightly"),
    ];

    // A name with a double quote in it, which a query has no way to write: the builder leaves it out, and so does what it is held to.
    private static readonly SearchPage Quoted = new([new("Says \"hello\"", null, [], [Test("S1")], "Say \"it\""), new("Says hello twice", null, [], [Test("S2")], "Orders.Tests")]);

    // Names a longer one begins with, as an assembly's do, and names with a comma in them, which is what separates two of them in a query.
    private static readonly PageFeature[] Nested =
    [
        new("Messages", null, [], [Test("S1"), Test("S2")], "Shop.Tests"),
        new("Messages", null, [], [Test("S3")], "Shop.Tests.EndToEnd"),
        new("Messages", null, [], [Test("S4")], "Payments, nightly"),
        new("Messages", null, [], [Test("S5")], "Payments"),
        new("Runs, then stops", null, [], [Test("S6")], "Nightly"),
        new("Stops", null, [], [Test("S7")], "Nightly"),
        new("Runs twice", null, [], [Test("S8")], "Nightly"),
    ];
    private static readonly SearchPage Close = new(Nested);
    private static readonly SearchPage CloseOfOneSuite = new([.. Nested.Select(f => f with { Suite = null })]);

    private static readonly SearchPage Merged = new(Features);
    private static readonly SearchPage OfOneSuite = new([.. Features.Select(f => f with { Suite = null })]);

    private static string Kept(SearchPage page, string query)
    {
        var outcome = page.Search(query);
        Assert.False(outcome.Bad, $"{query} marked the field: {outcome.BadText}");
        return string.Join(",", outcome.Kept);
    }

    [Theory]
    // the one project's, as the query builder writes it, in any case and spacing
    [InlineData("feature:\"Messages (Orders.Tests)\"", "S1,S2")]
    [InlineData("feature:\"messages  (payments.tests)\"", "S3")]
    [InlineData("feature:\"Messages (no suite)\"", "S4")]
    // one on its way: the name whole and the start of a suite
    [InlineData("feature:\"messages (o\"", "S1,S2")]
    [InlineData("feature:\"sages (orders\"", "S1,S2")]
    // left out, and with others
    [InlineData("-feature:\"Messages (Orders.Tests)\"", "S3,S4,S5,S6")]
    [InlineData("feature:\"Messages (Orders.Tests),Orders (Payments.Tests)\"", "S1,S2,S5")]
    [InlineData("feature:\"Messages (Orders.Tests)\" S2", "S2")]
    // a suite the feature does not have
    [InlineData("feature:\"Orders (Orders.Tests)\"", "")]
    public void A_feature_named_with_its_suite_is_that_projects_alone(string query, string ids) => Assert.Equal(ids, Kept(Merged, query));

    [Theory]
    [InlineData("feature:messages", "S1,S2,S3,S4")]
    [InlineData("feature:orders", "S5,S6")]
    // held by a suite's name alone
    [InlineData("feature:payments", "")]
    [InlineData("feature:orders.tests", "")]
    [InlineData("feature:\"(orders.tests)\"", "")]
    [InlineData("feature:suite", "")]
    [InlineData("feature:nightly", "")]
    public void A_name_alone_is_every_projects_and_a_suite_alone_is_nobodys(string query, string ids) => Assert.Equal(ids, Kept(Merged, query));

    [Theory]
    [InlineData("feature:\"Says hello (Say it)\"", "S1")]
    [InlineData("feature:\"says hello\"", "S1,S2")]
    [InlineData("suite:\"Say it\"", "S1")]
    public void A_quote_in_a_name_is_no_part_of_what_is_asked(string query, string ids) => Assert.Equal(ids, Kept(Quoted, query));

    [Theory]
    [InlineData("suite:orders", "S1,S2,S6")]
    [InlineData("suite:ORDERS.tests", "S1,S2")]
    [InlineData("suite:\"Payments.Tests\"", "S3,S5")]
    [InlineData("suite:payments,nightly", "S3,S5,S6")]
    // a project that names none is asked for as its cards say it
    [InlineData("suite:\"no suite\"", "S4")]
    [InlineData("-suite:orders", "S3,S4,S5")]
    [InlineData("!!suite:orders", "S3,S4,S5")]
    [InlineData("suite:payments feature:orders", "S5")]
    [InlineData("suite:orders S2", "S2")]
    [InlineData("suite:stock", "")]
    public void Suite_colon_is_the_tests_of_the_projects_whose_name_holds_it(string query, string ids) => Assert.Equal(ids, Kept(Merged, query));

    /// <summary>
    /// A project's whole name is that project, though another's name begins with it: until then the one way to Shop.Tests alone was to leave every other
    /// out by name. What is no project's name is a part of one.
    /// </summary>
    [Theory]
    [InlineData("suite:Shop.Tests", "S1,S2")]
    [InlineData("suite:SHOP.tests", "S1,S2")]
    [InlineData("-suite:Shop.Tests", "S3,S4,S5,S6,S7,S8")]
    [InlineData("suite:shop", "S1,S2,S3")]
    [InlineData("suite:Shop.Tests.", "S3")]
    // several, each read for itself
    [InlineData("suite:Shop.Tests,pay", "S1,S2,S4,S5")]
    [InlineData("suite:nightly", "S6,S7,S8")]
    // a comma of a name separates nothing
    [InlineData("suite:\"Payments, nightly\"", "S4")]
    [InlineData("-suite:\"Payments, nightly\"", "S1,S2,S3,S5,S6,S7,S8")]
    [InlineData("suite:\"payments,  NIGHTLY,Shop.Tests\"", "S1,S2,S4")]
    [InlineData("suite:\"Shop.Tests,Payments, nightly\"", "S1,S2,S4")]
    [InlineData("suite:\"Payments,Nightly\"", "S5,S6,S7,S8")]
    public void A_projects_whole_name_is_that_project_alone(string query, string ids) => Assert.Equal(ids, Kept(Close, query));

    /// <summary>
    /// The builder writes a feature's name as it is, and a comma in it, or in its suite's, is no end of a name. A part of a name is still a part, so
    /// a name that others hold finds theirs too.
    /// </summary>
    [Theory]
    [InlineData("feature:\"Messages (Payments, nightly)\"", "S4")]
    [InlineData("feature:\"Runs, then stops\"", "S6")]
    [InlineData("feature:\"runs,  THEN stops (nightly)\"", "S6")]
    [InlineData("feature:\"Runs, then stops,Messages (Payments, nightly)\"", "S4,S6")]
    [InlineData("feature:\"Runs,Stops\"", "S6,S7,S8")]
    [InlineData("feature:stops", "S6,S7")]
    public void A_comma_of_a_features_name_separates_nothing(string query, string ids) => Assert.Equal(ids, Kept(Close, query));

    /// <summary>So on any page: a feature with a comma in its name found every feature with a part of it.</summary>
    [Theory]
    [InlineData("feature:\"Runs, then stops\"", "S6")]
    [InlineData("feature:\"Runs,Stops\"", "S6,S7,S8")]
    public void A_comma_of_a_features_name_separates_nothing_in_a_report_of_one_suite(string query, string ids) => Assert.Equal(ids, Kept(CloseOfOneSuite, query));

    /// <summary>A pasted list of words is no reason to try every way of joining them: 1,200 of them held the page for ten seconds.</summary>
    [Fact]
    public void A_long_list_of_names_is_read_at_once()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();

        Assert.Equal("S6,S7,S8", Kept(Close, $"feature:\"{string.Join(",", Enumerable.Range(1, 1200).Select(n => $"word{n}"))},Runs, then stops,stops,twice\""));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
    }

    [Fact]
    public void A_suite_with_no_name_is_text_and_marks_the_field()
    {
        var outcome = Merged.Search("suite:\"\"");

        Assert.True(outcome.Bad);
        Assert.Equal("suite:\"\"", outcome.BadText);
    }

    /// <summary>On a page of one suite the key says nothing, so it is the text it was: nothing is marked, and the words are searched.</summary>
    [Fact]
    public void On_a_page_of_one_suite_the_key_is_text()
    {
        var outcome = OfOneSuite.Search("suite:orders");

        Assert.False(outcome.Bad);
        Assert.Empty(outcome.Kept);
        Assert.Equal("suite:orders", outcome.DeepInput);
    }

    /// <summary>The query builder colours it as the search reads it, on either page.</summary>
    [Theory]
    [InlineData("suite:orders", true, "key.suite[suite:] value.suite[orders]")]
    [InlineData("-suite:\"Orders.Tests\" word", true, "operator.suite[-] key.suite[suite:] value.suite[\"Orders.Tests\"] text[word]")]
    [InlineData("suite:\"\"", true, "key.suite[suite:] unreadable.suite[\"\"]")]
    [InlineData("suite:", true, "key.suite[suite:]")]
    [InlineData("suite:orders", false, "text[suite:orders]")]
    [InlineData("suite:", false, "text[suite:]")]
    public void The_builder_colours_the_key_where_it_is_one(string query, bool several, string spans)
    {
        var engine = Merged.Engine;
        engine.SetValue("__text", query);
        engine.SetValue("__several", several);

        Assert.Equal(spans, engine.Evaluate("""
            searchQuerySpans(__text, { suites: __several })
                .filter(function (s) { return !(s.kind === 'text' && /^\s+$/.test(__text.slice(s.start, s.end))); })
                .map(function (s) { return s.kind + (s.key ? '.' + s.key : '') + '[' + __text.slice(s.start, s.end) + ']'; }).join(' ')
            """).AsString());
    }

    /// <summary>A report of one suite names none on its cards, and is searched as before.</summary>
    [Theory]
    [InlineData("feature:messages", "S1,S2,S3,S4")]
    [InlineData("feature:orders", "S5,S6")]
    [InlineData("feature:\"Messages (Orders.Tests)\"", "")]
    [InlineData("feature:\"Messages (no suite)\"", "")]
    public void A_page_of_one_suite_is_asked_by_name(string query, string ids) => Assert.Equal(ids, Kept(OfOneSuite, query));
}
