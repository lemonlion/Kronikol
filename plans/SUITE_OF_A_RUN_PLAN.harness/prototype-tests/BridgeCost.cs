using System.Diagnostics;
using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Tests.Harness;

/// <summary>What reading the runs recorded without a suite costs a run, at #246's size (5,000 scenarios) and for a repository of six projects.</summary>
public class BridgeCost(ITestOutputHelper output)
{
    private static Feature[] Project(string name, int scenarios) =>
        Enumerable.Range(0, scenarios / 10).Select(f => new Feature
        {
            DisplayName = $"{name} feature {f}",
            Scenarios = Enumerable.Range(0, 10).Select(s => new Scenario { Id = $"{f}-{s}", DisplayName = $"Does thing {s} of {f}", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(20) }).ToArray()
        }).ToArray();

    private static HistoryBuildResult Built(Feature[] features, string? suite, int n, bool newlyFound) =>
        HistoryRunBuilder.Build(features, [], suite, new CiMetadata(CiEnvironment.GitHubActions, n.ToString(), "main", "abc", null, "x/y", n.ToString(), "1"),
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(n), new HistoryBuildOptions { Durations = true, Partial = false, EarlierIds = newlyFound ? [ScenarioStableId.WithNoSuite] : [] });

    [Theory]
    [InlineData(5000, 1)]
    [InlineData(900, 6)]
    [InlineData(200, 6)]
    public void Read(int scenarios, int projects)
    {
        var features = Enumerable.Range(0, projects).Select(p => Project("Project " + p, scenarios)).ToArray();
        string Ledger(string? suite)
        {
            var text = new System.Text.StringBuilder(HistoryJson.HeaderLine("5.35.2")).Append('\n');
            var seen = new HashSet<string>();
            for (var n = 1; n <= 50; n++)
            {
                var folded = suite is null
                    ? HistoryFold.Fold(features.Select(f => { var b = Built(f, null, n, false); return new HistoryFragment(HistoryFormat.Version, b.Roster, b.Run); })).Single()
                    : Built(features[0], suite, n, false) is var own ? new HistoryFoldedRun(own.Roster, own.Run, null) : null!;
                if (seen.Add(folded.Roster.Hash)) text.Append(HistoryJson.RosterLine(folded.Roster)).Append('\n');
                text.Append(HistoryJson.RunLine(folded.Run)).Append('\n');
            }
            return text.ToString();
        }

        var none = Ledger(null);
        var named = Ledger("Project0.Tests");
        var current = Built(features[0], "Project0.Tests", 51, newlyFound: true);
        var line = HistoryJson.RunLine(current.Run);
        output.WriteLine($"{scenarios} scenarios in each of {projects}: the ledger {none.Length / 1024.0 / 1024:0.0} MB; the first line with the ids {line.Length / 1024.0:0} KB, {HistoryJson.RunLine(current.Run with { Aliases = null }).Length / 1024.0:0} KB without");
        foreach (var (what, text, run) in new[] { ("its own 50 runs", named, current.Run with { Aliases = null }), ("50 runs without a suite", none, current.Run), ("the same, not bridged", none, current.Run with { Aliases = null }) })
        {
            double best = double.MaxValue; HistoryVerdicts? verdicts = null;
            for (var i = 0; i < 4; i++)
            {
                var ledger = HistoryLedgerReader.Parse(text, 50).Ledger!;
                var watch = Stopwatch.StartNew();
                verdicts = HistoryAnalyzer.Analyse(ledger, current.Roster, run, new HistoryAnalysisOptions { Window = 50 });
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
            }
            output.WriteLine($"  read against {what,-26} {best,7:0} ms  {verdicts!.RunsRecorded} runs, partial {verdicts.Partial}, {verdicts.Count(HistoryVerdictKind.New)} new, {verdicts.Absent.Count} absent, stable {verdicts.Count(HistoryVerdictKind.Stable)}");
        }
    }
}
