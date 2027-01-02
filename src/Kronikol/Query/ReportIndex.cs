using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Query;

/// <summary>
/// Everything <c>kronikol query</c> knows about a report without having read its payloads.
///
/// <para>A report is four layers and three of them are tiny: the narrative (features, scenarios, steps,
/// assertions), the topology (who called whom, in what order, with what status), the artifacts — and then
/// the payloads, which are the other 90-odd percent of the file. The index holds the first three in full
/// and, for the fourth, holds only a content hash, a length and a byte offset. Asking for a payload seeks
/// to that offset; nothing else ever pays for it.</para>
/// </summary>
internal sealed class ReportIndex : IDisposable
{
    public required string Path { get; init; }

    /// <summary>The file's size on disk, compressed or not: what <c>summary</c> prints as <c>sizeBytes</c>.</summary>
    public long FileLength { get; init; }

    /// <summary>The form the file was written in, read from its first bytes (plans/REPORT_FORMAT_PLAN.md 4.1).</summary>
    public Kronikol.Compression.ReportForm Form { get; set; }

    /// <summary>
    /// The length of the JSON the file holds: decoded for a compressed file, and the file's own length for a JSON one.
    /// Offsets in the index are positions in that JSON, so payload reads bound themselves by this, never by
    /// <see cref="FileLength"/> (F17).
    /// </summary>
    public long JsonLength { get; set; }

    /// <summary>
    /// The decoded JSON of a compressed file, which payload reads seek in instead of the file; null for a JSON file,
    /// whose payloads are read from the file itself. Disposing the index deletes it when it is held in a temporary file.
    /// </summary>
    internal Kronikol.Compression.ReportSnapshot? Snapshot { get; set; }

    public void Dispose() => Snapshot?.Dispose();

    /// <summary>
    /// When the file was last written, as the scan's own handle saw it. With <see cref="FileLength"/> it is
    /// how a later payload read knows the file is still the one these offsets index.
    /// </summary>
    public DateTime LastWriteUtc { get; init; }
    public string? KronikolVersion { get; set; }

    /// <summary>On a report that marks its assertions, a step without the mark is not one.</summary>
    internal void SettleAssertionMarks()
    {
        if (!AssertionMark.MarksAssertions(KronikolVersion))
            return;
        foreach (var scenario in Scenarios)
            foreach (var (_, _, step) in scenario.AllSteps())
                step.Assertion ??= false;
    }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }

    /// <summary>When the run began and when it ended, to the second as the file writes them; null where one is missing or is no time.</summary>
    public DateTimeOffset? Started => TimeOf(StartTime);
    public DateTimeOffset? Ended => TimeOf(EndTime);

    internal static DateTimeOffset? TimeOf(string? written) =>
        DateTimeOffset.TryParse(written, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time) ? time : null;

    /// <summary>
    /// Run identity, from the report's <c>ciMetadata</c> and <c>environment</c> blocks (3.1.0+).
    /// <see cref="CiProvider"/> is <c>None</c> on a report generated off CI and null on a file written
    /// by an older Kronikol - the two are different answers, and only the first is a fact about the run.
    /// This is what a downloaded artifact is identified by, and what a baseline comparison keys on.
    /// </summary>
    public string? CiProvider { get; set; }
    public string? CiBranch { get; set; }
    public string? CiCommitSha { get; set; }
    public string? CiBuildNumber { get; set; }
    public string? CiRunId { get; set; }

    /// <summary>Which try of <see cref="CiRunId"/> this run is - the only field that tells a re-run apart.</summary>
    public string? CiRunAttempt { get; set; }
    public string? CiRepository { get; set; }
    public string? CiPipelineUrl { get; set; }
    public string? EnvironmentOs { get; set; }
    public string? EnvironmentRuntime { get; set; }

    /// <summary>The run was on CI and said so - not merely "the file declares the block".</summary>
    public bool OnCi => CiProvider is not null and not "None";

    public List<ScenarioEntry> Scenarios { get; } = [];

    /// <summary>
    /// The calls of the root <c>background</c> block, made outside every scenario (5.16.0). Only the parties verb reads
    /// them, as the run resolved its parties over them; every other verb reads a scenario's calls.
    /// </summary>
    public List<InteractionEntry> BackgroundInteractions { get; } = [];
    public List<ReportDiagnosticEntry> Diagnostics { get; } = [];

    /// <summary>The run's declared service id (#190), or null when the report declares none.</summary>
    public string? ServiceId { get; set; }

    /// <summary>The ids the file's run is recorded under (<c>runIds</c>, #230), the newest last: several for a merge of several runs, none for a file that does not say.</summary>
    public List<string> RunIds { get; } = [];

    /// <summary>The release that was the first to find the report's suite (<c>suiteFoundSince</c>, #194), or null: its scenarios' ids were computed without one until then.</summary>
    public string? SuiteFoundSince { get; set; }

    /// <summary>The file is a merge that is known not to hold all its runs ran (<c>partial</c>, #231): what is not in it was not taken out of the suite.</summary>
    internal bool Partial { get; set; }

    /// <summary>The report carries the parties block (#190): the run declared something. Its rows are <see cref="Parties"/>.</summary>
    public bool HasParties { get; set; }

    /// <summary>The parties block's rows as written, sorted by name; empty when the report has no block.</summary>
    public List<ReportPartyEntry> Parties { get; } = [];

    /// <summary>
    /// The run's HistoryShapeTemplates as the file records them (#192), in order; empty when the file has no block, which
    /// from 5.19.0 means the run had no rules and before it means the file cannot say (<see cref="KronikolVersion"/>).
    /// </summary>
    public List<History.HistoryShapeTemplate> ShapeTemplates { get; } = [];

    /// <summary>Every distinct body in the file, keyed by its <c>b:</c> address.</summary>
    public Dictionary<string, BodyEntry> Bodies { get; } = [];

    /// <summary>
    /// Whether this report was produced by a Kronikol new enough to carry step attribution and assertion
    /// failure detail. An older file answers the same questions through the slower path of parsing its
    /// diagrams, and every command says so rather than quietly returning less.
    /// </summary>
    public bool Enriched { get; set; }

    /// <summary>True when the file is the mergeable superset rather than the standard report.</summary>
    public bool Mergeable { get; set; }

    /// <summary>
    /// How many payload <see cref="FileStream"/>s have been opened over this report so far — every
    /// payload open goes through <see cref="PayloadReader.Open"/>, which counts here. The deterministic
    /// observable the perf tests assert on instead of wall-clock (plans/QUERY_PERF_PLAN.md §4.2): a bulk
    /// command reads its thousands of bodies over one shared handle, and a regression to
    /// open-per-body fails those tests rather than just showing up as a slow report. Instance state,
    /// not static, so parallel test runs cannot race it.
    /// </summary>
    public int PayloadOpens { get; set; }

    /// <summary>
    /// How many bodies a command read out of the file, each distinct body once (<see cref="BodyCache.Raw"/>): what tells a
    /// command that reads a few bodies from one that reads them all, since the one handle it opens is opened either way.
    /// </summary>
    public int BodyReads { get; set; }

    /// <summary>
    /// How many times a command worked out the party table (#192): once for <c>origin</c> or <c>cause</c>, and never for a
    /// command that reads neither, since on a report without the block it is resolved over every call.
    /// </summary>
    public int PartyTableReads { get; set; }

    /// <summary>The mergeable format version, when the file declares one. An unknown value is fatal, not ignored.</summary>
    public int? MergeableFormatVersion { get; set; }

    /// <summary>
    /// The report's own shape version, from the root <c>formatVersion</c> key (3.1.0+). Null on every
    /// report written before it, which is a legitimate state; <see cref="ReportScanner.UnreadableVersion"/>
    /// when the key is there but is not an integer, which is not.
    /// </summary>
    public int? FormatVersion { get; set; }

    /// <summary>
    /// The suite every stableId in this report is scoped to. Null on a report written before 3.1.0, and on a merged one that holds
    /// several suites' scenarios, each of which names its own (<see cref="ScenarioEntry.Suite"/>).
    /// </summary>
    public string? Suite { get; set; }

    /// <summary>Whether the report holds several suites' scenarios (#152): a feature's name alone does not say whose it is then.</summary>
    internal bool SeveralSuites { get; private set; }

    /// <summary>The suites the report holds, in the order their scenarios first come; the one at the root for any other report than a merge of several.</summary>
    internal IReadOnlyList<string?> Suites { get; private set; } = [null];

    /// <summary>The file's <c>suites</c> (#152): for each suite of a merged report that holds several, which runs its part is from. Empty in any other.</summary>
    internal List<ReportSuiteEntry> SuiteParts { get; } = [];

    /// <summary>Whether the file is known not to hold all that the suite's runs ran (<see cref="Partial"/>), which of several suites their own parts say.</summary>
    internal bool LacksSomeOf(string? suite) =>
        SeveralSuites ? SuiteParts.Exists(part => part.Partial && string.Equals(part.Suite, suite, StringComparison.Ordinal)) : Partial;

    /// <summary>Settles, once every scenario is read, whether the report holds several suites': one that names none among some that do is a suite of its own.</summary>
    internal void SettleSuites()
    {
        SeveralSuites = Scenarios.Exists(s => s.Suite is not null);
        if (SeveralSuites)
            foreach (var scenario in Scenarios)
                scenario.SuiteShown = scenario.Suite ?? FeatureSuites.Unnamed;
        else
            foreach (var scenario in Scenarios)
                scenario.Suite = Suite;
        // Once: a diff asks it of every scenario.
        Suites = SeveralSuites ? [.. Scenarios.Select(s => s.Suite).Distinct(StringComparer.Ordinal)] : [Suite];
    }

    /// <summary>
    /// Whether the file carried a root <c>features</c> ARRAY — the one marker every Kronikol writer has
    /// always emitted, on every format version, which is why the identity gate keys on it rather than on
    /// <c>formatVersion</c> (absent on everything before 3.1.0, and legitimately so).
    /// </summary>
    /// <remarks>
    /// It has to be the array and not merely the key, so that this agrees with
    /// <c>MergeableReportReader</c>, which tests presence on a parsed document, about exactly the
    /// malformed inputs the gate exists to catch. <see cref="Scenarios"/> cannot stand in for it: an empty
    /// list is also what a real run that discovered nothing produces.
    /// </remarks>
    public bool HasFeatures { get; set; }

    public string Directory => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path)) ?? ".";

    /// <summary>
    /// The bodies an address names, by its digits: one, none, or several where they share those. It may be shorter than the
    /// address this report prints, eight digits at least, or longer, as one printed for a report where the body needed more
    /// is; the whole hash then has to bear the rest out.
    /// </summary>
    public IReadOnlyList<BodyEntry> BodiesAt(string address)
    {
        var digits = address.Length > 2 ? address[2..] : "";
        if (digits.Length is < BodyDigest.Short or > BodyDigest.Whole || !digits.All(char.IsAsciiHexDigitLower))
            return [];
        return Bodies.Values.Where(body => body.Hash.StartsWith(address, StringComparison.Ordinal)
                                           || (address.StartsWith(body.Hash, StringComparison.Ordinal)
                                               && DigestOf(body)?.Hex.StartsWith(digits, StringComparison.Ordinal) == true)).ToList();
    }

    /// <summary>A body's whole hash, read back and hashed when the file gave only its address; null when it cannot be read.</summary>
    internal BodyDigest? DigestOf(BodyEntry body) =>
        body.Digest ??= PayloadReader.Read(this, body.First) is { } text ? BodyDigest.Of(text) : null;

    public ScenarioEntry? Scenario(int ordinal) =>
        ordinal >= 0 && ordinal < Scenarios.Count ? Scenarios[ordinal] : null;
}

/// <summary>One suite of a merged report that holds several, as the file's <c>suites</c> says it (#152): what the root says of a report of one.</summary>
internal sealed class ReportSuiteEntry
{
    public string? Suite { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    public DateTimeOffset? Started => ReportIndex.TimeOf(StartTime);
    public DateTimeOffset? Ended => ReportIndex.TimeOf(EndTime);

    /// <summary>The ids its runs are recorded under, the newest last.</summary>
    public List<string> RunIds { get; } = [];

    /// <summary>The release that was the first to find it, as <see cref="ReportIndex.SuiteFoundSince"/>.</summary>
    public string? FoundSince { get; set; }

    /// <summary>The oldest Kronikol its reports were written by; null where the file does not say.</summary>
    public string? KronikolVersion { get; set; }

    /// <summary>Whether the file is known not to hold all that its runs ran, as <see cref="ReportIndex.Partial"/> says it of a report of one suite.</summary>
    public bool Partial { get; set; }

    /// <summary>The members of its <c>ciMetadata</c>, by their names in the file.</summary>
    public Dictionary<string, string?> Ci { get; } = new(StringComparer.Ordinal);
}

internal sealed class ScenarioEntry
{
    public int Ordinal { get; init; }
    public string FeatureName { get; set; } = "";

    /// <summary>The suite the scenario is of: its feature's in a merged report of several test projects, else the report's; null where neither names one.</summary>
    internal string? Suite { get; set; }

    /// <summary>The suite as a row shows it, in a report that holds several (<see cref="ReportIndex.SeveralSuites"/>); null in any other, where it goes without saying.</summary>
    internal string? SuiteShown { get; set; }

    /// <summary>What follows a scenario's name in a row: whose it is, in a report that holds several suites'.</summary>
    internal string InSuite => SuiteShown is { } suite ? $"  [{suite}]" : "";

    /// <summary>The feature's tags: <c>tags</c>, or its <c>labels</c> in a file written before 5.0.0.</summary>
    public string[] FeatureTags { get; set; } = [];

    /// <summary>
    /// Where the feature is written, when the lane supplied it - a project-relative path, the contract
    /// <see cref="Kronikol.Reports.Feature.SourceFile"/> makes. Carried on the scenario because that is
    /// the only shape the scanner produces, and because a scenario with no source of its own still
    /// belongs to a file somebody can open.
    /// </summary>
    public string? FeatureSourceFile { get; set; }
    public string Id { get; set; } = "";
    public string StableId { get; set; } = "";
    public string Name { get; set; } = "";

    // What the file says its id was computed from, where that is not the names it shows (ScenarioStableId.For, as a merge reads them back).
    internal string? FeatureStableIdName { get; set; }
    internal string? OutlineId { get; set; }
    internal bool KeyedByOutline { get; set; }
    internal string? StableIdName { get; set; }
    internal string? StableIdOutlineId { get; set; }
    internal Dictionary<string, string>? StableIdExampleValues { get; set; }

    /// <summary>
    /// The id the scenario has under <paramref name="suite"/>, or with none, computed again from what the file says of it (#194). Its own
    /// under its report's suite, unless the file lacks something its id was computed from: whoever asks for another checks that first.
    /// </summary>
    internal string StableIdUnder(string? suite) =>
        StableIdName is { } key
            ? Reports.ScenarioStableId.Compute(suite, FeatureStableIdName ?? FeatureName, key, StableIdOutlineId, StableIdExampleValues)
            : Reports.ScenarioStableId.Compute(suite, FeatureStableIdName ?? FeatureName, this is { KeyedByOutline: true, OutlineId: { } outline } ? outline : Name, OutlineId, ExampleValues);
    public string Result { get; set; } = "";
    public double DurationSeconds { get; set; }

    /// <summary>The seconds of <see cref="DurationSeconds"/> the run's first-call warm-up took; null when the scenario
    /// carries none, or the report was written before the marks (plans/WARM_UP_PLAN.md).</summary>
    public double? WarmUpSeconds { get; set; }

    /// <summary>The scenario's own time: its duration less the first-call warm-up it paid.</summary>
    public double TimeLeftSeconds => DurationSeconds - (WarmUpSeconds ?? 0);

    public bool IsHappyPath { get; set; }

    /// <summary>
    /// Not a test (the data file's <c>notATest</c>: an ingest's fold scenario, a stack's start-up): listed and marked, and
    /// in no count of the run's tests (plans/RUN_WINDOW_PLAN.md R1). Internal, so a patch adds no public member.
    /// </summary>
    internal bool NotATest { get; set; }

    /// <summary>The result is a default and no verdict (the data file's <c>resultDefaulted</c>), so history reads it as unknown, as the run's own line has it.</summary>
    internal bool ResultDefaulted { get; set; }

    /// <summary>
    /// A failure a merge put back without its steps and calls, whose own report it was not given (the data file's <c>callsUnknown</c>, #231): how many calls it made nobody
    /// knows here, which is not that it made none.
    /// </summary>
    internal bool CallsUnknown { get; set; }

    public string? ErrorMessage { get; set; }
    public string? ErrorStackTrace { get; set; }
    public string? Rule { get; set; }

    /// <summary>
    /// Where the scenario is written, when the runner knew: a project-relative path and the line of the
    /// <c>Scenario:</c> keyword. Named like <c>StepEntry</c>'s pair, but a different contract - a step's
    /// is a bare file name (see the schema).
    /// </summary>
    public string? SourceFile { get; set; }
    public int? SourceLine { get; set; }

    /// <summary>Which run of this scenario produced the result, 1-based; null when the runner said nothing.</summary>
    public int? Attempt { get; set; }

    /// <summary>
    /// The scenario's own tags, each once: <c>tags</c>, or in a file written before 5.0.0 its <c>labels</c>, less the
    /// <c>retry N</c> ones its attempt accounts for and a happy-path name, which is <see cref="IsHappyPath"/> (5.2.7),
    /// then its <c>categories</c> (plans/TAGS_PLAN.md §4.13).
    /// </summary>
    public List<string> Tags { get; } = [];

    /// <summary>The effective tags: the feature's, then the scenario's own, each once.</summary>
    public string[] EffectiveTags => ScenarioTags.Merge(FeatureTags, Tags);

    /// <summary>
    /// The tags the report's Tags row and its <c>@</c> search give the scenario: its effective tags, and Happy Path first
    /// for a happy path, which is a flag and not one of its tags (TagChips). What <c>--tag</c> reads (5.2.7).
    /// </summary>
    public string[] RowTags => IsHappyPath ? ScenarioTags.Merge([ScenarioTags.HappyPathTag], EffectiveTags) : EffectiveTags;

    // A file written before 5.0.0, read as its keys come and folded into Tags when the scenario ends, once its attempt
    // is known (the attempt is written after them).
    internal List<string> LegacyLabels { get; } = [];
    internal List<string> LegacyCategories { get; } = [];

    internal void FoldLegacyTags()
    {
        if (LegacyLabels.Count == 0 && LegacyCategories.Count == 0)
            return;
        IsHappyPath |= LegacyLabels.Any(ScenarioTags.IsHappyPathLabel);
        var own = ScenarioTags.Merge(Tags,
            LegacyLabels.Where(l => !ScenarioTags.IsHappyPathLabel(l) && !ScenarioTags.IsGeneratedRetryLabel(l, Attempt)), LegacyCategories);
        Tags.Clear();
        Tags.AddRange(own);
        LegacyLabels.Clear();
        LegacyCategories.Clear();
    }
    public Dictionary<string, string> ExampleValues { get; } = [];
    public List<StepEntry> BackgroundSteps { get; } = [];
    public List<StepEntry> Steps { get; } = [];
    public List<InteractionEntry> Interactions { get; } = [];
    public List<AnnotationEntry> Annotations { get; } = [];
    public List<AttachmentEntry> Attachments { get; } = [];
    public List<Slice> Diagrams { get; } = [];

    public string Address => "s" + Ordinal;
    public bool Failed => Result.Equals("Failed", StringComparison.OrdinalIgnoreCase);

    /// <summary>Background steps then scenario steps, addressed the way <c>stepPath</c> addresses them.</summary>
    public IEnumerable<(string Path, StepEntry Step)> TopLevelSteps()
    {
        for (var i = 0; i < BackgroundSteps.Count; i++)
            yield return ("b" + i, BackgroundSteps[i]);
        for (var i = 0; i < Steps.Count; i++)
            yield return (i.ToString(), Steps[i]);
    }

    /// <summary>Every step and sub-step, depth first, each with its dotted address.</summary>
    public IEnumerable<(string Path, int Depth, StepEntry Step)> AllSteps()
    {
        foreach (var (path, step) in TopLevelSteps())
            foreach (var found in Walk(path, 0, step))
                yield return found;

        static IEnumerable<(string, int, StepEntry)> Walk(string path, int depth, StepEntry step)
        {
            yield return (path, depth, step);
            for (var i = 0; i < step.SubSteps.Count; i++)
                foreach (var found in Walk($"{path}.{i}", depth + 1, step.SubSteps[i]))
                    yield return found;
        }
    }
}

internal sealed class StepEntry
{
    public string? Keyword { get; set; }
    public string Text { get; set; } = "";
    public string? Status { get; set; }
    public double? DurationSeconds { get; set; }
    public string? FailureMessage { get; set; }
    public string? SourceFile { get; set; }
    public int? SourceLine { get; set; }
    public string? BypassReason { get; set; }
    public string? DocString { get; set; }
    public List<string> Comments { get; } = [];
    public List<StepEntry> SubSteps { get; } = [];
    public List<AttachmentEntry> Attachments { get; } = [];

    /// <summary>
    /// Parameters rendered flat: one line per inline value, one block per table. Held as text because the
    /// only consumer prints them, and the structured form costs several times the tokens.
    /// </summary>
    public List<string> Parameters { get; } = [];

    public bool Failed => Status is not null && Status.Equals("Failed", StringComparison.OrdinalIgnoreCase);

    /// <summary>The data file's own mark (#145): true on a tracked assertion, false on any other step of a report
    /// that writes the mark, and null for a report written before it.</summary>
    public bool? Assertion { get; set; }

    /// <summary>
    /// A tracked assertion. A report written before the mark (<see cref="AssertionMark.Since"/>) is read
    /// as before: a step with no keyword, the way <c>Track.That</c> records them, which also took in every
    /// keyword-less step a framework records (#145).
    /// </summary>
    public bool IsAssertion => Assertion ?? Keyword is null;

    public string Display => Keyword is null ? Text : $"{Keyword} {Text}";
}

internal sealed class InteractionEntry
{
    public int Ordinal { get; init; }
    public string Type { get; set; } = "";
    public string? Method { get; set; }
    public string Uri { get; set; } = "";
    public string ServiceName { get; set; } = "";
    public string CallerName { get; set; } = "";
    public string? StatusCode { get; set; }

    /// <summary>
    /// The label beside the code (3.1.0+). On an older report this is null and <see cref="StatusCode"/>
    /// holds the name instead, which is why every consumer goes through
    /// <c>InteractionStatus.Read</c> rather than reading either field directly.
    /// </summary>
    public string? StatusText { get; set; }

    /// <summary>When the call threw instead of answering: the message chain (3.18.0); the type is the status text behind a bang.</summary>
    public string? Error { get; set; }
    public string? Timestamp { get; set; }

    /// <summary>
    /// The exact pairing key: both halves of one call carry the same id. Null when the entry has none
    /// (markers, user actions, genuinely unpaired captures) — the empty Guid is normalized away at scan.
    /// </summary>
    public string? RequestResponseId { get; set; }
    public string? TraceId { get; set; }
    public double? DurationMs { get; set; }

    /// <summary>The call's first-call warm-up mark, on its request record; null on every other call.</summary>
    public WarmUpEntry? WarmUp { get; set; }

    public string? StepPath { get; set; }
    public string? Phase { get; set; }
    public string? MetaType { get; set; }
    public string? DependencyCategory { get; set; }

    /// <summary>The caller's category (<c>User</c>, <c>MessageQueue</c>), which the party inference reads (#190).</summary>
    public string? CallerDependencyCategory { get; set; }

    /// <summary>How the call got its scenario (<c>TestContext</c>, <c>RequestHeader</c>), which the party inference reads (#190).</summary>
    public string? AttributionSource { get; set; }
    public string? ActivityTraceId { get; set; }
    public string? ActivitySpanId { get; set; }
    public string? CapturedBy { get; set; }

    /// <summary>What answered the call in its service's place, when its capturer saw a test double answer it (#190).</summary>
    public string? TestDouble { get; set; }
    public bool IsUserAction { get; set; }

    /// <summary>The <c>b:</c> address of this interaction's body, or null when it carried none.</summary>
    public string? BodyHash => Carried?.Hash;

    /// <summary>The body this interaction carried, one entry for every call that carried the same bytes.</summary>
    internal BodyEntry? Carried { get; set; }
    public int BodyLength { get; set; }
    public Slice Body { get; set; }
    public Slice Headers { get; set; }
    public int HeaderCount { get; set; }

    public string Address(ScenarioEntry scenario) => $"{scenario.Address}/i{Ordinal}";

    /// <summary>
    /// What this call is, in as few characters as carry the meaning: <c>GET /api/x</c>, or the status when
    /// it is the response half.
    /// </summary>
    public string Summary()
    {
        var target = ShortUri();
        return Method is { Length: > 0 } ? $"{Method} {target}" : target;
    }

    public string ShortUri()
    {
        if (!RecordedUri.TryAbsolute(Uri, out var uri))
            return RecordedUri.Visible(Uri);
        var tail = uri.PathAndQuery;
        return tail is "/" or "" ? uri.Host : tail;
    }
}

internal sealed class AnnotationEntry
{
    public int Index { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>A call's <c>warmUp</c> object, as the index reads it (plans/WARM_UP_PLAN.md 4.4).</summary>
internal sealed class WarmUpEntry
{
    public string Kind { get; set; } = "";
    public string Shape { get; set; } = "";
    public double BaselineMs { get; set; }
    public int BaselineCalls { get; set; }

    /// <summary>On a call that waited, the requestResponseId of the run's first call of its shape.</summary>
    public string? First { get; set; }

    public bool Waited => Kind == "waited";
}

internal sealed class AttachmentEntry
{
    public string Name { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string? MediaType { get; set; }

    /// <summary>
    /// Why the report does not hold the file, as the data file spells it (<c>NotFound</c>), or null when it does (#148). Its
    /// path is then the one it was given, printed as recorded and never resolved: resolved against the report's folder it
    /// would name a file that never was.
    /// </summary>
    public string? Problem { get; set; }

    /// <summary>
    /// Absolute path, resolved against the report's own directory. The HTML uses the relative form as an
    /// href; an agent needs the absolute one so it can open a screenshot without reconstructing anything. A link (a
    /// Grafana trace, a Playwright report) is the address itself, and a path no file system takes is printed as written.
    /// </summary>
    public string Resolve(string reportDirectory)
    {
        if (FileAttachment.IsUrlPath(RelativePath))
            return RelativePath;
        try
        {
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(reportDirectory, RelativePath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.PathTooLongException)
        {
            return RelativePath;
        }
    }
}

/// <summary>One row of a report's parties block (#190), as written.</summary>
internal sealed class ReportPartyEntry
{
    public string Name { get; set; } = "";
    public string? Id { get; set; }
    public string? Kind { get; set; }
    public string? KindSource { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// One entry of the report's <c>diagnostics</c> array, as the index reads it. Not
/// <see cref="Kronikol.Reports.DiagnosticEntry"/>, the record the run writes it from: the engine lives in the
/// same assembly, and one simple name for both made every file that uses the two namespaces ambiguous.
/// </summary>
internal sealed class ReportDiagnosticEntry
{
    public string Kind { get; set; } = "";
    public string Message { get; set; } = "";
    public string? ScenarioId { get; set; }
}

/// <summary>
/// Every address a given body occurs at, and how big it is. <see cref="Hash"/> is its address, which no other body of the
/// report has once the scan has settled them; <see cref="Digest"/> is what it is.
/// </summary>
internal sealed class BodyEntry
{
    public required string Hash { get; set; }

    /// <summary>The whole hash, or null for a body stored compressed that nothing has had to inflate.</summary>
    public BodyDigest? Digest { get; set; }
    public int Length { get; set; }
    public Slice First { get; set; }
    public List<string> Occurrences { get; } = [];
}

/// <summary>A byte range in the report file holding one JSON value, to be re-read on demand.</summary>
internal readonly record struct Slice(long Offset, int Length)
{
    public bool Exists => Length > 0;
}
