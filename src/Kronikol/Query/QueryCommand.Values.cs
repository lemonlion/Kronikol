using System.Globalization;

namespace Kronikol.Query;

/// <summary>
/// <c>values</c> — projection with aggregation: <c>SELECT value, COUNT(*) … GROUP BY value</c> where the
/// column is a JSON path evaluated across every matched body. The question it answers is "what did the
/// system see", so counting is per occurrence, not per distinct body — while each distinct body is parsed
/// and evaluated exactly once through the <see cref="BodyCache"/>.
/// </summary>
public static partial class QueryCommand
{
    private static int Values(ReportIndex index, QueryOptions options, QueryWriter writer, TextWriter error)
    {
        if (options.Path is null)
        {
            Refuse(error, RefusalKinds.Usage, "values needs a path: kronikol query values <report> --path '$.status' [s3] [--service X] [--stats] [--request|--both]");
            return 2;
        }

        if (!PathEngine.TryParse(options.Path, out var segments, out var parseError))
        {
            Refuse(error, RefusalKinds.Usage, $"Bad path: {parseError}");
            error.WriteLine("Grammar: $.name · $..name (however deep) · [2] · [*] · ['key.with.dots'] · .length() (last segment only). Quote the whole path — [*] is shell-active.");
            return 2;
        }
        if (!PhaseIsValid(options, error))
            return 2;

        ScenarioEntry? only = null;
        if (options.Positional.Count > 0)
        {
            if (!TryWholeScenario(index, options.Positional[0], error, out var scenario))
                return 2;
            only = scenario;
        }

        var clauses = ParseWheres(options, error);
        if (clauses is null)
            return 2;

        var targetRequests = options.Request || options.Both;
        var targetResponses = !options.Request || options.Both;

        using var cache = new BodyCache(index);
        var buckets = new Dictionary<string, ValueBucket>(StringComparer.Ordinal);
        var numbers = new List<(ExactNumber Value, string Address)>();
        var distinct = new HashSet<ExactNumber>();
        var evaluated = 0;
        var distinctBodies = new HashSet<string>(StringComparer.Ordinal);
        int absent = 0, nonNumeric = 0, writtenAsText = 0, bodiless = 0, unpaired = 0, nonJson = 0, unevaluable = 0, truncated = 0;

        foreach (var (scenario, request, response) in AllInteractions(index, only))
        {
            if (!Matches(scenario, request, options))
                continue;

            if (clauses.Count > 0)
            {
                var excluded = false;
                if (!SatisfiesWheres(clauses, request, response, options, cache, ref excluded))
                {
                    if (excluded)
                        unevaluable++;
                    continue;
                }
            }

            if (targetRequests)
                Evaluate(scenario, request, "req");
            if (targetResponses)
            {
                // Pairing-based, not event-based: an event with a tracked response participates like any
                // other call; only a genuinely unpaired one lands in the footnote. Never silently dropped.
                if (response is null)
                    unpaired++;
                else
                    Evaluate(scenario, response, "resp");
            }
        }

        if (options.Count)
        {
            writer.Count(buckets.Values.Where(b => b.Value != "(absent)").Sum(b => b.Count));
            // Stdout is one token under --count: what the filter left out or read short goes to stderr.
            Action<string> note = options.Json ? writer.Note : error.WriteLine;
            if (unevaluable > 0)
                note($"{unevaluable} call{(unevaluable == 1 ? "" : "s")} had no evaluable body — excluded by --where");
            NoteReadings(note, clauses);
            if (truncated > 0)
                note($"! {truncated} {(truncated == 1 ? "body was" : "bodies were")} capped at capture time — the rest was never recorded");
            return 0;
        }

        var direction = options.Both ? "request+response" : options.Request ? "request" : "response";
        writer.Line($"{options.Path} across {evaluated} {direction} bodies ({distinctBodies.Count} distinct bodies)");

        if (options.Stats)
        {
            writer.Line($"  count {numbers.Count} · absent {absent} · non-numeric {nonNumeric} · distinct {distinct.Count}");
            if (numbers.Count > 0)
            {
                var sorted = numbers.OrderBy(n => n.Value).ToList();
                var (sum, mean) = SumAndMean(numbers);
                writer.Line($"  min {sorted[0].Value} ({sorted[0].Address}) · median {sorted[numbers.Count / 2].Value}"
                            + $" · max {sorted[^1].Value} ({sorted[^1].Address}) · sum {sum} · mean {mean}");
            }
            if (writtenAsText > 0)
                writer.Line($"{writtenAsText} of the numbers {(writtenAsText == 1 ? "was" : "were")} written as text");
            Footnotes();
            writer.Footer("");
            return 0;
        }

        var ordered = buckets.Values
            .OrderByDescending(b => b.Count)
            .ThenBy(b => b.Value, StringComparer.Ordinal)
            .ToList();

        writer.Page(ordered, options.Offset, options.PageSize(120, writer, "values"), "values", bucket =>
        {
            var addresses = bucket.Count > bucket.Addresses.Count
                ? "e.g. " + bucket.Addresses[0]
                : string.Join(", ", bucket.Addresses);
            var tag = bucket.Direction is { } d ? $"{d,-5}" : "";
            writer.Line($"  {bucket.Value,-12} ×{bucket.Count,-4} {tag}{addresses}");
        }, [.. options.RerunArgs(), "--path", options.Path!]);

        Footnotes();
        return 0;

        void Evaluate(ScenarioEntry scenario, InteractionEntry target, string tag)
        {
            if (target.BodyHash is not { } hash)
            {
                bodiless++;
                return;
            }
            if (cache.Raw(hash) is { } raw && BodyCache.CappedAtCapture(raw))
                truncated++;
            var document = cache.Json(hash);
            if (document is null)
            {
                nonJson++;
                return;
            }

            evaluated++;
            distinctBodies.Add(hash);
            var address = target.Address(scenario);
            var any = false;
            foreach (var (_, value) in PathEngine.SelectAll(document.RootElement, segments))
            {
                any = true;
                Record(value, address, tag);
                if (!options.Stats)
                    continue;
                if (value.TryScalar(target.DependencyCategory, out var scalar) && scalar.TryNumber(readText: true, out var number))
                {
                    numbers.Add((number, address));
                    // The double of a fraction is one value, in however many digits each writer of it gives it.
                    distinct.Add(!number.IsWhole && scalar.Double is { } written && ExactNumber.TryParse(written.ToString("R", CultureInfo.InvariantCulture), out var shortest) ? shortest : number);
                    if (scalar.IsText)
                        writtenAsText++;
                }
                else
                {
                    nonNumeric++;
                }
            }
            if (!any)
            {
                // A body the path misses is an answer — "one response was missing the field" is exactly
                // the bug this command exists to find.
                absent++;
                Record(null, address, tag);
            }
        }

        // Counted by the whole value and printed cut: under the cut one, two values alike in their first sixty characters
        // were one row (#168).
        void Record(PathValue? value, string address, string tag)
        {
            const string absence = "(absent)";
            var whole = value?.Compact() ?? absence;
            var bucketKey = options.Both ? tag + " " + whole : whole;
            if (!buckets.TryGetValue(bucketKey, out var bucket))
                buckets[bucketKey] = bucket = new ValueBucket(value?.Row() ?? absence, options.Both ? tag : null);
            bucket.Count++;
            if (bucket.Addresses.Count < 2)
                bucket.Addresses.Add(address);
        }

        void Footnotes()
        {
            if (bodiless > 0)
                writer.Line($"{bodiless} call{(bodiless == 1 ? "" : "s")} carried no body");
            if (unpaired > 0)
                writer.Line($"{unpaired} call{(unpaired == 1 ? "" : "s")} had no response to evaluate");
            if (nonJson > 0)
                writer.Line($"{nonJson} {(nonJson == 1 ? "body was" : "bodies were")} not JSON — counted, not evaluated");
            if (unevaluable > 0)
                writer.Line($"{unevaluable} call{(unevaluable == 1 ? "" : "s")} had no evaluable body — excluded by --where");
            NoteReadings(writer.Note, clauses);
            if (truncated > 0)
                writer.Note($"! {truncated} {(truncated == 1 ? "body was" : "bodies were")} capped at capture time — the rest was never recorded");
        }
    }

    /// <summary>
    /// The sum, as a decimal where one holds every value and else as a double, and the mean to four decimals, or to four
    /// significant digits when it is a small fraction: at four decimals a rate of 0.00001234 read 0 (#168).
    /// </summary>
    private static (string Sum, string Mean) SumAndMean(List<(ExactNumber Value, string Address)> numbers)
    {
        try
        {
            var sum = 0m;
            var held = true;
            foreach (var (value, _) in numbers)
            {
                held &= value.TryDecimal(out var one);
                sum += one;
            }
            if (held)
            {
                var mean = sum / numbers.Count;
                var decimals = 4;
                for (var size = Math.Abs(mean); size is > 0 and < 0.1m && decimals < 28; size *= 10)
                    decimals++;
                return (Plain(sum), Plain(Math.Round(mean, decimals)));
            }
        }
        catch (OverflowException)
        {
            // The values each fit a decimal and their sum does not.
        }

        var total = numbers.Sum(n => n.Value.ToDouble());
        return (total.ToString("G15", CultureInfo.InvariantCulture), (total / numbers.Count).ToString("G15", CultureInfo.InvariantCulture));

        static string Plain(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    }

    private sealed class ValueBucket(string value, string? direction)
    {
        public string Value { get; } = value;
        public string? Direction { get; } = direction;
        public int Count { get; set; }
        public List<string> Addresses { get; } = [];
    }
}
