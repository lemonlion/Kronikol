using System.Globalization;
using System.Text.Json;
using Kronikol.History;

namespace Kronikol.Reports;

/// <summary>
/// A process of a run that wrote into the same reports folder before a later process of the same run (#231,
/// plans/HISTORY_READING_PLAN.md 5.1): a runner's retry extension, or a second step of one CI job. The later one's report replaces the
/// earlier one's, so each process writes down the ones before it, in its <c>Run.json</c>, its history fragment and its mergeable data
/// file: where each one's files were kept, and what it failed. Nothing a reader has to know then depends on what a rotation kept, or on
/// which of a job's files an artifact holds, and a merge that is given the last report alone is red where the run was red.
/// </summary>
internal sealed record EarlierProcess
{
    /// <summary>The most of a failure's error that is written down.</summary>
    internal const int ErrorLimit = 200;

    /// <summary>The most failures of a process whose error is written down, the first by name. Every failure is, however many: which of them a later process runs again nobody knows yet.</summary>
    internal const int MaxErrors = 1000;

    /// <summary>
    /// How long before a process an earlier one of its run can have ended, where the id is one a host made. A host that builds <c>HistoryRunId</c> from a CI variable gives
    /// every run on a developer's machine one id, and without a limit the list would hold failures of weeks ago.
    /// </summary>
    internal static readonly TimeSpan OneRun = TimeSpan.FromDays(1);

    /// <summary>
    /// Its place among the processes of the run that wrote into the folder, the first 1. It says the order they ran in, which no clock does that is set
    /// back between two of them, and by it a failure says which process ran it again.
    /// </summary>
    public int Number { get; init; }

    /// <summary>The id it gave itself (<see cref="ProcessMark.Id"/>); null where nothing says, as of one on an older Kronikol.</summary>
    public string? Id { get; init; }

    /// <summary>Where its files are kept, relative to the reports folder (<c>runs/gh_7_1</c>); null where they are not.</summary>
    public string? Directory { get; init; }

    /// <summary>When it ended, in UTC to the second.</summary>
    public required DateTimeOffset At { get; init; }

    /// <summary>The report it wrote, its file name without the extension: two reports of one run can share a folder. Null in a file that names no other than its own.</summary>
    public string? Report { get; init; }

    /// <summary>The names it drew the same run under before that one: one process of a host that writes each of its runs as a full report and a short one.</summary>
    public IReadOnlyList<string> AlsoReports { get; init; } = [];

    public string? Suite { get; init; }

    /// <summary>What it ran on (<see cref="HistoryHost"/>), or null where the file that names it ran on the same: another target framework is another leg of the run and no retry.</summary>
    public string? Host { get; init; }

    /// <summary>How many scenarios it held, and how many of them failed, as its <c>Run.json</c> counts them.</summary>
    public int Scenarios { get; init; }
    public int Failed { get; init; }

    /// <summary>What it ran and which of it failed, hashed (<see cref="ProcessMark.HashOf"/>); null where nothing says.</summary>
    public string? ResultsHash { get; init; }

    /// <summary>How long its tests took, hashed (<see cref="ProcessMark.TookOf"/>); null where nothing says.</summary>
    public string? TimesHash { get; init; }

    /// <summary>How many of the scenarios it passed no later process has given a verdict since; null where nothing says.</summary>
    public int? PassedAlone { get; init; }

    /// <summary>How many of those it gave no verdict no later process has run since.</summary>
    public int SkippedAlone { get; init; }

    /// <summary>Its scenarios that no later process has given a result since, which <c>Run.json</c> alone holds: what the next process counts from. Null where nothing says.</summary>
    public IReadOnlyList<RanScenario>? Left { get; init; }

    /// <summary>What it failed.</summary>
    public IReadOnlyList<EarlierFailure> Failures { get; init; } = [];

    /// <summary>
    /// Whether a test of its suite was seen to keep the id its framework gave it from one process to the next, so that another id is another test. Handed
    /// on to processes that meet none of the tests that showed it, and to a reader that has not the files of those that did.
    /// </summary>
    public bool TestIdsHold { get; init; }

    /// <summary>The failures that are counted and not named: an older Kronikol's <c>Run.json</c> does no more, where its run left no fragment.</summary>
    public int Unnamed => Math.Max(0, Failed - Failures.Count);

    /// <summary>Whether it had scenarios that no later process ran and that nothing but its own report has, or may have had: a run without that report is known not to be whole.</summary>
    public bool RanAlone => PassedAlone is null or > 0 || SkippedAlone > 0 || Unnamed > 0;

    /// <summary>
    /// Whether scenarios it alone ran, as far as the processes after it say, can be there all the same, from one before it that is: how many of them are, a number does not say. Set by
    /// whoever lays a run's processes over each other, and written nowhere.
    /// </summary>
    public bool MayBeInOneBefore { get; init; }

    /// <summary>The process where its own file is not here, among those of its report, suite and host before it: what each failed, and whether what it passed is here.</summary>
    internal EarlierProcess Missing(IReadOnlyCollection<(IReadOnlyList<EarlierFailure> Failures, bool HasPasses)> before)
    {
        // A test that recovered had passed in none before it. Where that is all it passed, all of it is missing.
        bool FailedAgain(EarlierFailure f) => Failures.Any(own => own.StableId == f.StableId && (own.Test is null || f.Test is null || own.Test == f.Test));
        var recovered = before.SelectMany(one => one.Failures).Where(f => f.RanAgainBy == Number && !FailedAgain(f)).Select(f => (f.StableId, f.Test)).Distinct().Count();
        return this with { MayBeInOneBefore = recovered < Scenarios - Failed && before.Any(one => one.HasPasses) };
    }

    /// <summary>A scenario as a process ended it: its result in the ledger's alphabet, its stable id, and its test's.</summary>
    internal readonly record struct RanScenario(char Result, string StableId, string? Test)
    {
        public override string ToString() => Test is null ? Result + StableId : $"{Result}{StableId}/{Test}";
    }

    // ─── What a process says of itself ─────────────────────────

    /// <summary>What a scenario ended as in the ledger's alphabet: no verdict where it is not a test, or the runner never gave one; but one the host has reported as failed is a failure.</summary>
    internal static char ResultOf(Scenario scenario) =>
        scenario.NotATest ? HistoryFormat.NotATest
        : !scenario.ResultDefaulted ? HistoryFormat.ResultChar(scenario.Result)
        : scenario.Result == ExecutionResult.Failed ? RunProcesses.NeverEnded : HistoryFormat.Unknown;

    /// <summary>What is written down of a process's failures: all of them by name, with the first of each error, but for those past the first thousand.</summary>
    internal static IReadOnlyList<EarlierFailure> Shortened(IEnumerable<EarlierFailure> failures) =>
        [.. failures.OrderBy(f => f.Feature, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal)
            .Select((f, n) => f with { Error = f.Error is null || n >= MaxErrors ? null : FailureText.Truncate(f.Error, ErrorLimit) })];

    /// <summary>The process with what is left of it counted.</summary>
    internal EarlierProcess Counted() => Left is null ? this : this with
    {
        PassedAlone = Left.Count(ran => RunProcesses.IsVerdict(ran.Result) && !RunProcesses.IsFailure(ran.Result)),
        SkippedAlone = Left.Count(ran => !RunProcesses.IsVerdict(ran.Result))
    };

    /// <summary>Its scenarios that stand as it left them, as far as they are known: every one, or what it failed.</summary>
    internal IEnumerable<RanScenario> Standing() => Left ?? Failures.Where(f => f.RanAgainBy is null).Select(ItsScenario);

    private static RanScenario ItsScenario(EarlierFailure failure) => new(failure.NeverEnded ? RunProcesses.NeverEnded : HistoryFormat.Failed, failure.StableId, failure.Test);

    // ─── What a process writes down of the ones before it ──────

    /// <summary>
    /// The processes of <paramref name="run"/> as the last of them left them written, oldest first and that one last, those that ended more than a
    /// day before <paramref name="at"/> left out; none where its <c>Run.json</c> is another run's.
    /// </summary>
    internal static IReadOnlyList<EarlierProcess> Before(RunManifest? last, string run, DateTimeOffset at) =>
        last is null || !string.Equals(last.Run, run, StringComparison.Ordinal) ? [] : [.. UpTo(last).Where(p => IsOneRun(run, p.At, at))];

    /// <summary>The processes a manifest names, and its own last.</summary>
    internal static IReadOnlyList<EarlierProcess> UpTo(RunManifest last) => [.. Numbered(last.EarlierProcesses.Append(last.Itself()))];

    /// <summary>The number of the process that comes after these.</summary>
    internal static int NumberAfter(IReadOnlyList<EarlierProcess> before) => before.Count == 0 ? 1 : before[^1].Number + 1;

    /// <summary>The processes in the order they are in, each with a number past the one before it: an older Kronikol's says none.</summary>
    private static IEnumerable<EarlierProcess> Numbered(IEnumerable<EarlierProcess> processes)
    {
        var last = 0;
        foreach (var process in processes)
            yield return process with { Number = last = Math.Max(last + 1, process.Number) };
    }

    /// <summary>
    /// Whether two processes that go by one run id can be of one run, by when they ended. An id a CI provider gave is one run's for good, however long a step of it took or waited; the day
    /// (<see cref="OneRun"/>) is for one a host made.
    /// </summary>
    internal static bool IsOneRun(string run, DateTimeOffset one, DateTimeOffset other) => HistoryRunBuilder.IsAProvidersRunId(run) || (one - other).Duration() <= OneRun;

    /// <summary>The processes, each with the folder that holds its files now, found by what the folder's own <c>Run.json</c> says, since a pruned folder's name is given to a later one.</summary>
    internal static IReadOnlyList<EarlierProcess> WhereTheyAre(IReadOnlyList<EarlierProcess> processes, string reportsDirectory, string run)
    {
        var kept = ReportFolders.RetainedRuns(reportsDirectory).Where(r => string.Equals(r.Manifest.Run, run, StringComparison.Ordinal)).ToList();
        return [.. processes.Select(process => process with { Directory = FolderOf(process) })];

        // By its number, which a folder's Run.json says as this one's does; an older Kronikol's says when it ended, and by that alone.
        string? FolderOf(EarlierProcess process)
        {
            bool IsIt(RetainedRun r) => r.Manifest.At == process.At && r.Manifest.Suite == process.Suite && (r.Manifest.Report ?? process.Report) == process.Report;
            if ((kept.Find(r => r.Manifest.Process == process.Number && IsIt(r)) ?? kept.Find(r => r.Manifest.Process is null && IsIt(r))
                 // One whose number was worked out from what a killed process left, and fits none of them.
                 ?? kept.Find(r => IsIt(r) && !processes.Any(other => other.Number == r.Manifest.Process && other.At == r.Manifest.At))) is not { } its)
                return null;
            kept.Remove(its);
            return $"{ReportFolders.RunsFolderName}/{Path.GetFileName(its.Directory)}";
        }
    }

    /// <summary>Whether it is an earlier process of the leg of the run a process is of: of its report, its suite and its host, as far as both say theirs.</summary>
    internal bool IsOf(string? report, string? suite, string? host) => Wrote(report) && string.Equals(Suite, suite, StringComparison.Ordinal) && HistoryHost.IsOne(Host, host);

    /// <summary>Whether it wrote the report, under whichever of its names, as far as both say.</summary>
    internal bool Wrote(string? report) => Report is null || report is null || string.Equals(Report, report, StringComparison.Ordinal) || AlsoReports.Contains(report, StringComparer.Ordinal);

    /// <summary>
    /// What a process writes down of the ones before it: those of its report, suite and host with what it ran again taken off, and the others as they were. And its own
    /// scenarios whose result is its own: a test it skipped that had been passed or failed stands as that one left it.
    /// </summary>
    internal static (IReadOnlyList<EarlierProcess> Before, IReadOnlyList<RanScenario> Own) MarkedBy(RanProcess process, IReadOnlyList<EarlierProcess> before)
    {
        var processes = before.ToArray();
        var leg = Enumerable.Range(0, processes.Length).Where(p => processes[p].IsOf(process.Report, process.Suite, process.Host)).ToList();
        var ran = process.Tests.Select(test => new ProcessRow(test.Ran.StableId, test.Ran.Test, test.Ran.Result, null)).ToArray();
        // Whether the framework's ids hold from process to process, by any test that is met again under the one it had.
        var known = leg.Exists(p => processes[p].TestIdsHold);
        var met = leg.SelectMany(p => processes[p].Standing().Select(its => (its.StableId, its.Test)).Concat(processes[p].Failures.Select(f => (f.StableId, f.Test)))).Where(test => test.Test is not null).ToHashSet();
        var idsHold = known || ran.Any(r => r.Test is not null && met.Contains((r.Id, r.Test)));
        // This one is the first to know it: until now none had met a test again, so whatever one of them seemed to have run again was another test.
        if (idsHold && !known)
            foreach (var p in leg)
                processes[p] = processes[p].NoneRanAgain(before);

        // What the processes before this one came to on its report, suite and host: each test once, where the result that stands for it was given.
        var held = leg.SelectMany(p => processes[p].Standing().Select(its => (Process: p, Ran: its))).ToList();

        // What this one ran again of it. A test it gave no verdict keeps the one it had, and is none of this one's to hand on.
        var goesTo = RunProcesses.Over([.. held.Select(h => new RunProcesses.HeldRow(h.Ran.StableId, h.Ran.Test is null ? [] : [h.Ran.Test], h.Ran.Result))], ran, idsHold);
        bool IsLeftAsItWas(int i) => goesTo[i] is { } at && RunProcesses.IsVerdict(held[at].Ran.Result) && !RunProcesses.IsVerdict(ran[i].Result);
        var again = Enumerable.Range(0, ran.Length).Where(i => goesTo[i] is not null && !IsLeftAsItWas(i)).Select(i => goesTo[i]!.Value).ToHashSet();
        var number = NumberAfter(before);
        var byProcess = Enumerable.Range(0, held.Count).ToLookup(h => held[h].Process);
        foreach (var p in leg)
        {
            var (one, its) = (processes[p], byProcess[p]);
            var failed = its.Where(h => again.Contains(h) && RunProcesses.IsFailure(held[h].Ran.Result)).GroupBy(h => (held[h].Ran.StableId, held[h].Ran.Test)).ToDictionary(g => g.Key, g => g.Count());
            bool RanAgain(EarlierFailure f) => f.RanAgainBy is null && failed.GetValueOrDefault((f.StableId, f.Test)) > 0 && failed[(f.StableId, f.Test)]-- > 0;
            processes[p] = (one with
            {
                Left = one.Left is null ? null : [.. its.Where(h => !again.Contains(h)).Select(h => held[h].Ran)],
                Failures = [.. one.Failures.Select(f => RanAgain(f) ? f with { RanAgainBy = number } : f)],
                TestIdsHold = idsHold
            }).Counted();
        }
        return (processes, [.. process.Tests.Where((_, i) => !IsLeftAsItWas(i)).Select(test => test.Ran)]);
    }

    /// <summary>
    /// The scenarios of a process whose result is its own, where nothing but its own list, which it has marked already, says what the ones before it ran: all but those it gave no
    /// verdict and that stand as failures there. What they passed is not known, so a skip over a pass is taken for a test that nobody ran.
    /// </summary>
    internal static IReadOnlyList<RanScenario> OwnOf(RanProcess process, IReadOnlyList<EarlierProcess> before)
    {
        var leg = before.Where(p => p.IsOf(process.Report, process.Suite, process.Host)).ToList();
        var stands = leg.SelectMany(p => p.Standing()).Where(its => RunProcesses.IsFailure(its.Result)).ToList();
        var skipped = process.Tests.Where(test => !RunProcesses.IsVerdict(test.Ran.Result)).ToList();
        var goesTo = RunProcesses.Over([.. stands.Select(its => new RunProcesses.HeldRow(its.StableId, its.Test is null ? [] : [its.Test], its.Result))],
            [.. skipped.Select(test => new ProcessRow(test.Ran.StableId, test.Ran.Test, test.Ran.Result, null))], leg.Exists(p => p.TestIdsHold));
        var left = skipped.Where((_, i) => goesTo[i] is not null).ToList();
        return [.. process.Tests.Where(test => !left.Remove(test)).Select(test => test.Ran)];
    }

    /// <summary>
    /// The process as if no later one had given a test it failed another verdict. One whose test's id nothing says ran again as far as anybody can tell, and so did one that a process
    /// ran again which does not say its tests' ids, as no older Kronikol's does.
    /// </summary>
    private EarlierProcess NoneRanAgain(IReadOnlyList<EarlierProcess> processes)
    {
        bool SaysItsTests(int number) => processes.FirstOrDefault(process => process.Number == number) is not { } its
            || its.Standing().Select(ran => ran.Test).Concat(its.Failures.Select(failure => failure.Test)).All(test => test is not null);
        bool IsGivenBack(EarlierFailure failure) => failure.RanAgainBy is { } by && failure.Test is not null && SaysItsTests(by);
        return !Failures.Any(IsGivenBack) ? this : this with
        {
            Failures = [.. Failures.Select(f => IsGivenBack(f) ? f with { RanAgainBy = null } : f)],
            Left = Left is null ? null : [.. Left, .. Failures.Where(IsGivenBack).Select(ItsScenario)]
        };
    }

    /// <summary>
    /// For each of the process's rows, whether a later one gave it a verdict too, as that one wrote it down: for what it failed, and null for any other row. It is what says
    /// which failures of a run stand where not every process of it is here. Where all are, the rows of the one that ran a failure again say it, and it is null for that too;
    /// a failure that none ran again stands there as well, whatever is beside it: a data file has a result that the runner never gave as a pass.
    /// </summary>
    /// <param name="rows">The process's rows.</param>
    /// <param name="allAreHere">Whether every process of the run has its own rows here.</param>
    internal IReadOnlyList<bool?> RanAgain(IReadOnlyList<(string Id, string? Test, char Result)> rows, bool allAreHere)
    {
        var failures = Failures.GroupBy(f => f.StableId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        return [.. rows.Select(row =>
        {
            // The ledger's word for a test that never ended does not say that the run's report has it as failed.
            if (!RunProcesses.IsFailure(row.Result) && row.Result != HistoryFormat.Unknown || !failures.TryGetValue(row.Id, out var its)
                || its.FindIndex(f => (f.Test is null || row.Test is null || f.Test == row.Test) && (f.NeverEnded || row.Result != HistoryFormat.Unknown)) is not (>= 0 and var at))
                return (bool?)null;
            var ranAgain = its[at].RanAgainBy is not null;
            its.RemoveAt(at);
            return ranAgain && allAreHere ? null : ranAgain;
        })];
    }

    // ─── As a file holds them ──────────────────────────────────

    /// <summary>
    /// The processes as JSON members. What a process has in common with the one whose file it is, given here, is left out; <paramref name="ids"/>
    /// writes the scenarios the next process counts from, which <c>Run.json</c> alone holds; and <paramref name="error"/> is what becomes of an error's text.
    /// </summary>
    internal static object[] Json(IEnumerable<EarlierProcess> processes, string? report, string? suite, string? host, bool ids = false, Func<string, string>? error = null) =>
        [.. processes.Select(p =>
        {
            var json = new Dictionary<string, object?> { ["process"] = p.Number };
            if (p.Id is not null) json["id"] = p.Id;
            if (p.Directory is not null) json["directory"] = p.Directory;
            json["at"] = p.At.ToUniversalTime().ToString(RunManifest.DateFormat, CultureInfo.InvariantCulture);
            if (p.Report is not null && p.Report != report) json["report"] = p.Report;
            if (p.AlsoReports.Count > 0) json["alsoReports"] = p.AlsoReports.ToArray<object>();
            // An empty one is none: a compressed file leaves a null out, and it would read as this file's own.
            if (p.Suite != suite) json["suite"] = p.Suite ?? "";
            if (p.Host is not null && p.Host != host) json["host"] = p.Host;
            json["scenarios"] = p.Scenarios;
            json["failed"] = p.Failed;
            if (p.ResultsHash is not null) json["resultsHash"] = p.ResultsHash;
            if (p.TimesHash is not null) json["timesHash"] = p.TimesHash;
            if (p.PassedAlone is { } passed) json["passedAlone"] = passed;
            if (p.SkippedAlone > 0) json["skippedAlone"] = p.SkippedAlone;
            if (ids && p.Left is { } left) json["scenarioResults"] = Text(left);
            if (p.TestIdsHold) json["testIdsHold"] = true;
            if (p.Failures.Count > 0) json["failures"] = Json(p.Failures, error);
            return (object)json;
        })];

    internal static object[] Json(IReadOnlyList<EarlierFailure> failures, Func<string, string>? error = null) =>
        [.. failures.Select(f =>
        {
            var json = new Dictionary<string, object?> { ["stableId"] = f.StableId };
            if (f.Test is not null) json["testId"] = f.Test;
            json["feature"] = f.Feature;
            json["name"] = f.Name;
            if (f.Error is not null) json["error"] = error is null ? f.Error : error(f.Error);
            if (f.Attempt is { } attempt) json["attempt"] = attempt;
            if (f.NeverEnded) json["neverEnded"] = true;
            if (f.RanAgainBy is { } by) json["ranAgainBy"] = by;
            return (object)json;
        })];

    /// <summary>
    /// Writes what <see cref="Json(IEnumerable{EarlierProcess}, string?, string?, string?, bool, Func{string, string}?)"/> gives. By hand: a test host that turned reflection
    /// off for its JSON can write no data file, and still its <c>Run.json</c> and its fragment, which are written so too. An object of nothing but values, as each failure is, takes
    /// one line of an indented file.
    /// </summary>
    internal static void Write(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null: writer.WriteNullValue(); break;
            case string text: writer.WriteStringValue(text); break;
            case int number: writer.WriteNumberValue(number); break;
            case bool flag: writer.WriteBooleanValue(flag); break;
            case object[] items:
                writer.WriteStartArray();
                foreach (var item in items)
                    Write(writer, item);
                writer.WriteEndArray();
                break;
            case IReadOnlyDictionary<string, object?> members when writer.Options.Indented && members.Values.All(member => member is null or string or int or bool):
            {
                var line = new System.Buffers.ArrayBufferWriter<byte>();
                using (var compact = new Utf8JsonWriter(line, new JsonWriterOptions { Encoder = writer.Options.Encoder }))
                    Write(compact, value);
                writer.WriteRawValue(line.WrittenSpan, skipInputValidation: true);
                break;
            }
            case IReadOnlyDictionary<string, object?> members:
                writer.WriteStartObject();
                foreach (var (name, member) in members)
                {
                    writer.WritePropertyName(name);
                    Write(writer, member);
                }
                writer.WriteEndObject();
                break;
            default: throw new ArgumentException($"no JSON is written of a {value.GetType()}", nameof(value));
        }
    }

    internal static string Text(IEnumerable<RanScenario> ran) => string.Join(' ', ran);

    internal static IReadOnlyList<RanScenario>? ParseScenarios(string? text) =>
        text is null ? null : [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(ran => ran.Length > 1)
            .Select(ran => ran[1..].Split('/', 2) is [var id, var test] ? new RanScenario(ran[0], id, test) : new RanScenario(ran[0], ran[1..], null))];

    /// <summary>The processes a file names; what it leaves out is its own, given here. One that does not say when it ended is no process anybody can tell from another.</summary>
    internal static IReadOnlyList<EarlierProcess> Parse(JsonElement file, string? report, string? suite, string? host) =>
        file.ValueKind == JsonValueKind.Object && file.TryGetProperty("earlierProcesses", out var list) ? ParseList(list, report, suite, host) : [];

    /// <summary>The same of the list alone.</summary>
    internal static IReadOnlyList<EarlierProcess> ParseList(JsonElement list, string? report, string? suite, string? host) =>
        list.ValueKind != JsonValueKind.Array ? []
            : [.. Numbered(list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => InstantOf(e) is not { } at ? null : new EarlierProcess
            {
                Number = NumberOf(e, "process") ?? 0,
                Id = TextOf(e, "id"),
                Directory = TextOf(e, "directory"),
                At = at,
                Report = TextOf(e, "report") ?? report,
                AlsoReports = e.TryGetProperty("alsoReports", out var names) && names.ValueKind == JsonValueKind.Array
                    ? [.. names.EnumerateArray().Where(name => name.ValueKind == JsonValueKind.String).Select(name => name.GetString()!)] : [],
                Suite = TextOf(e, "suite") is { } its ? its.Length == 0 ? null : its : suite,
                Host = TextOf(e, "host") ?? host,
                Scenarios = NumberOf(e, "scenarios") ?? 0,
                Failed = NumberOf(e, "failed") ?? 0,
                ResultsHash = TextOf(e, "resultsHash"),
                TimesHash = TextOf(e, "timesHash"),
                PassedAlone = NumberOf(e, "passedAlone"),
                SkippedAlone = NumberOf(e, "skippedAlone") ?? 0,
                Left = ParseScenarios(TextOf(e, "scenarioResults")),
                TestIdsHold = IsSet(e, "testIdsHold"),
                Failures = ParseFailures(e)
            }).OfType<EarlierProcess>())];

    internal static IReadOnlyList<EarlierFailure> ParseFailures(JsonElement of) =>
        !of.TryGetProperty("failures", out var list) || list.ValueKind != JsonValueKind.Array ? []
            : [.. list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && TextOf(e, "stableId") is { Length: > 0 })
                .Select(e => new EarlierFailure(TextOf(e, "stableId")!, TextOf(e, "testId"), TextOf(e, "feature") ?? "", TextOf(e, "name") ?? "", TextOf(e, "error"), NumberOf(e, "attempt"), NumberOf(e, "ranAgainBy"),
                    IsSet(e, "neverEnded")))];

    private static DateTimeOffset? InstantOf(JsonElement e) =>
        DateTimeOffset.TryParse(TextOf(e, "at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

    private static bool IsSet(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? TextOf(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? NumberOf(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
}

/// <summary>A scenario an earlier process of a run failed (<see cref="EarlierProcess"/>).</summary>
/// <param name="StableId">Its stable id.</param>
/// <param name="Test">Its test's id, as <see cref="RunProcesses.TestKey"/> writes it.</param>
/// <param name="Feature">The feature's name.</param>
/// <param name="Name">The scenario's.</param>
/// <param name="Error">The first of its error; null where it had none.</param>
/// <param name="Attempt">The tries it took there, where that was more than one.</param>
/// <param name="RanAgainBy">The number of the first process after it, of the same report, suite and host, that gave it a verdict; null where none did.</param>
/// <param name="NeverEnded">Whether the runner never gave it a result, and the host has such reported as failed: the ledger has it as a test nobody knows the end of.</param>
internal sealed record EarlierFailure(string StableId, string? Test, string Feature, string Name, string? Error, int? Attempt = null, int? RanAgainBy = null, bool NeverEnded = false);
