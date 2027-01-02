using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.Tracking;

namespace Kronikol.Query;

/// <summary>
/// <c>grep --number</c> — numeric-aware search. The number the user quotes is the *formatted* one; the
/// payload holds the raw one, and <c>grep "4,173.00"</c> missing <c>4173</c> is a real failure of the
/// tool's flagship use case. Every candidate token is normalized under both separator conventions
/// (comma-as-thousands and comma-as-decimal), because <c>4.173,00</c> is European for <c>4173.00</c> and
/// a false negative here costs more than two parses per token.
/// </summary>
public static partial class QueryCommand
{
    private static readonly Regex NumericToken = new(@"[-+]?\d[\d,._]*(\.\d+)?", RegexOptions.Compiled);

    private static int NumberGrep(ReportIndex index, QueryOptions options, QueryWriter writer, TextWriter error, string[] targets)
    {
        var needle = options.Positional[0].TrimStart('$', '€', '£').Trim();
        var wanted = Interpretations(needle).ToArray();
        if (wanted.Length == 0)
        {
            Refuse(error, RefusalKinds.Usage, $"--number needs a numeric needle; \"{options.Positional[0]}\" is not one — drop the flag for text search.");
            return 2;
        }

        double? absolute = null;
        double? percent = null;
        if (options.Tolerance is { } tolerance)
        {
            if (tolerance.EndsWith('%') && double.TryParse(tolerance[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                percent = pct;
            else if (double.TryParse(tolerance, NumberStyles.Float, CultureInfo.InvariantCulture, out var abs))
                absolute = abs;
            else
            {
                Refuse(error, RefusalKinds.Usage, $"--tolerance takes a number (0.5) or a percentage (1%), not \"{tolerance}\".");
                return 2;
            }
        }

        bool Matches((double Value, string Text) found) => wanted.Any(n =>
        {
            var apart = Math.Abs(found.Value - n.Value);
            return absolute is { } a ? apart <= a
                : percent is { } p ? apart <= Math.Abs(n.Value) * p / 100
                : apart <= Math.Max(Math.Abs(found.Value), Math.Abs(n.Value)) * 1e-9 && !AreTwoWholeNumbers(found, n);
        });

        // Does any numeric token in this text match, and which token was it?
        string? TokenIn(string text)
        {
            foreach (Match token in NumericToken.Matches(text))
                if (Interpretations(token.Value).Any(Matches))
                    return token.Value;
            return null;
        }

        string Approx(string raw) => raw == needle ? "" : $" (≈ {needle})";

        var hits = new List<string>();

        // One open handle for every body and diagram read in this command (QUERY_PERF_PLAN 3.3). The
        // cache also owns the parsed documents' lifetime, so the walk below must not dispose them.
        using var cache = new BodyCache(index);

        foreach (var scenario in index.Scenarios)
        {
            if (targets.Contains("steps") || targets.Contains("assertions"))
            {
                foreach (var (path, _, step) in scenario.AllSteps())
                {
                    if (step.IsAssertion && !targets.Contains("assertions"))
                        continue;
                    if (!step.IsAssertion && !targets.Contains("steps"))
                        continue;

                    var token = TokenIn(step.Text) ?? (step.FailureMessage is { } message ? TokenIn(message) : null);
                    if (token is not null)
                        hits.Add($"{scenario.Address}/{path,-6} {(step.IsAssertion ? "assertion" : "step")}  "
                                 + QueryWriter.OneLine(step.FailureMessage ?? step.Text, 100) + Approx(token));
                }
            }

            if (targets.Contains("assertions"))
                foreach (var drawn in DrawnAssertions.OutsideSteps(scenario, cache.ReadSlice))
                    if ((TokenIn(drawn.Text) ?? (drawn.Message is { } why ? TokenIn(why) : null)) is { } found)
                        hits.Add($"{drawn.Address,-9} assertion  {QueryWriter.OneLine(drawn.Message ?? drawn.Text, 100)}{Approx(found)}");

            if (targets.Contains("uris"))
                foreach (var interaction in scenario.Interactions)
                    if (TokenIn(interaction.Uri) is { } token)
                        hits.Add($"{interaction.Address(scenario),-9} uri        {QueryWriter.OneLine(RecordedUri.Visible(interaction.Uri), 100)}{Approx(token)}");

            if (targets.Contains("headers"))
                foreach (var interaction in scenario.Interactions.Where(i => i.HeaderCount > 0))
                    foreach (var (key, value) in PayloadReader.Headers(index, interaction))
                        if (value is not null && TokenIn(value) is { } token)
                            hits.Add($"{interaction.Address(scenario),-9} header     {key}: {QueryWriter.OneLine(value, 80)}{Approx(token)}");
        }

        if (targets.Contains("bodies"))
        {
            foreach (var body in index.Bodies.Values)
            {
                var content = cache.Raw(body.Hash);
                if (content is null)
                    continue;

                var where = body.Occurrences.Count == 1
                    ? body.Occurrences[0]
                    : $"{body.Occurrences[0]} ×{body.Occurrences.Count}";

                if (cache.Json(body.Hash) is not { } document)
                {
                    // Non-JSON body: token-scan the text.
                    if (TokenIn(content) is { } textToken)
                        hits.Add($"{where,-16} body       {Excerpt(content, textToken)}{Approx(textToken)}");
                    continue;
                }

                // A numeric match is always a value match, so --number always emits paths: the first few, with what the
                // body holds past them said on the last (#161). Every match is counted, so the walk does not stop there.
                var found = 0;
                var lastShown = -1;
                Walk(document.RootElement, "$");
                if (found > MaxPathsPerBody)
                    hits[lastShown] += MorePaths(found - MaxPathsPerBody, body.Hash);

                void Walk(JsonElement element, string path)
                {
                    switch (element.ValueKind)
                    {
                        case JsonValueKind.Object:
                            foreach (var property in element.EnumerateObject())
                                Walk(property.Value, PathEngine.Append(path, JsonText.NameOf(property)));
                            break;
                        case JsonValueKind.Array:
                            var i = 0;
                            foreach (var item in element.EnumerateArray())
                                Walk(item, $"{path}[{i++}]");
                            break;
                        case JsonValueKind.Number:
                            if (element.TryGetDouble(out var value) && Matches((value, element.GetRawText())))
                                Found($"{where,-16} body       {path} = {element.GetRawText()}{Approx(element.GetRawText())}");
                            break;
                        case JsonValueKind.String:
                            var text = JsonText.Of(element);
                            if (TokenIn(text) is { } token)
                                Found($"{where,-16} body       {path} = \"{QueryWriter.OneLine(text, 40)}\"{Approx(token)}");
                            break;
                    }
                }

                void Found(string row)
                {
                    if (found < MaxPathsPerBody)
                    {
                        hits.Add(row);
                        lastShown = hits.Count - 1;
                    }
                    found++;
                }
            }
        }

        if (targets.Contains("notes"))
        {
            foreach (var scenario in index.Scenarios)
                for (var d = 0; d < scenario.Diagrams.Count; d++)
                {
                    var diagram = cache.ReadSlice(scenario.Diagrams[d]);
                    if (diagram is null)
                        continue;
                    foreach (var (i, text) in PayloadReader.Notes(diagram))
                        if (TokenIn(text) is { } token)
                            hits.Add($"{scenario.Address}/d{d}/n{i,-4} note       {Excerpt(text, token)}{Approx(token)}");
                }
        }

        if (options.Count)
        {
            // A count over the default targets is not a count over the report (#182): headers and notes are left out, and a
            // bare 0 read as proof that a credential in a header was absent. Said where --count says its caveats, on stderr.
            if (options.In is null)
                NoteSink(options, writer, error)($"! not searched: {string.Join(", ", GrepTargets.Except(targets))} (--in {string.Join(",", GrepTargets)} widens it)");
            writer.Count(hits.Count);
            return 0;
        }

        if (hits.Count == 0)
        {
            writer.Line($"{needle} is not in {string.Join(", ", targets)} — as a number, under any formatting");
            writer.Footer($"--tolerance 0.5 or --tolerance 1% widens the match · --in {string.Join(",", GrepTargets)} widens the search");
            return 0;
        }

        writer.Page(hits, options.Offset, options.PageSize(200, writer, "hits"), "hits", hit => writer.Line(hit),
            ["grep", needle, .. options.RerunArgs()]);
        return 0;
    }

    /// <summary>
    /// The numeric readings of one token: comma-as-thousands (<c>4,173.00</c> → 4173.00) and
    /// comma-as-decimal (<c>4.173,00</c> → 4173.00). Matching either is a hit.
    /// </summary>
    private static IEnumerable<(double Value, string Text)> Interpretations(string token)
    {
        var plain = token.Replace(",", "").Replace("_", "").Replace(" ", "");
        var parsedPlain = double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out var us);
        if (parsedPlain)
            yield return (us, plain);

        if (token.Contains(','))
        {
            var european = token.Replace(".", "").Replace("_", "").Replace(" ", "").Replace(',', '.');
            if (double.TryParse(european, NumberStyles.Float, CultureInfo.InvariantCulture, out var eu)
                && (!parsedPlain || eu != us))
                yield return (eu, european);
        }
    }

    /// <summary>
    /// Whether two numbers within one part in a billion are two whole numbers and not one. That part is for the last digits
    /// of a fraction, which a double could not hold: of a 19-digit id it is a billion other ids (#168). One written as a
    /// double, <c>1.2345678901234568E18</c>, is every whole number that double stands for, as it is to a clause.
    /// </summary>
    private static bool AreTwoWholeNumbers((double Value, string Text) a, (double Value, string Text) b) =>
        ExactNumber.TryParse(a.Text, out var one) && ExactNumber.TryParse(b.Text, out var other) && one.IsWhole && other.IsWhole && !one.Equals(other)
        && !(a.Value == b.Value && (ScalarValue.WritesADouble(a.Text) || ScalarValue.WritesADouble(b.Text)));
}
