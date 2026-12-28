namespace Kronikol.Ingestion;

/// <summary>
/// The times of an ingest's two files, which two programs write, each on its own clock and as finely as it can (#240,
/// plans/INGEST_STEP_TREE_PLAN.md 6.3).
/// </summary>
internal static class IngestTime
{
    /// <summary>
    /// A step's <paramref name="edge"/> as fine as a call's <paramref name="time"/> was written, both in UTC ticks. A capture in whole
    /// milliseconds writes a call down to its millisecond, so before the step it was made in where the steps are written more
    /// finely; such a time says no more than its millisecond, and is compared with the edge's (F35).
    /// </summary>
    internal static long AsFineAs(long time, long edge) =>
        time % TimeSpan.TicksPerMillisecond == 0 ? edge - edge % TimeSpan.TicksPerMillisecond : edge;

    /// <summary>
    /// A start plus a <c>durationMs</c>. One that runs past the calendar's last day, which a producer means as no limit, ends there:
    /// adding it threw, and the ingest wrote no report (F45). A negative one measures nothing, so it ends as it starts.
    /// </summary>
    internal static DateTimeOffset EndOf(DateTimeOffset start, double ms) =>
        ms <= 0 ? start
        // A day short of the last one, as the sum is made on the start's own clock, up to 14 hours ahead of UTC.
        : ms * TimeSpan.TicksPerMillisecond < DateTimeOffset.MaxValue.UtcTicks - start.UtcTicks - TimeSpan.TicksPerDay
            ? start.AddTicks((long)Math.Round(ms * TimeSpan.TicksPerMillisecond))
            : DateTimeOffset.MaxValue;

    /// <summary>
    /// A <c>durationMs</c> as a time span; null for one that measures nothing: negative, which Playwright leaves in a step the test
    /// timed out in (F40) and the page showed as its opposite, or longer than any time span, which is no limit too.
    /// </summary>
    internal static TimeSpan? Duration(double? ms) =>
        ms is >= 0 and var known && known * TimeSpan.TicksPerMillisecond < long.MaxValue ? TimeSpan.FromMilliseconds(known) : null;
}
