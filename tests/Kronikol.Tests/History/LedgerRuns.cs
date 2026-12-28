using System.Text.Json;
using Kronikol.History;

namespace Kronikol.Tests.History;

/// <summary>Runs made by hand for a ledger, by what their scenarios are called, how they ended and the calls they made.</summary>
internal static class LedgerRuns
{
    /// <summary>The first Kronikol whose suites get the smaller lines, and one whose suites do not.</summary>
    public const string Now = "5.38.0", Before = "5.37.0";

    public static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    /// <summary>One scenario of a run: what it is called, how it ended, and the calls it made in their order.</summary>
    public sealed record S(string Id, string Name, string Calls, char Result = 'P', char Attempt = '-', string? Error = null, string Feature = "Orders", int Ms = 100);

    public static readonly S A = new("a", "Take an order", "one two"), B = new("b", "Cancel an order", "three"), C = new("c", "List orders", "one two");

    public static string Call(string what) => $"Caller>Api GET /{what} 200";

    /// <summary>A run of these scenarios. "a b" makes the calls a and b; "a b b" makes b twice.</summary>
    public static HistoryFragment Run(int n, string? generator, params S[] scenarios) => Run(n, generator, "Suite", "main", scenarios);

    public static HistoryFragment Run(int n, string? generator, string? suite, string branch, params S[] scenarios)
    {
        var roster = HistoryRoster.Create(suite, scenarios.Select(s => new HistoryRosterEntry(s.Id, s.Name, s.Feature, null)).ToArray());
        var calls = scenarios.Select(s => s.Calls.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Call).ToArray()).ToArray();
        var shapes = HistoryShapes.Create(calls.SelectMany(c => c));
        var index = shapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i, StringComparer.Ordinal);
        var texts = scenarios.Select(s => s.Error).OfType<string>().Distinct().ToList();
        return new HistoryFragment(HistoryFormat.Version, roster, new HistoryRun
        {
            Id = $"gh:{n}:1", Suite = suite, Partial = false, At = At.AddHours(n), Branch = branch, Commit = "c" + n, Provider = "GitHubActions", Url = null, Shards = 1, RosterHash = roster.Hash,
            Results = string.Concat(scenarios.Select(s => s.Result)), Attempts = string.Concat(scenarios.Select(s => s.Attempt)), Durations = scenarios.Select(s => (int?)s.Ms).ToArray(),
            Calls = calls.Select(c => c.Length).ToArray(), ShapeSet = calls.Select(HistorySets.Fingerprint).ToArray(), ShapeOrdered = calls.Select(c => InteractionShape.Hash8(string.Join("\n", c))).ToArray(),
            ShapeVersion = InteractionShape.Version, ShapesHash = shapes.Hash, CallSets = calls.Select(c => (IReadOnlyList<int>?)c.Distinct().Select(l => index[l]).Order().ToArray()).ToArray(),
            Errors = scenarios.Select(s => s.Error is null ? null : "e" + (texts.IndexOf(s.Error) + 1)).ToArray(),
            ErrorText = texts.Select((text, i) => (Key: "e" + (i + 1), text)).ToDictionary(p => p.Key, p => p.text), Deps = ["Caller>Api"], Generator = generator
        }, shapes);
    }

    /// <summary>Appends the run to the ledger at <paramref name="path"/> and returns the lines it added.</summary>
    public static JsonElement[] AppendTo(string path, HistoryFragment run)
    {
        var before = File.Exists(path) ? File.ReadAllLines(path).Length : 0;
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(path, run.Roster, run.Run, run.Run.Generator ?? "test", shapes: run.Shapes).Outcome);
        return File.ReadAllLines(path)[before..].Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToArray();
    }

    /// <summary>The kinds of lines, in order.</summary>
    public static string Kinds(IEnumerable<JsonElement> lines) => string.Join(" ", lines.Select(l => l.GetProperty("t").GetString()));

    /// <summary>
    /// The ledger as 5.35.2's `prune` writes it back: a roster with the blank names it read, a run with empty attempts, and the
    /// kinds it does not know last.
    /// </summary>
    public static string[] RewrittenBy5352(string[] lines)
    {
        var others = lines.Where(l => l.StartsWith("{\"t\":\"scenarios\"", StringComparison.Ordinal) || l.StartsWith("{\"t\":\"sets\"", StringComparison.Ordinal)).ToArray();
        return
        [
            .. lines.Except(others).Select(l => l.StartsWith("{\"t\":\"roster\"", StringComparison.Ordinal)
                ? HistoryJson.RosterLine(HistoryJson.Parse(l).Roster!)
                : l.StartsWith("{\"t\":\"run\"", StringComparison.Ordinal) && !l.Contains("\"attempts\"", StringComparison.Ordinal)
                    ? l.Replace("\",\"durations\"", "\",\"attempts\":\"\",\"durations\"", StringComparison.Ordinal)
                    : l),
            .. others
        ];
    }
}
