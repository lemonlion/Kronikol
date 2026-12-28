"""F29: trims each window in both places one is built. Usage: python -I trim.py <IngestStepTree.cs>, on R1 as built."""
import sys
p = sys.argv[1]; s = open(p, encoding="utf-8", newline="").read(); nl = "\r\n" if "\r\n" in s else "\n"; s = s.replace("\r\n", "\n")
def one(old, new):
    global s
    assert s.count(old) == 1, (s.count(old), old[:60]); s = s.replace(old, new)
one("windows[step] = (start, step.Record.Timestamp!.Value.AddMilliseconds(duration.Value).UtcTicks, false);",
    "windows[step] = (start, Trim(step.Record.Timestamp!.Value.AddMilliseconds(duration.Value).UtcTicks, timed.Skip(i + 1).Where(n => n.Level <= step.Level)), false);")
one("                end = step.Record.Timestamp!.Value.AddMilliseconds(duration.Value).UtcTicks;\n            else if (duration is 0)\n                end = step.Start!.Value;",
    "                end = Trim(step.Record.Timestamp!.Value.AddMilliseconds(duration.Value).UtcTicks, timed.Skip(i + 1).Where(n => n.Depth <= step.Depth));\n            else if (duration is 0)\n                end = step.Start!.Value;")
one("    private static bool RanAtOnce(Row a, Row b)", """    /// <summary>An end up to 1 ms past the start of a later step at its level or above is rounding: it is that start.</summary>
    private static long Trim(long end, IEnumerable<Row> later)
    {
        foreach (var next in later)
        {
            var start = next.Time!.Value;
            if (start >= end)
                break;
            if (end - start <= TimeSpan.TicksPerMillisecond)
                return start;
        }

        return end;
    }

    private static bool RanAtOnce(Row a, Row b)""")
open(p, "w", encoding="utf-8", newline="").write(s.replace("\n", nl)); print("trim patched")
