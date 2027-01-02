using System.Globalization;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.History;

/// <summary>What a run records about itself, from the options.</summary>
public sealed record HistoryBuildOptions
{
    /// <summary>Whether per-scenario durations are recorded (<see cref="ReportConfigurationOptions.HistoryDurations"/>).</summary>
    public bool Durations { get; init; } = true;

    /// <summary>Whether interaction fingerprints and call counts are recorded (<see cref="ReportConfigurationOptions.HistoryShapes"/>).</summary>
    public bool Shapes { get; init; } = true;

    /// <summary>
    /// Whether a failure's cluster key is kept as the error key: its message's first line, with a Shouldly
    /// message's check from its second line, or for one Shouldly wrote without the test's source, the check and
    /// its expected value. Off, the key is a hash of that text: the clustering survives and no message text
    /// reaches the ledger (§9.1).
    /// </summary>
    public bool ErrorKeys { get; init; } = true;

    /// <summary>The caller's word on whether the run is partial; null leaves it to the heuristic at append time.</summary>
    public bool? Partial { get; init; }

    /// <summary>The consumer's templating rules, applied before the built-in ones (<see cref="ReportConfigurationOptions.HistoryShapeTemplates"/>); null for none.</summary>
    public HistoryShapeRules? ShapeRules { get; init; }

    /// <summary>
    /// Whether the run bridges the earlier rules Kronikol keeps (<see cref="HistoryRun.Bridge"/>, #190 R0): only for calls
    /// as this process captured or ingested them. A bridge says what an earlier rule recorded for each call, and calls
    /// read back from a report have lost what tells it (<see cref="Tracking.RequestResponseLog.NamedByRemoteHostFallback"/>),
    /// so a run rebuilt from one bridges nothing and reads no verdict across a change, as before.
    /// </summary>
    internal bool Bridges { get; init; }

    /// <summary>
    /// Whether the calls were read from data files, as a merge's are: the run bridges the earlier rules that read a call from what such a file
    /// holds (<see cref="InteractionShape.OldestReadFromADataFile"/>), and none of those that recorded it otherwise.
    /// </summary>
    internal bool FromDataFiles { get; init; }

    /// <summary>The earlier ways of computing a scenario's id the run writes aliases for; <see cref="ScenarioStableId.EarlierRules"/> when null.</summary>
    internal IReadOnlyList<Func<string?, Feature, Scenario, string>>? EarlierIds { get; init; }

    /// <summary>The service the run is about (<see cref="ReportConfigurationOptions.ServiceId"/>, #190), written on the run line when set.</summary>
    public string? ServiceId { get; init; }
}

/// <summary>
/// Builds the roster and the run line for a finished run: one position per scenario in report order,
/// the result alphabet applied, and the identity that makes eight shards one run (§3.3).
/// </summary>
public static class HistoryRunBuilder
{
    /// <summary>Builds the roster and the run for a finished run.</summary>
    /// <param name="features">The report model, in report order.</param>
    /// <param name="logs">Every tracked interaction of the run; attributed to scenarios by test id.</param>
    /// <param name="suite">The resolved suite, or null.</param>
    /// <param name="ci">The CI metadata, or null off CI.</param>
    /// <param name="at">When the run finished.</param>
    /// <param name="options">What to record.</param>
    /// <param name="runId">An identity to use instead of the one derived from <paramref name="ci"/>.</param>
    public static HistoryBuildResult Build(IReadOnlyList<Feature> features, IReadOnlyList<RequestResponseLog?> logs,
        string? suite, CiMetadata? ci, DateTimeOffset at, HistoryBuildOptions options, string? runId = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(logs);
        ArgumentNullException.ThrowIfNull(options);

        // The same ordering as BuildFeaturesJsonModel, FailuresDigestGenerator.Enumerate and the CTRF writer —
        // features by display name under the default culture comparer, scenarios in file order — so a
        // roster position is the scenario's sN address, and `kronikol query history <report> s3` needs no
        // translation.
        var scenarios = features.OrderBy(f => f.DisplayName).SelectMany(f => (f.Scenarios ?? []).Select(s => (Feature: f, Scenario: s))).ToArray();
        var entries = scenarios.Select(pair => new HistoryRosterEntry(
            ScenarioStableId.For(suite, pair.Feature, pair.Scenario),
            pair.Scenario.DisplayName,
            pair.Feature.DisplayName,
            Source(pair.Scenario))).ToArray();
        var roster = HistoryRoster.Create(suite, entries);

        // The ids an earlier way of computing them gives these scenarios, where they differ (Q15).
        Dictionary<string, string>? aliases = null;
        foreach (var earlier in options.EarlierIds ?? ScenarioStableId.EarlierRules)
            for (var i = 0; i < scenarios.Length; i++)
                if (earlier(suite, scenarios[i].Feature, scenarios[i].Scenario) is { Length: > 0 } old && !string.Equals(old, entries[i].StableId, StringComparison.Ordinal))
                    (aliases ??= new Dictionary<string, string>(StringComparer.Ordinal))[old] = entries[i].StableId;

        var results = new char[scenarios.Length];
        var attempts = new char[scenarios.Length];
        var durations = new int?[scenarios.Length];
        var calls = new int[scenarios.Length];
        var shapeSet = new string[scenarios.Length];
        var shapeOrdered = new string[scenarios.Length];
        var callLines = new string[scenarios.Length][];
        var rawCalls = new IReadOnlyList<HistoryRawCall>[scenarios.Length];
        var errors = new string?[scenarios.Length];
        var errorText = new Dictionary<string, string>(StringComparer.Ordinal);
        var errorKeys = new Dictionary<string, string>(StringComparer.Ordinal);

        // A statement's head is templated once for the run, whatever the number of calls that make it and of rules it is read under.
        var heads = new StatementHeads();
        var logsByTest = options.Shapes
            ? logs.Where(l => l is not null).GroupBy(l => l!.TestId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal)
            : null;

        for (var i = 0; i < scenarios.Length; i++)
        {
            var scenario = scenarios[i].Scenario;
            results[i] = scenario.NotATest ? HistoryFormat.NotATest
                : scenario.ResultDefaulted ? HistoryFormat.Unknown
                : HistoryFormat.ResultChar(scenario.Result);
            attempts[i] = HistoryFormat.AttemptChar(scenario.Attempt);
            durations[i] = Milliseconds(scenario.Duration);

            if (logsByTest is not null)
            {
                var own = logsByTest.TryGetValue(scenario.Id, out var list) ? list : [];
                rawCalls[i] = InteractionShape.RawCalls(own, heads);
                var scenarioCalls = InteractionShape.Calls(rawCalls[i], options.ShapeRules, InteractionShape.Version, heads);
                // A failure whose calls are in a report that is not here (#231) has no fingerprint: one of no calls would read as a change.
                var (set, ordered, count) = scenario.CallsUnknown ? ("", "", 0) : InteractionShape.Fingerprint(scenarioCalls);
                shapeSet[i] = set;
                shapeOrdered[i] = ordered;
                calls[i] = count;
                callLines[i] = scenarioCalls.Select(c => c.ToString()).Distinct(StringComparer.Ordinal).ToArray();
            }

            if (scenario.Result == ExecutionResult.Failed && !scenario.ResultDefaulted && !scenario.NotATest)
            {
                var text = options.ErrorKeys ? ErrorKey(scenario.ErrorMessage) : HashedErrorKey(scenario.ErrorMessage);
                if (!errorKeys.TryGetValue(text, out var key))
                {
                    key = "e" + (errorKeys.Count + 1).ToString(CultureInfo.InvariantCulture);
                    errorKeys[text] = key;
                    errorText[key] = text;
                }
                errors[i] = key;
            }
        }

        // The run's distinct calls, once, and each position's calls as indices into them: the set the
        // fingerprint hashes, kept in the clear so a change can be named.
        HistoryShapes? shapes = null;
        IReadOnlyList<int>[]? callSets = null;
        if (logsByTest is not null)
        {
            shapes = HistoryShapes.Create(callLines.SelectMany(lines => lines));
            var index = shapes.Calls.Select((line, position) => (line, position)).ToDictionary(p => p.line, p => p.position, StringComparer.Ordinal);
            callSets = callLines.Select(lines => (IReadOnlyList<int>)lines.Select(line => index[line]).OrderBy(i => i).ToArray()).ToArray();
        }

        // The run under every earlier rule Kronikol keeps, so a run in the window made by one is compared with these
        // rather than read across with no verdict (#190 R0). A fragment does not know its window, and two shards on two
        // versions fold through one of these bridges, so every kept rule is bridged here; a ledger append keeps only those
        // its window holds (HistoryBridges.ForWindow). A rule none of the run's calls is marked for reads the run as the
        // current one does, or as 12 does, and costs nothing to say so (plans/HISTORY_SIZE_PLAN.md 5.1 b). The consumer's
        // earlier patterns are in the ledger alone, and are bridged by whoever has read it (HistoryBridges.WithRules).
        Dictionary<string, HistoryBridge>? bridge = null;
        if (logsByTest is not null && (options.Bridges || options.FromDataFiles))
        {
            bridge = new Dictionary<string, HistoryBridge>(StringComparer.Ordinal);
            var twelve = BridgeTo(12);
            foreach (var version in InteractionShape.KeptVersions)
                if (version != InteractionShape.Version && (options.Bridges || version >= InteractionShape.OldestReadFromADataFile))
                    bridge[HistoryBridge.RuleKey(version, options.ShapeRules?.Hash)] = version == 12 || InteractionShape.ReadsAsRule12(version, rawCalls) ? twelve : BridgeTo(version);

            HistoryBridge BridgeTo(int version) => InteractionShape.ReadsAsTheCurrentRule(version, rawCalls)
                ? new HistoryBridge()
                : HistoryBridges.Under(version, options.ShapeRules, rawCalls, InteractionShape.RenamedDependencies(logs, version), shapeSet, shapeOrdered, calls, heads);
        }

        var run = new HistoryRun
        {
            Id = runId ?? RunId(ci, at),
            Suite = suite,
            Partial = options.Partial,
            At = at,
            Branch = NullIfEmpty(ci?.Branch),
            Commit = NullIfEmpty(ci?.CommitSha),
            Provider = ci is { Provider: not CiEnvironment.None } ? ci.Provider.ToString() : null,
            Url = NullIfEmpty(ci?.PipelineUrl),
            Shards = 1,
            RosterHash = roster.Hash,
            Results = new string(results),
            Attempts = new string(attempts),
            Durations = options.Durations ? durations : null,
            Calls = options.Shapes ? calls : null,
            ShapeSet = options.Shapes ? shapeSet : null,
            ShapeOrdered = options.Shapes ? shapeOrdered : null,
            ShapeVersion = options.Shapes ? InteractionShape.Version : null,
            ShapeRules = options.Shapes ? options.ShapeRules?.Hash : null,
            ShapeTemplates = options.Shapes ? options.ShapeRules?.Templates : null,
            ShapesHash = shapes?.Hash,
            CallSets = callSets,
            Errors = errors,
            ErrorText = errorText,
            Deps = InteractionShape.Dependencies(logs),
            Bridge = bridge,
            Aliases = aliases,
            ServiceId = string.IsNullOrWhiteSpace(options.ServiceId) ? null : options.ServiceId.Trim()
        };
        // For whoever has read a ledger to bridge the consumer's earlier patterns from: this process, or a reader of the
        // fragment, which carries them only where one can need them (HistoryFragment.RawCalls).
        return new HistoryBuildResult(roster, run, shapes)
        {
            RawCalls = logsByTest is null ? null : HistoryRawCalls.Create(rawCalls),
            TestKeys = [.. scenarios.Select(pair => RunProcesses.TestKey(pair.Scenario.Id))]
        };
    }

    /// <summary>How long a test took, as a line holds it.</summary>
    internal static int? Milliseconds(TimeSpan? duration) => duration is { } took ? (int)Math.Round(took.TotalMilliseconds, MidpointRounding.AwayFromZero) : null;

    /// <summary>
    /// What a line keeps of a failure's error: its cluster key. <see cref="FailureText.Truncate"/> marks the cut with an ellipsis, so the cap
    /// leaves room for it, and the key is never longer than the limit.
    /// </summary>
    internal static string ErrorKey(string? message) => FailureText.Truncate(FailureText.ClusterKey(message), HistoryFormat.ErrorKeyLimit - 1);

    /// <summary>The same as a hash, where the host lets no message text into the ledger (<see cref="HistoryBuildOptions.ErrorKeys"/>). One that is a hash already stays it.</summary>
    internal static string HashedErrorKey(string? message) =>
        message is ['#', .. { Length: 8 } digits] && digits.All(char.IsAsciiHexDigitLower) ? message : "#" + InteractionShape.Hash8(ErrorKey(message));

    /// <summary>
    /// Whether another process can have the id a run is recorded under: it is the CI run's, or one the host set. The one minted off CI is the
    /// moment the run ended.
    /// </summary>
    internal static bool CanBeShared(string? hostRunId, CiMetadata? ci) => !string.IsNullOrWhiteSpace(hostRunId) || CiRunId(ci) is not null;

    private static string? Source(Scenario scenario) =>
        string.IsNullOrEmpty(scenario.SourceFile) ? null
            : scenario.SourceLine is { } line ? $"{scenario.SourceFile}:{line.ToString(CultureInfo.InvariantCulture)}"
            : scenario.SourceFile;

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// The run's identity. <c>gh:&lt;runId&gt;:&lt;attempt&gt;</c> on GitHub Actions — the run id is
    /// shared by every shard of one workflow run, the attempt is what keeps a re-run from erasing the
    /// failure it re-ran. <c>ado:&lt;buildId&gt;:1</c> on Azure DevOps, which has no attempt number.
    /// <c>local:&lt;stamp&gt;:&lt;hash&gt;</c> otherwise, the hash salted by machine and output directory so
    /// two developers' runs in the same second stay two runs.
    /// </summary>
    public static string RunId(CiMetadata? ci, DateTimeOffset at) => RunId(ci, at, LocalSalt());

    /// <summary>The run's identity with the local salt injected, for tests.</summary>
    public static string RunId(CiMetadata? ci, DateTimeOffset at, string salt) =>
        CiRunId(ci) ?? $"local:{at.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}:{InteractionShape.Hash8(salt)}";

    /// <summary>
    /// What an id minted off CI says of where its run ran: the hash of its machine and output directory it ends in. Null for any other id.
    /// </summary>
    internal static string? FolderOf(string? id) =>
        id?.Split(':') is ["local", { Length: 16 }, { Length: 8 } folder] ? folder : null;

    /// <summary>
    /// The identity a CI provider's variables give, the same whoever works it out; null off CI and on a provider Kronikol does not
    /// detect, whose runs have an id nobody else can work out.
    /// </summary>
    internal static string? CiRunId(CiMetadata? ci)
    {
        switch (ci?.Provider)
        {
            case CiEnvironment.GitHubActions when !string.IsNullOrWhiteSpace(ci.RunId):
                var attempt = int.TryParse(ci.RunAttempt, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : 1;
                return $"gh:{ci.RunId.Trim()}:{attempt.ToString(CultureInfo.InvariantCulture)}";
            case CiEnvironment.AzureDevOps when !string.IsNullOrWhiteSpace(ci.RunId ?? ci.BuildNumber):
                return $"ado:{(ci.RunId ?? ci.BuildNumber)!.Trim()}:1";
            default:
                return null;
        }
    }

    /// <summary>The run of CI an id is of, whichever attempt of it; the id itself where no provider's variables gave it.</summary>
    internal static string CiRunOf(string id) => IsCiRunId(id) && id.LastIndexOf(':') is > 4 and var cut ? id[..cut] : id;

    /// <summary>Whether an id is of a form <see cref="CiRunId"/> gives.</summary>
    internal static bool IsCiRunId(string id) =>
        id.StartsWith("gh:", StringComparison.Ordinal) || id.StartsWith("ado:", StringComparison.Ordinal);

    /// <summary>
    /// Whether an id can only be one a CI provider gave, and so one run's for good: with the provider's number in it. One a host built in that form of a variable that is empty,
    /// or that nobody replaced, is not.
    /// </summary>
    internal static bool IsAProvidersRunId(string id) =>
        id.Split(':') is ["gh" or "ado", { Length: > 0 } number, { Length: > 0 } attempt] && number.All(char.IsAsciiDigit) && attempt.All(char.IsAsciiDigit);

    /// <summary>
    /// Whether <paramref name="id"/> is an earlier attempt of the GitHub Actions run <paramref name="of"/> is an attempt of. No other
    /// provider numbers its attempts: a build run again on Azure DevOps has the id it had.
    /// </summary>
    internal static bool IsEarlierAttempt(string? id, string of) => AttemptBeside(id, of) < 0;

    /// <summary>The same of a later one: recorded first, as one record of both attempts can, it is no run before this one either.</summary>
    internal static bool IsLaterAttempt(string? id, string of) => AttemptBeside(id, of) > 0;

    /// <summary>How the attempt <paramref name="id"/> is of the run stands to <paramref name="of"/>'s: before, the same, after; null where it is of no attempt of that run.</summary>
    private static int? AttemptBeside(string? id, string of)
    {
        var cut = of.LastIndexOf(':');
        return id is not null && cut > 3 && of.StartsWith("gh:", StringComparison.Ordinal)
               && id.Length > cut + 1 && string.CompareOrdinal(id, 0, of, 0, cut + 1) == 0
               && AttemptOf(id) is { } attempt && AttemptOf(of) is { } mine
            ? attempt.CompareTo(mine)
            : null;
    }

    /// <summary>The number of an attempt, which GitHub Actions' id ends in; null where the id ends in none.</summary>
    internal static int? AttemptOf(string id) =>
        int.TryParse(id.AsSpan(id.LastIndexOf(':') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var attempt) ? attempt : null;

    private static string LocalSalt()
    {
        string machine;
        try { machine = Environment.MachineName; }
        catch (InvalidOperationException) { machine = ""; }
        return machine + "|" + AppContext.BaseDirectory;
    }
}

/// <summary>What a run builds: its roster, its line, and the shapes list its call sets index into (null when shapes are switched off).</summary>
public sealed record HistoryBuildResult(HistoryRoster Roster, HistoryRun Run, HistoryShapes? Shapes)
{
    /// <summary>The run's calls before any rule, by roster position (<see cref="HistoryRawCalls"/>); null when no fingerprints were recorded.</summary>
    internal HistoryRawCalls? RawCalls { get; init; }

    /// <summary>The framework's own id of each position's test (<see cref="HistoryFragment.TestKeys"/>).</summary>
    internal IReadOnlyList<string?> TestKeys { get; init; } = [];

    /// <summary>The pair a caller that has no use for the shapes takes.</summary>
    public void Deconstruct(out HistoryRoster roster, out HistoryRun run)
    {
        roster = Roster;
        run = Run;
    }
}
