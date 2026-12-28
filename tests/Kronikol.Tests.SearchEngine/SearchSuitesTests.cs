namespace Kronikol.Tests.SearchEngine;

/// <summary>
/// <c>feature:</c> over a merged report of several test projects (#152, plans/MERGED_SUITES_PLAN.md 5.5), where two features can
/// have one name: <c>feature:"Messages (Orders.Tests)"</c>, as the query builder writes it for the feature the reader is in, is the
/// one project's, and a plain name is every project's. What only a suite's name holds is no part of a feature's name, so it finds
/// nothing: whose tests to show is not asked with this key.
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
    public void A_quote_in_a_name_is_no_part_of_what_is_asked(string query, string ids) => Assert.Equal(ids, Kept(Quoted, query));

    /// <summary>A report of one suite names none on its cards, and is searched as before.</summary>
    [Theory]
    [InlineData("feature:messages", "S1,S2,S3,S4")]
    [InlineData("feature:orders", "S5,S6")]
    [InlineData("feature:\"Messages (Orders.Tests)\"", "")]
    [InlineData("feature:\"Messages (no suite)\"", "")]
    public void A_page_of_one_suite_is_asked_by_name(string query, string ids) => Assert.Equal(ids, Kept(OfOneSuite, query));
}
