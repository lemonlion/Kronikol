#:property PublishAot=false
using System.Text.Json;
// How often a duration read back with TimeSpan.FromSeconds is not the one written, and after a second round trip.
var random = new Random(154);
foreach (var (name, most) in new[] { ("under a second", 10_000_000L), ("a second to a minute", 600_000_000L), ("up to an hour", 36_000_000_000L) })
{
    const int n = 1_000_000;
    int first = 0, second = 0, rounded = 0;
    for (var i = 0; i < n; i++)
    {
        var ticks = random.NextInt64(1, most);
        double Written(long t) => JsonSerializer.Deserialize<double>(JsonSerializer.Serialize(TimeSpan.FromTicks(t).TotalSeconds));
        var shard = TimeSpan.FromSeconds(Written(ticks)).Ticks;
        var merged = TimeSpan.FromSeconds(Written(shard)).Ticks;
        if (shard != ticks) first++;
        if (merged != shard) second++;
        if ((long)Math.Round(Written(ticks) * TimeSpan.TicksPerSecond) != ticks) rounded++;
    }
    Console.WriteLine(FormattableString.Invariant($"{name}: {100.0 * first / n:0.00}% read a tick short of what the run measured; {100.0 * second / n:0.00}% differ between a shard and its merge; {rounded} of {n} wrong when rounded"));
}
