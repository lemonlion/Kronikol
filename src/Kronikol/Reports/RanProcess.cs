using Kronikol.History;
using Kronikol.Reports.Merge;

namespace Kronikol.Reports;

/// <summary>A test as a process of a run ended it, and what is written down of it where it failed.</summary>
internal readonly record struct RanTest(EarlierProcess.RanScenario Ran, int? Milliseconds, string Feature, string Name, string? Error, int? Attempt);

/// <summary>
/// A process of a run by one of its files (#231, plans/HISTORY_READING_PLAN.md 5.1): which it is, how each of its tests ended, and the processes it names before it. The one that is about to
/// write is made of its own tests, and one that was killed before its <c>Run.json</c> of the fragment or the report it left, so that what the next process is handed on is worked out in one
/// way whether the one before it finished or not (<see cref="EarlierProcess.MarkedBy"/>).
/// </summary>
/// <param name="Run">The id of the run.</param>
/// <param name="At">When it ended.</param>
/// <param name="Report">The report it writes; null where a fragment does not say.</param>
/// <param name="Suite">Its suite.</param>
/// <param name="Host">What its tests ran on; null where nothing says.</param>
/// <param name="Tests">Its tests, in the order its file has them. What is not a test is each process's own, and no later one runs it again.</param>
internal sealed record RanProcess(string Run, DateTimeOffset At, string? Report, string? Suite, string? Host, IReadOnlyList<RanTest> Tests)
{
    /// <summary>The processes of the run it names as those before it, as it left them.</summary>
    public IReadOnlyList<EarlierProcess> Named { get; init; } = [];

    /// <summary>The Kronikol that wrote it.</summary>
    public string? KronikolVersion { get; init; }

    /// <summary>What tells it from the others of its run.</summary>
    public ProcessMark Mark { get; private init; } = new(Run, ToTheSecond(At), Suite, Host, Tests.Count, ProcessMark.HashOf(Tests.Select(test => (test.Ran.StableId, RunProcesses.IsFailure(test.Ran.Result)))))
    {
        Took = ProcessMark.TookOf(Tests.Select(test => (test.Ran.StableId, test.Milliseconds)))
    };

    public int Failed => Tests.Count(test => RunProcesses.IsFailure(test.Ran.Result));

    /// <summary>What is written down of its failures.</summary>
    public IReadOnlyList<EarlierFailure> Failures => EarlierProcess.Shortened(Tests.Where(test => RunProcesses.IsFailure(test.Ran.Result))
        .Select(test => new EarlierFailure(test.Ran.StableId, test.Ran.Test, test.Feature, test.Name, test.Error, test.Attempt is > 1 ? test.Attempt : null, NeverEnded: test.Ran.Result == RunProcesses.NeverEnded)));

    /// <summary>The process that is about to write.</summary>
    public static RanProcess Of(string run, DateTimeOffset at, string report, string? suite, string host, Feature[] features) => new(run, at, report, suite, host, TestsOf(features, suite));

    /// <summary>One by its fragment, which says a test that never ended as the ledger does, whatever the run's report has it as.</summary>
    public static RanProcess Of(HistoryFragment fragment)
    {
        var (roster, run) = (fragment.Roster, fragment.Run);
        return new RanProcess(run.Id, run.At, fragment.Report, run.Suite, fragment.Host, [.. Enumerable.Range(0, roster.Count).Where(i => run.ResultAt(i) != HistoryFormat.NotATest)
            .Select(i => new RanTest(new EarlierProcess.RanScenario(run.ResultAt(i), roster.Ids[i], fragment.TestKeys?[i]), run.DurationAt(i), roster.Features[i], roster.Names[i], run.ErrorAt(i), run.AttemptAt(i)))])
        {
            Named = fragment.EarlierProcesses, KronikolVersion = fragment.Generator, Mark = ProcessMark.Of(fragment)
        };
    }

    /// <summary>One by its data file, which names the processes of its own report alone.</summary>
    /// <param name="run">The run the file says it is of.</param>
    /// <param name="name">The file's name, without its extension.</param>
    /// <param name="report">What it holds.</param>
    public static RanProcess Of(string run, string name, MergeableReport report)
    {
        // A data file does not say the architecture. One that ran where this process does says no more by that.
        var host = HistoryHost.Of(report.Environment?.Os, report.Environment?.Runtime);
        host = HistoryHost.IsOne(host, HistoryHost.Current) ? HistoryHost.Current : host;
        return new RanProcess(run, new DateTimeOffset(report.EndTime.ToUniversalTime()), name, report.Suite, host, TestsOf(report.Features, report.Suite))
        {
            Named = [.. report.EarlierProcesses.Select(process => process with { Report = process.Report ?? name, Host = process.Host ?? host })], KronikolVersion = report.KronikolVersion
        };
    }

    private static RanTest[] TestsOf(Feature[] features, string? suite) =>
        [.. features.SelectMany(f => (f.Scenarios ?? []).Where(s => !s.NotATest).Select(s =>
            new RanTest(new EarlierProcess.RanScenario(EarlierProcess.ResultOf(s), ScenarioStableId.For(suite, f, s), RunProcesses.TestKey(s.Id)), HistoryRunBuilder.Milliseconds(s.Duration), f.DisplayName, s.DisplayName, s.ErrorMessage, s.Attempt)))];

    /// <summary>A time as every file of a run has it.</summary>
    private static DateTimeOffset ToTheSecond(DateTimeOffset at) => at.ToUniversalTime() is var utc ? utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerSecond)) : at;

    /// <summary>
    /// The process as its <c>Run.json</c> has it, or would have had it: with what it ran again of the ones before it taken off those, and those results of its own that stand for
    /// their tests.
    /// </summary>
    /// <param name="before">The processes of the run before it, as they left each other.</param>
    public RunManifest After(IReadOnlyList<EarlierProcess> before)
    {
        var (marked, own) = EarlierProcess.MarkedBy(this, before);
        return Manifest(marked, own);
    }

    /// <summary>The same where nothing says what every process before it ran, but for what it wrote down of them itself (<paramref name="before"/>, with that among them).</summary>
    public RunManifest AsItSays(IReadOnlyList<EarlierProcess> before) => Manifest(before, EarlierProcess.OwnOf(this, before));

    private RunManifest Manifest(IReadOnlyList<EarlierProcess> before, IReadOnlyList<EarlierProcess.RanScenario> own) => new()
    {
        Run = Run, At = Mark.At, Suite = Suite, Report = Report, Host = Host, KronikolVersion = KronikolVersion, ProcessId = Mark.Id, Process = EarlierProcess.NumberAfter(before), ResultsHash = Mark.ResultsHash, TimesHash = Mark.Took,
        Scenarios = Tests.Count, Failed = Failed, Ran = own, Failures = Failures, EarlierProcesses = before
    };
}
