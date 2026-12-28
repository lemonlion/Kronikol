using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Reports;
using static Kronikol.Tests.History.RunIdentityWorld;
using static Kronikol.Tests.History.SuitesWorld;
using Merged = Kronikol.Tests.History.SuitesWorld.Merged;

namespace Kronikol.Tests.History;

/// <summary>
/// A merged report of several test projects is several runs, one a project, and each is read against that project's runs and no
/// other's (#152, plans/MERGED_SUITES_PLAN.md 5.4). The merge used to look for one run under no suite: with a suite in each project it
/// found none, so a test that had just broken read <c>nothing changed (0 runs recorded)</c> and one that had failed for a week failed the
/// gate as new. What each project's own report says is what these facts hold the merged one to.
/// </summary>
public abstract class MergedSuitesHistoryFacts : IDisposable
{
    private protected readonly SuitesWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected static readonly Func<string, string?> Seven = Env("gh", 7);

    // The same names in both projects, so that nothing but the suite tells whose a scenario is.
    private protected static readonly Ran Place = new("Place order", Calls: "POST /orders Orders");
    private protected static readonly Ran Track = new("Track order", Calls: "GET /orders Orders");

    /// <summary>A project in which nothing ever happens, with the names the other one has.</summary>
    private protected static Ran[] Quiet(int run) => [.. Steady(), Place with { Calls = ["POST /payments Payments"] }, Track with { Calls = ["GET /payments Payments"] }];

    /// <summary>What a project does over seven runs for each thing history can say of the last, and what is said.</summary>
    private protected static readonly Dictionary<string, (Func<int, Ran[]> Ran, string Says)> Stories = new()
    {
        ["quiet"] = (run => [.. Steady(), Place, Track], "nothing changed"),
        ["broke"] = (run => [.. Steady(), run == 7 ? Place.Fails() : Place, Track], "1 broke"),
        ["fixed"] = (run => [.. Steady(), run is 5 or 6 ? Place.Fails() : Place, Track], "1 fixed"),
        ["failing"] = (run => [.. Steady(), run >= 5 ? Place.Fails() : Place, Track], "1 still failing"),
        ["always-failing"] = (run => [.. Steady(), Place.Fails(), Track], "1 always failing"),
        ["flaky"] = (run => [.. Steady(), run % 2 == 1 ? Place.Fails() : Place, Track], "1 broke, 1 flaky"),
        ["slower"] = (run => [.. Steady(), run >= 6 ? Place with { Ms = 1000 } : Place, Track], "1 slower"),
        ["behaviour-changed"] = (run => [.. Steady(), run == 7 ? Place with { Calls = ["POST /orders Orders", "GET /stock Orders"] } : Place, Track], "1 behaviour changed"),
        ["new-dependency"] = (run => [.. Steady(), run == 7 ? Place with { Calls = ["POST /orders Orders", "GET /prices Pricing"] } : Place, Track], "1 behaviour changed"),
        ["new"] = (run => run == 7 ? [.. Steady(), Place, Track, new Ran("New scenario")] : [.. Steady(), Place, Track], "1 new"),
        ["absent"] = (run => run < 7 ? [.. Steady(), Place, Track, new Ran("Old scenario")] : [.. Steady(), Place, Track], "1 absent"),
        ["partial"] = (run => run < 7 ? [.. Steady(), Place, Track] : [Place, Track], "nothing changed"),
    };

    public static TheoryData<string> EveryStory => [.. Stories.Keys];

    /// <summary>Six runs of both projects recorded, and the seventh run, neither recorded nor merged yet. A project with nothing to run in one of the six did not run.</summary>
    private protected (ProjectRun Orders, ProjectRun Payments) SevenRuns(Func<int, Ran[]> orders, Func<int, Ran[]>? payments = null, string? ordersSuite = Orders, string? paymentsSuite = Payments, string kind = "gh",
        bool saysItsRun = true, int apart = 40)
    {
        for (var run = 1; run <= 6; run++)
        {
            _world.Run(ordersSuite, run, $"r{run}/orders", orders(run), kind);
            if ((payments ?? Quiet)(run) is { Length: > 0 } ran)
                _world.Run(paymentsSuite, run, $"r{run}/payments", ran, kind, second: apart);
            _world.Record(_world.In($"r{run}"));
        }
        return (_world.Run(ordersSuite, 7, "r7/orders", orders(7), kind, saysItsRun: saysItsRun), _world.Run(paymentsSuite, 7, "r7/payments", (payments ?? Quiet)(7), kind, second: apart, saysItsRun: saysItsRun));
    }

    private protected Merged Merge(string to = "out") => _world.Merge(Seven, to, _world.In("r7"));

    /// <summary>A project's data file on its own, as an artifact of it is: what a reader of the merged file has of each project.</summary>
    private protected string Alone(ProjectRun run)
    {
        var folder = Directory.CreateDirectory(run.Folder + "-alone").FullName;
        File.Copy(run.Data, Path.Combine(folder, "TestRunReport.json"), overwrite: true);
        return folder;
    }

    private protected JsonElement Asked(string report, params string[] more)
    {
        var said = _world.Query(Seven, ["history", report, "--json", .. more]);
        Assert.True(said.Exit == 0, said.ToString());
        return JsonDocument.Parse(said.Out).RootElement;
    }

    /// <summary>A reading's rows without their addresses, which are the report's own.</summary>
    private protected static string[] Rows(JsonElement answer, string? suite = null) =>
        [.. answer.GetProperty("items").EnumerateArray()
            .Where(row => suite is null || row.GetProperty("suite").GetString() == suite)
            .Select(row => string.Join(" | ", new[] { "stableId", "scenario", "result", "primary", "verdicts", "evidence", "series", "runsSeen", "failingSince", "durationP95Ms" }.Select(key => row.GetProperty(key).GetRawText())))
            .Order(StringComparer.Ordinal)];
}
