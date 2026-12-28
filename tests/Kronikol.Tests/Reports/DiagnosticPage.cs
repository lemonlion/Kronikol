using System.Net;
using System.Text.RegularExpressions;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

/// <summary>What <c>DiagnosticReport.html</c> says of the trackers, as a person reads it. Linked into the EF Core package's tests.</summary>
internal static partial class DiagnosticPage
{
    /// <param name="Heading">The heading the line stands under.</param>
    /// <param name="Warns">Whether that heading is painted as a warning.</param>
    /// <param name="Text">The line's own text.</param>
    internal sealed record Line(string Heading, bool Warns, string Text);

    /// <param name="logs">The run's records. None unless given: the log is the process's, and only a class that runs alone may read it.</param>
    public static string Html(RequestResponseLog[]? logs = null, IReadOnlyList<ITrackingComponent>? components = null, Feature[]? features = null) =>
        DiagnosticReportGenerator.BuildHtml(logs ?? [], features ?? [], new ReportConfigurationOptions(), suppliedSpans: null, components);

    /// <summary>A report that holds one scenario, under <paramref name="testId"/>.</summary>
    public static Feature[] Holding(string testId) =>
        [new Feature { DisplayName = "Invites", Scenarios = [new Scenario { Id = testId, DisplayName = "An invite is read" }] }];

    /// <summary>The list items and the table rows that hold <paramref name="about"/> from the page's Tracking Components on, each under its heading.</summary>
    public static IReadOnlyList<Line> LinesAbout(string about, IReadOnlyList<ITrackingComponent>? components = null, Feature[]? features = null, RequestResponseLog[]? logs = null)
    {
        var lines = new List<Line>();
        var (heading, warns) = ("", false);
        var html = Html(logs, components, features);
        foreach (Match m in Part().Matches(html[Math.Max(0, html.IndexOf("<h2>Tracking Components</h2>", StringComparison.Ordinal))..]))
        {
            var text = Text(m.Groups["text"].Value);
            if (m.Groups["tag"].Value[0] == 'h')
                (heading, warns) = (text, m.Groups["class"].Value.Contains("warn", StringComparison.Ordinal));
            else if (text.Contains(about, StringComparison.Ordinal))
                lines.Add(new(heading, warns, text));
        }
        return lines;
    }

    /// <summary>The sentences under the heading that holds <paramref name="heading"/>.</summary>
    public static string Under(string heading, IReadOnlyList<ITrackingComponent>? components = null)
    {
        var html = Html(components: components);
        var section = Regex.Split(html, "(?=<h[23])").FirstOrDefault(s => Text(s.Split("</h")[0]).Contains(heading, StringComparison.Ordinal));
        return section is null ? "" : Text(section);
    }

    private static string Text(string html) =>
        WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, "</td>\\s*<td[^>]*>", " | "), "<[^>]+>", "")).Trim();

    [GeneratedRegex("""<(?<tag>h2|h3|li|tr)(?: class="(?<class>[^"]*)")?>(?<text>.*?)(?=</\k<tag>>|<table>)""", RegexOptions.Singleline)]
    private static partial Regex Part();
}
