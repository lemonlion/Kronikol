using Kronikol.Ingestion;
using TestWindow = Kronikol.Ingestion.IngestAttribution.TestWindow;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// How many tests ran at an instant is read off the instants at which windows open and close, and not window by window for each call (#181): an ingest asks it of every record
/// since a call without a test says when it was made, and 200,000 calls beside 2,000 tests cost it seconds.
/// </summary>
public class TestsInFlightTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The rule as it is documented: the tests, each once, whose window holds the instant, both its ends included.</summary>
    private static (InFlight, string?) Read(IEnumerable<TestWindow> windows, DateTimeOffset at)
    {
        var tests = windows.Where(w => at >= w.Start && at <= w.End).Select(w => w.TestId).Distinct(StringComparer.Ordinal).ToArray();
        return tests.Length switch { 0 => (InFlight.None, null), 1 => (InFlight.One, tests[0]), _ => (InFlight.Several, null) };
    }

    private static InteractionRecord At(DateTimeOffset? at, string? pair = null, string type = "Request") => new() { Type = type, Uri = "db://a", ServiceName = "db", CallerName = "api", TestId = "", Timestamp = at, RequestResponseId = pair };

    /// <summary>Few tests and few instants, so that windows share their ends, a test has several that touch or overlap, and one of an instant alone is there.</summary>
    [Fact]
    public void It_reads_every_instant_as_the_windows_have_it()
    {
        var random = new Random(181);
        var seen = new HashSet<(InFlight, bool)>();
        for (var world = 0; world < 400; world++)
        {
            TestWindow[] windows = [.. Enumerable.Range(0, random.Next(0, 9)).Select(_ =>
            {
                var start = random.Next(0, 12);
                // A caller's own windows can end before they start, and then hold nothing.
                return new TestWindow("t" + random.Next(4), T0.AddSeconds(start), T0.AddSeconds(start + random.Next(-1, 5)));
            })];
            var inFlight = new TestsInFlight([], windows);
            for (var half = -2; half <= 36; half++)
            {
                // Read in the time of another place, as a capturer may write it.
                var record = At(T0.AddSeconds(half / 2.0).ToOffset(TimeSpan.FromHours(random.Next(-3, 4))));
                var expected = Read(windows, record.Timestamp!.Value);
                Assert.Equal((world, half, expected), (world, half, (inFlight.WhenMade(record), inFlight.OnlyTest(record))));
                seen.Add((expected.Item1, windows.Any(w => w.Start == record.Timestamp || w.End == record.Timestamp)));
            }
        }
        Assert.Equal(6, seen.Count);
    }

    [Fact]
    public void A_call_with_no_time_is_read_as_one()
    {
        var inFlight = new TestsInFlight([At(null, "a")], [new TestWindow("t", T0, T0.AddSeconds(1))]);
        Assert.Equal((InFlight.Untimed, null), (inFlight.WhenMade(At(null)), inFlight.OnlyTest(At(null))));
        // Its request's time is its time, and there is none.
        Assert.Equal(InFlight.Untimed, inFlight.WhenMade(At(T0, "a", "Response")));
    }
}
