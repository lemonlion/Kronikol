namespace Kronikol.Reports;

/// <summary>
/// How a report that holds several suites' features says whose each one is (#152, plans/MERGED_SUITES_PLAN.md 5.5): wherever a report of
/// one suite gives a feature's name and nothing more, since two suites' features can have one name.
/// </summary>
internal static class FeatureSuites
{
    /// <summary>What stands where a suite would, for a feature whose own report named none among some that do.</summary>
    public const string Unnamed = "no suite";

    /// <summary>Whether the report holds several suites' features: a merge puts a suite on a feature only then (<see cref="Feature.Suite"/>).</summary>
    public static bool Several(IEnumerable<Feature> features) => features.Any(f => f.Suite is not null);

    /// <summary>A feature's suite as it is shown; null in a report of one suite, where it goes without saying.</summary>
    public static string? Shown(Feature feature, bool several) => several ? feature.Suite ?? Unnamed : null;

    /// <summary>A suite's name in a page. An assembly's name is one long word, so it may go on the next line after a dot.</summary>
    public static string Html(string suite) => System.Net.WebUtility.HtmlEncode(suite).Replace(".", ".<wbr>", StringComparison.Ordinal);

    /// <summary>A feature's name in a line of text, its suite after it in a report of several.</summary>
    public static string NameOf(Feature feature, bool several) =>
        Shown(feature, several) is { } suite ? $"{feature.DisplayName} ({suite})" : feature.DisplayName;
}
