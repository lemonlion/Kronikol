#:property PublishAot=false
// How a duration read by an older version, once or several times, compares with the shard's own (MERGE_INPUTS_PLAN.md 5.5).
static long Cut(long ticks) => TimeSpan.FromSeconds(TimeSpan.FromTicks(ticks).TotalSeconds).Ticks;          // what 5.35.2 read back
static long Arithmetic(long ticks) => (long)(TimeSpan.FromTicks(ticks).TotalSeconds * TimeSpan.TicksPerSecond); // the same without the range check
static long Exact(long ticks) => (long)Math.Round(TimeSpan.FromTicks(ticks).TotalSeconds * TimeSpan.TicksPerSecond); // what 5.36.5 reads back
static long Fixed(long ticks) { for (long cut; (cut = Arithmetic(ticks)) != ticks;) ticks = cut; return ticks; }

foreach (var (name, max) in new[] { ("under 1 ms", 10_000L), ("under 100 ms", 1_000_000L), ("under 1 s", TimeSpan.TicksPerSecond), ("under 10 s", 10 * TimeSpan.TicksPerSecond), ("under an hour", TimeSpan.TicksPerHour), ("under 100 days", 100 * TimeSpan.TicksPerDay) })
{
    var random = new Random(154);
    const int n = 2_000_000;
    int notExact = 0, differs = 0, once = 0, twice = 0, oneCutMisses = 0, oneCutMissesTwice = 0, fixedMisses = 0, longest = 0, together = 0;
    for (var i = 0; i < n; i++)
    {
        var x = random.NextInt64(1, max);
        if (Exact(x) != x) notExact++;
        if (Cut(x) != Arithmetic(x)) differs++;
        var one = Cut(x); var two = Cut(one); var three = Cut(two);
        if (one != x) once++;
        if (two != one) twice++;
        // the shard read exactly, against a file one, two or three older merges wrote
        if (Cut(x) != Cut(one)) oneCutMisses++;
        if (Cut(x) != Cut(two)) oneCutMissesTwice++;
        if (Fixed(x) != Fixed(one) || Fixed(x) != Fixed(two) || Fixed(x) != Fixed(three)) fixedMisses++;
        var length = 0; for (long t = x, c; (c = Arithmetic(t)) != t; t = c) length++;
        longest = Math.Max(longest, length);
        // another run of the test that lasted a tick more, taken for the same
        if (Fixed(x) == Fixed(x + 1)) together++;
    }
    Console.WriteLine($"{name,-15} exact read wrong {notExact}; arithmetic differs {differs}; an older merge cuts {100.0 * once / n:0.000}%, a second one more {100.0 * twice / n:0.000}%; " +
        $"compared after one cut: missed {100.0 * oneCutMisses / n:0.000}% (after two merges {100.0 * oneCutMissesTwice / n:0.000}%); by the fixed point: missed {fixedMisses}; longest chain {longest}; a tick apart and alike {100.0 * together / n:0.0}%");
}
Console.WriteLine($"zero {Fixed(0)}, max {Fixed(long.MaxValue)} of {long.MaxValue}");
