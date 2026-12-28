using System.Globalization;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Tool;

/// <summary>
/// Implements <c>kronikol history</c>: the maintenance verbs over the cross-run ledger
/// (plans/CROSS_RUN_HISTORY_PLAN.md §6, §7) — folding a CI run's fragments into it, creating it, showing
/// what it holds, checking it, and the two explicit rewrites. Reading it against a report is
/// <c>kronikol query history</c>, because that is a question about a run and this is bookkeeping.
///
/// <para><b>Where the ledger is.</b> <c>--history FILE</c> names it; else <c>$KRONIKOL_HISTORY</c>
/// (<c>off</c> is refused here rather than silently obeyed, because somebody typed a ledger command);
/// else the nearest <c>.kronikol</c> or <c>.git</c> above the working directory and above the first
/// input. Nothing found is exit 2 naming every place looked, never a ledger invented somewhere.</para>
///
/// <para>Exit codes follow the tool's convention: 0 done, 1 something could not be read or written, 2
/// usage.</para>
/// </summary>
internal static partial class HistoryCommand
{
    private const int DefaultWindow = 50;

    public static int Run(IReadOnlyList<string> args, TextWriter @out, TextWriter error) =>
        Run(args, @out, error, Environment.GetEnvironmentVariable);

    /// <summary><paramref name="getEnv"/> is injected so a test never mutates the process environment.</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter @out, TextWriter error, Func<string, string?> getEnv)
    {
        if (args.Count == 0)
        {
            PrintUsage(error);
            return 2;
        }

        if (args[0] is "-h" or "--help")
        {
            PrintUsage(@out);
            return 0;
        }

        var verb = args[0];
        var parsed = new Args();

        for (var i = 1; i < args.Count; i++)
        {
            var arg = args[i];
            string? Next()
            {
                if (++i < args.Count) return args[i];
                error.WriteLine("Missing value for " + arg);
                return null;
            }

            switch (arg)
            {
                case "-h" or "--help":
                    PrintUsage(@out);
                    return 0;
                case "--history": if (Next() is not { } ledger) return 2; parsed.Ledger = ledger; break;
                case "--suite": if (Next() is not { } suite) return 2; parsed.Suite = suite; break;
                case "--reason": if (Next() is not { } reason) return 2; parsed.Reason = reason; break;
                case "--by": if (Next() is not { } by) return 2; parsed.By = by; break;
                case "--fail-on": if (Next() is not { } failOn) return 2; parsed.FailOn = failOn; break;
                case "--branch": if (Next() is not { } branch) return 2; parsed.Branch = branch; break;
                case "--run-id": if (Next() is not { } runId) return 2; parsed.RunId = runId; break;
                case "--release": parsed.Release = true; break;
                case "--list": parsed.List = true; break;
                case "--from-ctrf": parsed.FromCtrf = true; break;
                case "--from-allure": parsed.FromAllure = true; break;
                case "--accept-renames": parsed.AcceptRenames = true; break;
                case "--until":
                    if (Next() is not { } until) return 2;
                    if (!DateOnly.TryParseExact(until, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var untilDate))
                    {
                        error.WriteLine("--until takes a date like 2026-12-31.");
                        return 2;
                    }
                    parsed.Until = untilDate;
                    break;
                case "--window":
                    if (Next() is not { } window) return 2;
                    if (!int.TryParse(window, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedWindow) || parsedWindow < 0)
                    {
                        error.WriteLine("--window takes a non-negative number of runs (0 keeps every run).");
                        return 2;
                    }
                    parsed.Window = parsedWindow;
                    break;
                case "--min-runs":
                    if (Next() is not { } minRuns) return 2;
                    if (!int.TryParse(minRuns, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMinRuns) || parsedMinRuns < 1)
                    {
                        error.WriteLine("--min-runs takes a positive number of runs: the bar the flaky and duration verdicts need, the report's HistoryMinRuns (default 5).");
                        return 2;
                    }
                    parsed.MinRuns = parsedMinRuns;
                    break;
                case "--slower-min-ms":
                    if (Next() is not { } floor) return 2;
                    if (!int.TryParse(floor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedFloor) || parsedFloor < 0)
                    {
                        error.WriteLine("--slower-min-ms takes a number of milliseconds: the least a scenario must be over the bar before it is slower, the report's HistorySlowerMinMs (default 100).");
                        return 2;
                    }
                    parsed.SlowerMinMs = parsedFloor;
                    break;
                case "--alternating-runs":
                    if (Next() is not { } alternating) return 2;
                    if (!int.TryParse(alternating, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedAlternating) || parsedAlternating < 1)
                    {
                        error.WriteLine("--alternating-runs takes a positive number of runs: how far back a set of calls the scenario held counts as a known state, the report's HistoryAlternatingRuns (default 10).");
                        return 2;
                    }
                    parsed.AlternatingRuns = parsedAlternating;
                    break;
                case "--count-runs":
                    if (Next() is not { } countRuns) return 2;
                    if (!int.TryParse(countRuns, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCountRuns) || parsedCountRuns < 1)
                    {
                        error.WriteLine("--count-runs takes a positive number of runs: how many runs a changed call count must hold before it is behaviour, the report's HistoryCountRuns (default 2).");
                        return 2;
                    }
                    parsed.CountRuns = parsedCountRuns;
                    break;
                case "--degraded-by":
                    if (Next() is not { } degradedBy) return 2;
                    if (!double.TryParse(degradedBy, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDegradedBy) || parsedDegradedBy < 0)
                    {
                        error.WriteLine("--degraded-by takes a factor: a run whose passing scenarios took this many times their usual is degraded, the report's HistoryDegradedBy (default 2.0; 0 switches it off).");
                        return 2;
                    }
                    parsed.DegradedBy = parsedDegradedBy;
                    break;
                case "--max-new-failures":
                    if (Next() is not { } max) return 2;
                    if (!int.TryParse(max, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMax) || parsedMax < 0)
                    {
                        error.WriteLine("--max-new-failures takes a non-negative count.");
                        return 2;
                    }
                    parsed.MaxNewFailures = parsedMax;
                    break;
                case "--min-pass-rate" or "--flaky-threshold" or "--slower-by":
                    if (Next() is not { } number) return 2;
                    if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
                    {
                        error.WriteLine($"{arg} takes a number.");
                        return 2;
                    }
                    if (arg == "--min-pass-rate") parsed.MinPassRate = value;
                    else if (arg == "--flaky-threshold") parsed.FlakyThreshold = value;
                    else parsed.SlowerBy = value;
                    break;
                default:
                    if (arg.StartsWith('-'))
                    {
                        error.WriteLine($"Unknown option: {arg}");
                        return 2;
                    }
                    parsed.Inputs.Add(arg);
                    break;
            }
        }

        return verb switch
        {
            "record" => Record(parsed.Inputs, parsed.Ledger, parsed.AcceptRenames, getEnv, @out, error),
            "init" => Init(parsed.Ledger, getEnv, @out, error),
            "show" => Show(parsed.Inputs, parsed.Ledger, parsed.Suite, parsed.Window ?? DefaultWindow, getEnv, @out, error),
            "verify" => Verify(parsed.Inputs, parsed.Ledger, getEnv, @out, error),
            "prune" => Rewrite(parsed.Inputs, parsed.Ledger, parsed.Window ?? DefaultWindow, compact: false, getEnv, @out, error),
            "compact" => Rewrite(parsed.Inputs, parsed.Ledger, parsed.Window ?? DefaultWindow, compact: true, getEnv, @out, error),
            "gate" => Gate(parsed, getEnv, @out, error),
            "quarantine" => Quarantine(parsed, getEnv, @out, error),
            "rename" => Rename(parsed, getEnv, @out, error),
            "doctor" => Doctor(parsed, getEnv, @out, error),
            "import" => Import(parsed, getEnv, @out, error),
            _ => Unknown(verb, error)
        };
    }

    private static int Unknown(string verb, TextWriter error)
    {
        error.WriteLine($"Unknown history command: {verb}");
        PrintUsage(error);
        return 2;
    }

    // ─── Ledger resolution ─────────────────────────────────────

    /// <summary>
    /// The ledger for a tool verb: named, or from the environment, or found above the working directory
    /// and above <paramref name="inputDirectory"/>. Null with the reason on <paramref name="error"/>.
    /// </summary>
    internal static string? Locate(string? explicitPath, string? inputDirectory, Func<string, string?> getEnv, TextWriter error, bool mustExist)
    {
        var cwd = Directory.GetCurrentDirectory();
        var location = HistoryPathResolver.Resolve(explicitPath, cwd, getEnv, inputDirectory ?? cwd);

        switch (location.Source)
        {
            case HistoryLocationSource.Disabled:
                error.WriteLine($"{HistoryFormat.EnvironmentVariable}={HistoryFormat.EnvironmentOff}: history is switched off in this environment. Pass --history <file> to name a ledger anyway.");
                return null;
            case HistoryLocationSource.None:
                error.WriteLine($"No history ledger: nothing named by --history or ${HistoryFormat.EnvironmentVariable}, and no .kronikol or .git directory above {cwd}"
                                + (inputDirectory is null ? "." : $" or {inputDirectory}."));
                error.WriteLine("Run kronikol history init to create one, or pass --history <file>.");
                return null;
        }

        var path = location.Path!;
        if (mustExist && !File.Exists(path))
        {
            error.WriteLine($"No ledger at {path}. Run kronikol history init to create it, or record a run into it: kronikol history record <reports-dir>.");
            return null;
        }

        return path;
    }

    private static string? FirstInputDirectory(IReadOnlyList<string> inputs)
    {
        foreach (var input in inputs)
        {
            try
            {
                var full = Path.GetFullPath(input);
                if (Directory.Exists(full)) return full;
                if (File.Exists(full)) return Path.GetDirectoryName(full);
            }
            catch (Exception exception) when (exception is ArgumentException or PathTooLongException or NotSupportedException)
            {
                // Not a path; the verb that uses it will say so.
            }
        }
        return null;
    }

    // ─── record ────────────────────────────────────────────────

    /// <summary>Whether <paramref name="generator"/> names a Kronikol newer than this tool.</summary>
    private static bool NewerThanTool(string? generator) => HistoryVersions.Parse(generator) is { } version && HistoryVersions.Parse(Commands.Version) is { } tool && version > tool;

    /// <summary>
    /// Folds every <c>History.run.json</c> under the inputs into the ledger: one line per run, eight shards
    /// of one run becoming one line, a run already recorded left alone. The runs are appended in the order they
    /// ended; the shards of one run are laid in an order of their own (<see cref="HistoryFold"/>).
    /// </summary>
    private static int Record(IReadOnlyList<string> inputs, string? explicitLedger, bool acceptRenames, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        if (inputs.Count == 0)
        {
            error.WriteLine($"Nothing to record. Pass one or more reports directories (searched for {HistoryFormat.FragmentFileName}) or fragment files.");
            return 2;
        }

        var ledger = Locate(explicitLedger, FirstInputDirectory(inputs), getEnv, error, mustExist: false);
        if (ledger is null)
            return 2;

        var fragments = new List<(string Path, HistoryFragment Fragment)>();
        var unreadable = 0;
        var files = FragmentFiles(inputs, error, out var staged, ref unreadable);
        foreach (var file in files)
        {
            try
            {
                fragments.Add((file, HistoryFragment.Read(file) with { Place = HistoryFragment.PlaceOf(file) }));
            }
            catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"Skipped {file}: {exception.Message}");
                unreadable++;
            }
        }

        if (staged > 0)
            @out.WriteLine($"{staged} fragment(s) of an unfinished rotation left alone (under {RunsFolderName}/{ReportFolders.IncomingPrefix}*, which kronikol history doctor names)");

        if (fragments.Count == 0)
        {
            error.WriteLine($"No {HistoryFormat.FragmentFileName} found under the inputs. A run writes one beside its report (GenerateHistoryFragment, on by default).");
            return unreadable > 0 ? 1 : 2;
        }

        var newer = fragments.Where(f => f.Fragment.Version > HistoryFormat.Version).ToList();
        if (newer.Count > 0)
        {
            error.WriteLine($"{newer.Count} fragment(s) declare historyFormatVersion {newer.Max(f => f.Fragment.Version)}; this build understands {HistoryFormat.Version}. Upgrade Kronikol.Tool.");
            return 1;
        }

        // A run line names the Kronikol that recorded it (#192 R1); a fragment from before then names it on itself alone.
        fragments = fragments.Select(f => f.Fragment.Run.Generator is null && f.Fragment.Generator is { Length: > 0 } wrote
            ? (f.Path, f.Fragment with { Run = f.Fragment.Run with { Generator = wrote } })
            : f).ToList();

        // The consumer's earlier patterns are in the ledger alone, so a run that read none bridged none of them: each is
        // bridged here from the fragment's raw calls, before the fold, which folds them as any bridge (Q18).
        if (fragments.Any(f => f.Fragment.RawCalls is not null) && HistoryLedgerReader.Read(ledger, DefaultWindow).Ledger is { } held)
            fragments = fragments.Select(f => f.Fragment.RawCalls is null
                ? f
                : (f.Path, f.Fragment with { Run = HistoryBridges.WithRules(f.Fragment.Run, f.Fragment.RawCalls, held.RulesOf(f.Fragment.Run.Suite)) })).ToList();

        // A newer Kronikol's fragment folds, its members carried as they were, but by this tool's rules: the History action
        // installs the tool its folder's VERSION file names, which a package upgrade does not move.
        var newest = fragments.Select(f => f.Fragment.Run.Generator).Where(g => NewerThanTool(g)).OrderBy(HistoryVersions.Parse).LastOrDefault();
        if (newest is not null)
            error.WriteLine($"! a fragment newer than this tool, folded as this tool reads it: {fragments.Count(f => NewerThanTool(f.Fragment.Run.Generator))} written by Kronikol {newest}, this is Kronikol.Tool {Commands.Version}. Install Kronikol.Tool {newest}, or move the History action folder's VERSION file to it.");

        // Attempts before shards: fragments in ONE reports directory that share a run id - the newest on
        // top, earlier ones retained under runs/ - are the same scenarios run again, and become one
        // fragment. What is left is one fragment per directory, and those fold as shards as before.
        var attempted = Attempts(fragments, out var attemptCounts, out var retainedSkipped);
        if (retainedSkipped > 0)
            @out.WriteLine($"{retainedSkipped} retained fragment(s) of other runs left alone (under {RunsFolderName}/)");
        var folded = HistoryFold.Fold(attempted);
        var appended = 0;
        var duplicates = 0;
        var failed = 0;

        // In the order they ended: two attempts recorded together, or several runs, go in as they ran whatever their folders are called.
        foreach (var foldedRun in folded.OrderBy(f => f.Run.At))
        {
            var (roster, run, shapes) = foldedRun;
            var line = run;
            var previous = LastFullRoster(HistoryLedgerReader.Read(ledger, DefaultWindow).Ledger, run);
            // The ids Kronikol itself changed, which the line names (Q15): no rename to suggest, and no scenario missing.
            if (previous is not null && HistoryAliases.With(null, [line]) is { } own)
                previous = own.Apply(previous);

            // A scenario whose id changed but whose feature and name did not is a rename, not a deletion
            // plus an addition; saying so is what keeps its history attached (§7.4). Suggested by
            // default, written only when asked, because a guess written silently is the one kind of
            // alias nobody would ever review.
            if (previous is not null)
            {
                var renames = SuggestRenames(previous, roster);
                if (renames.Count > 0)
                {
                    if (acceptRenames)
                    {
                        var aliasPath = HistoryAliases.PathBeside(ledger);
                        var aliases = LoadAliasesOrNull(ledger) ?? new HistoryAliases();
                        foreach (var (oldId, newId, name) in renames)
                        {
                            aliases.Add(oldId, newId);
                            @out.WriteLine($"aliased {oldId} → {newId}  {name}");
                        }
                        aliases.Save(aliasPath);
                        previous = WithAliases(previous, aliases);
                    }
                    else
                    {
                        @out.WriteLine($"{renames.Count} scenario(s) look renamed (same feature and name, different id):");
                        foreach (var (oldId, newId, name) in renames)
                            @out.WriteLine($"  {oldId} → {newId}  {name}");
                        @out.WriteLine("Run again with --accept-renames to alias them, or kronikol history rename <old> <new> for one.");
                    }
                }
                else if (LoadAliasesOrNull(ledger) is { } known && known.Mappings.Count > 0)
                {
                    previous = WithAliases(previous, known);
                }
            }

            if (line.Partial is null)
            {
                // The heuristic runs here, against the ledger as it stands, so eight shards that each
                // lacked seven eighths of the suite do not each declare themselves partial.
                line = line with { Partial = HistoryAnalyzer.IsPartial(roster, previous, line.PartialThreshold ?? 0.10) };
            }

            // A fragment bridges every rule Kronikol keeps; the ledger's line keeps only those its window holds (#190 R0):
            // its own stream's, and on a pull request its target's, which it is read against, as a run in process keeps
            // (#192 R1; until then a pull request's first run kept no bridge its target needed).
            if (line.Bridge is { Count: > 0 } && HistoryLedgerReader.Read(ledger, DefaultWindow).Ledger is { } read)
                line = HistoryBridges.ForWindow(line, new[] { line.Stream, CiMetadataDetector.PullRequestTarget(getEnv) }
                    .OfType<string>().Distinct(StringComparer.Ordinal)
                    .SelectMany(stream => read.PriorRuns(line, stream, DefaultWindow)));

            var result = HistoryLedgerWriter.Append(ledger, roster, line, Commands.Version, shapes: shapes);
            var label = $"{run.Id}  {HistorySuites.Name(run.Suite)}  {Scenarios(line)}"
                        + (run.Shards > 1 ? $" from {run.Shards} shards" : "")
                        + (attemptCounts.GetValueOrDefault((run.Suite, run.Id)) is var tries and > 1 ? $", {tries} attempts" : "")
                        + (line.Partial == true ? "  partial" : "");
            switch (result.Outcome)
            {
                case HistoryAppendOutcome.Appended:
                    appended++;
                    @out.WriteLine($"recorded   {label}");
                    // What the fold had to give up: shards fingerprinted under different templating rules.
                    if (foldedRun.Note is { } note)
                        @out.WriteLine($"  ! {note}");
                    break;
                case HistoryAppendOutcome.Duplicate:
                    duplicates++;
                    @out.WriteLine($"duplicate  {label}  (already in the ledger)");
                    break;
                default:
                    failed++;
                    error.WriteLine($"not recorded  {label}: {result.Message}");
                    break;
            }
        }

        @out.WriteLine($"{appended} run(s) recorded, {duplicates} already there, {failed} failed, from {fragments.Count} fragment(s) → {ledger}");
        return failed > 0 || unreadable > 0 ? 1 : 0;
    }

    /// <summary>The folder a reports directory keeps its earlier runs in (plans/EVIDENCE_SURVIVES_A_RERUN_PLAN.md S4).</summary>
    private const string RunsFolderName = ReportFolders.RunsFolderName;

    /// <summary>The directory above a file's folder when that lies directly below one called <c>runs</c>; else null.</summary>
    private static string? AboveRuns(string path) =>
        Path.GetDirectoryName(Path.GetDirectoryName(path)) is { } parent && string.Equals(Path.GetFileName(parent), RunsFolderName, StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(parent)
            : null;

    /// <summary>
    /// The folders below one called <c>runs</c> that hold what the folder above it kept: an earlier attempt of the run on top there, whatever
    /// the folder is called, or a run a rotation moved, by the name it gives a run of that id, as every other folder there of the same run has.
    /// What else lies there somebody put there, the legs of a matrix or a pipeline's shards numbered from 1, and is a folder like any other
    /// (plans/RUN_IDENTITY_PLAN.md 5.10). Where nothing says the id a file's run goes by, a file on top decides: that is how a rotation leaves them.
    /// </summary>
    private static HashSet<string> KeptFolders(IEnumerable<(string Path, string? Suite, string Id, bool Known)> files)
    {
        var all = files.ToList();
        var onTop = all.ToLookup(f => Path.GetDirectoryName(f.Path), f => (f.Suite, f.Id), StringComparer.Ordinal);
        return all.Where(f => AboveRuns(f.Path) is not null)
            .GroupBy(f => (Above: AboveRuns(f.Path), f.Suite, f.Id))
            .Where(run => onTop[run.Key.Above].Contains((run.Key.Suite, run.Key.Id))
                          || run.All(f => IsNamedByARotation(f.Path, f.Id) || !f.Known && onTop.Contains(run.Key.Above)))
            .SelectMany(run => run.Select(f => Path.GetDirectoryName(f.Path)!))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The reports directory a fragment or a report belongs to: its own, or - for one a rotation kept in runs/&lt;name&gt;/ - the directory above runs/.</summary>
    private static (string Directory, bool Kept) PlaceOf(string path, HashSet<string> keptFolders) =>
        Path.GetDirectoryName(path) is { } directory && keptFolders.Contains(directory) ? (AboveRuns(path)!, true) : (Path.GetDirectoryName(path) ?? "", false);

    /// <summary>
    /// Whether the folder a file is in has the name a rotation gives a run of that id: its sanitised form, or that with the -2, -3 it adds
    /// where one is there. An id minted off CI ends in a hash that only its own machine and folder give, and a report that does not say its
    /// id was given another here, so the time in it decides.
    /// </summary>
    private static bool IsNamedByARotation(string path, string runId)
    {
        var (folder, name) = (Path.GetFileName(Path.GetDirectoryName(path)) ?? "", HistoryRunId.DirectoryName(runId));
        if (!folder.StartsWith(MintedOffCi().IsMatch(runId) ? name[..^8] : name, StringComparison.OrdinalIgnoreCase) || folder.Length < name.Length)
            return false;
        return folder.Length == name.Length
               || folder[name.Length] == '-' && int.TryParse(folder.AsSpan(name.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 1;
    }

    [GeneratedRegex("^local:[0-9]{8}T[0-9]{6}Z:[0-9a-f]{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex MintedOffCi();

    /// <summary>
    /// One fragment per reports directory and run. A retained fragment with the id of the fragment on top
    /// of it is an earlier attempt of that run and is overlaid, oldest first by the run's own clock - path
    /// order would put the newest first. A retained fragment of any other run is left alone: it was
    /// recorded, or not, by the run that wrote it, and appending it now would put it out of order.
    /// </summary>
    private static List<HistoryFragment> Attempts(List<(string Path, HistoryFragment Fragment)> fragments,
        out Dictionary<(string? Suite, string Id), int> attemptCounts, out int retainedSkipped)
    {
        static (string? Suite, string Id) RunOf((string Path, HistoryFragment Fragment) f) => (f.Fragment.Run.Suite, f.Fragment.Run.Id);

        attemptCounts = [];
        var kept = KeptFolders(fragments.Select(f => (f.Path, f.Fragment.Run.Suite, f.Fragment.Run.Id, Known: true)));
        // Below runs/ of a folder that holds another run's fragment, and named by no rotation: left alone as well, with all that is below it.
        var folders = fragments.Select(f => Path.GetDirectoryName(f.Path)).ToHashSet(StringComparer.Ordinal);
        var others = fragments.Where(f => !PlaceOf(f.Path, kept).Kept && AboveRuns(f.Path) is { } above && folders.Contains(above))
            .Select(f => Path.GetDirectoryName(f.Path) + Path.DirectorySeparatorChar).ToList();
        var left = fragments.Where(f => !others.Exists(folder => f.Path.StartsWith(folder, StringComparison.Ordinal))).ToList();
        retainedSkipped = fragments.Count - left.Count;

        var result = new List<HistoryFragment>();
        foreach (var group in left.GroupBy(f => PlaceOf(f.Path, kept).Directory, StringComparer.Ordinal))
        {
            var tops = group.Where(f => !PlaceOf(f.Path, kept).Kept).ToList();
            var retained = group.Where(f => PlaceOf(f.Path, kept).Kept).ToList();
            // Retained runs given by name, with nothing on top of them, are read as they are, and the attempts of one run as attempts: the newest
            // stands on top of the others. Until #230 they folded as shards, which gave each scenario a second place.
            if (tops.Count == 0)
                tops = [.. retained.GroupBy(RunOf).Select(run => run.MaxBy(f => f.Fragment.Run.At))];

            foreach (var top in tops)
            {
                var attempts = retained.Where(f => f.Path != top.Path && RunOf(f) == RunOf(top)).OrderBy(f => f.Fragment.Run.At).Append(top).Select(f => f.Fragment).ToList();
                result.Add(attempts.Count == 1 ? top.Fragment : HistoryFold.Attempts(attempts));
                if (attempts.Count > 1)
                    attemptCounts[RunOf(top)] = Math.Max(attemptCounts.GetValueOrDefault(RunOf(top)), attempts.Count);
            }
            retainedSkipped += retained.Count(f => !tops.Exists(top => RunOf(top) == RunOf(f)));
        }
        return result;
    }

    /// <summary>
    /// The fragments under the inputs, in path order. A sweep leaves alone what it finds inside a rotation still
    /// being staged (<c>runs/.incoming-*</c>), never a retained run whatever it holds: a copy a failed rotation
    /// could not delete is the run on top a second time, and read as an earlier attempt it made every scenario
    /// of the run two attempts. What a sweep finds, never what it is given, as for merge: a staging directory
    /// named as an input is read.
    /// </summary>
    private static IEnumerable<string> FragmentFiles(IReadOnlyList<string> inputs, TextWriter error, out int staged, ref int unreadable)
    {
        staged = 0;
        var unlisted = 0;
        var files = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            string full;
            try { full = Path.GetFullPath(input); }
            catch (Exception exception) when (exception is ArgumentException or PathTooLongException or NotSupportedException)
            {
                error.WriteLine($"Not a path: {input}");
                continue;
            }

            if (File.Exists(full))
            {
                files.Add(full);
            }
            else if (Directory.Exists(full))
            {
                // runs/ is read: a retry's earlier attempts are kept there, and they fold into the run as attempts.
                bool LeftOut(string path) => ReportFolders.IsAttachment(full, path) || ReportFolders.IsBaseline(full, path);
                foreach (var file in FolderSweep.Files(full, HistoryFormat.FragmentFileName, LeftOut, Skipped))
                {
                    if (InAStagedRotation(full, file))
                        staged++;
                    else if (!LeftOut(file))
                        files.Add(file);
                }
            }
            else
            {
                error.WriteLine($"Not found: {input}");
            }
        }

        unreadable += unlisted;
        return files;

        // As a fragment that cannot be read is: the rest are recorded, and the command does not end as if they were all.
        void Skipped(string folder, Exception exception)
        {
            error.WriteLine($"Skipped {folder}: {exception.Message}");
            unlisted++;
        }
    }

    private static bool InAStagedRotation(string root, string file) =>
        Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).SkipLast(1)
            .Any(segment => segment.StartsWith(ReportFolders.IncomingPrefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The previous roster with every aliased id replaced by its current one, so a rename is not a missing scenario.</summary>
    private static HistoryRoster WithAliases(HistoryRoster previous, HistoryAliases aliases) => aliases.Apply(previous);

    private static HistoryRoster? LastFullRoster(HistoryLedger? held, HistoryRun run)
    {
        if (held is null)
            return null;
        // An earlier attempt of the same CI run is no run before it, and holds what the suite holds.
        if (held.WholeAttemptBefore(run) is { } attempt && held.Roster(attempt.RosterHash) is { } attempted)
            return HistoryAnalyzer.TestsOf(attempted, attempt);
        // Its own stream's, as a run in process reads it (HistoryAnalyzer): another branch's scenarios are none this run can be missing.
        var runs = held.PriorRuns(run, run.Stream, DefaultWindow);
        // Its tests: a scenario it recorded as not a test is none this run can be missing (HistoryAnalyzer.TestsOf).
        for (var i = runs.Count - 1; i >= 0; i--)
            if (runs[i].Partial != true && held.Roster(runs[i].RosterHash) is { } roster)
                return HistoryAnalyzer.TestsOf(roster, runs[i]);
        return null;
    }

    // ─── init ──────────────────────────────────────────────────

    /// <summary>
    /// Creates the ledger where the resolver will find it, and adds the <c>merge=union</c> attribute that
    /// lets two branches append without a conflict. Both idempotent: run it twice and it says so.
    /// </summary>
    private static int Init(string? explicitLedger, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        var cwd = Directory.GetCurrentDirectory();
        string ledger;
        var fromEnv = getEnv(HistoryFormat.EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(explicitLedger))
            ledger = Path.GetFullPath(explicitLedger);
        else if (!string.IsNullOrWhiteSpace(fromEnv) && !string.Equals(fromEnv.Trim(), HistoryFormat.EnvironmentOff, StringComparison.OrdinalIgnoreCase))
            ledger = Path.GetFullPath(fromEnv.Trim());
        else
        {
            var root = HistoryPathResolver.FindMarker(cwd)?.Root ?? cwd;
            ledger = Path.Combine(root, HistoryFormat.DirectoryName, HistoryFormat.FileName);
        }

        try
        {
            var directory = Path.GetDirectoryName(ledger)!;
            Directory.CreateDirectory(directory);
            if (File.Exists(ledger))
            {
                @out.WriteLine($"exists   {ledger}");
            }
            else
            {
                File.WriteAllText(ledger, HistoryJson.HeaderLine(Commands.Version) + "\n", new System.Text.UTF8Encoding(false));
                @out.WriteLine($"created  {ledger}");
            }

            // The attribute file sits beside the .kronikol directory - the repository root in the usual
            // shape - so `history.jsonl` under it matches at any depth.
            var attributesDirectory = string.Equals(Path.GetFileName(directory), HistoryFormat.DirectoryName, StringComparison.Ordinal)
                ? Path.GetDirectoryName(directory) ?? directory
                : directory;
            var attributes = Path.Combine(attributesDirectory, ".gitattributes");
            var existing = File.Exists(attributes) ? File.ReadAllText(attributes) : "";
            if (existing.Contains("history.jsonl", StringComparison.Ordinal))
            {
                @out.WriteLine($"present  {HistoryFormat.GitAttributesLine} in {attributes}");
            }
            else
            {
                var text = existing.Length == 0 || existing.EndsWith('\n') ? existing : existing + "\n";
                text += (existing.Length == 0 ? "" : "\n") + "# The Kronikol history ledger is append-only: two branches that both appended merge without a conflict\n"
                        + HistoryFormat.GitAttributesLine + "\n";
                File.WriteAllText(attributes, text, new System.Text.UTF8Encoding(false));
                @out.WriteLine($"added    {HistoryFormat.GitAttributesLine} to {attributes}");
            }

            @out.WriteLine($"Commit both. Runs append to the ledger; on CI they write {HistoryFormat.FragmentFileName} beside the report and `kronikol history record <reports-dir>` folds those in.");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Could not initialise the ledger at {ledger}: {exception.Message}");
            return 1;
        }
    }

    // ─── show ──────────────────────────────────────────────────

    private static int Show(IReadOnlyList<string> inputs, string? explicitLedger, string? suiteFilter, int window, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        if (inputs.Count > 0)
        {
            error.WriteLine("show takes no positional arguments; name the ledger with --history.");
            return 2;
        }

        var ledger = Locate(explicitLedger, null, getEnv, error, mustExist: true);
        if (ledger is null)
            return 2;

        var read = HistoryLedgerReader.Read(ledger, window);
        if (read.Ledger is not { } held)
        {
            error.WriteLine(read.Message);
            return 1;
        }

        @out.WriteLine($"ledger   {ledger}");
        @out.WriteLine($"format   v{held.Version?.ToString(CultureInfo.InvariantCulture) ?? "?"} · written by Kronikol {held.Generator ?? "?"} · {held.Stats.LinesScanned} lines, {held.Stats.RostersKept} rosters"
                       + (held.Stats.DamagedLines > 0 ? $" · {held.Stats.DamagedLines} damaged line(s) — run kronikol history verify" : ""));

        var suites = held.Suites
            .Where(s => suiteFilter is null || string.Equals(s, HistorySuites.Asked(suiteFilter), StringComparison.Ordinal))
            .OrderBy(s => s ?? "", StringComparer.Ordinal)
            .ToList();
        if (suites.Count == 0)
        {
            @out.WriteLine(suiteFilter is null ? "no runs recorded yet" : $"no runs recorded for suite {suiteFilter}");
            return 0;
        }

        foreach (var suite in suites)
        {
            var runs = held.Runs(suite);
            var last = runs[^1];
            var streams = runs.GroupBy(r => r.Stream, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key} ({g.Count().ToString(CultureInfo.InvariantCulture)})");
            @out.WriteLine();
            @out.WriteLine($"suite    {HistorySuites.Name(suite)}");
            @out.WriteLine($"  runs   {runs.Count.ToString(CultureInfo.InvariantCulture)} in the window of {window.ToString(CultureInfo.InvariantCulture)} · streams: {string.Join(", ", streams)}");
            @out.WriteLine($"  last   {last.Id} · {last.At.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)} · {last.Stream}"
                           + (last.Commit is { } commit ? $" · {(commit.Length > 7 ? commit[..7] : commit)}" : "")
                           + $" · {Describe(last)}"
                           + (last.Partial == true ? " · partial" : ""));
        }

        return 0;
    }

    private static string Describe(HistoryRun run)
    {
        var passed = run.Results.Count(c => c == HistoryFormat.Passed);
        var failed = run.Results.Count(c => c == HistoryFormat.Failed);
        var notATest = run.Results.Count(c => c == HistoryFormat.NotATest);
        var other = run.Results.Length - passed - failed - notATest;
        return $"{(run.Results.Length - notATest).ToString(CultureInfo.InvariantCulture)} scenarios: {passed.ToString(CultureInfo.InvariantCulture)} passed, {failed.ToString(CultureInfo.InvariantCulture)} failed"
               + (other > 0 ? $", {other.ToString(CultureInfo.InvariantCulture)} other" : "")
               + (notATest > 0 ? $", {notATest.ToString(CultureInfo.InvariantCulture)} not a test" : "");
    }

    /// <summary>
    /// A run's scenarios as a label counts them: its tests, and then what was not a test (an ingest's fold, a stack's
    /// start-up), which no count of the run's tests holds.
    /// </summary>
    internal static string Scenarios(HistoryRun run)
    {
        var notATest = run.Results.Count(c => c == HistoryFormat.NotATest);
        return $"{(run.Results.Length - notATest).ToString(CultureInfo.InvariantCulture)} scenarios"
               + (notATest > 0 ? $", {notATest.ToString(CultureInfo.InvariantCulture)} not a test" : "");
    }

    // ─── verify ────────────────────────────────────────────────

    private static int Verify(IReadOnlyList<string> inputs, string? explicitLedger, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        if (inputs.Count > 0)
        {
            error.WriteLine("verify takes no positional arguments; name the ledger with --history.");
            return 2;
        }

        var ledger = Locate(explicitLedger, null, getEnv, error, mustExist: true);
        if (ledger is null)
            return 2;

        IReadOnlyList<string> findings;
        bool namesAreGone;
        try
        {
            findings = HistoryLedgerReader.Verify(ledger, out namesAreGone);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Could not read {ledger}: {exception.Message}");
            return 1;
        }

        if (findings.Count == 0)
        {
            @out.WriteLine($"verified {ledger}: no findings");
            return 0;
        }

        @out.WriteLine($"{findings.Count.ToString(CultureInfo.InvariantCulture)} finding(s) in {ledger}:");
        foreach (var finding in findings)
            @out.WriteLine("  " + finding);
        if (namesAreGone)
            @out.WriteLine("Lines that name a suite's scenarios or calls are gone. A Kronikol.Tool older than 5.17.0 takes such lines out when it runs prune or compact: if one does, upgrade it. Each suite's next run writes back what it still uses.");
        @out.WriteLine("A damaged line is skipped by every reader; `kronikol history compact` rewrites the file without it.");
        return 1;
    }

    // ─── prune / compact ───────────────────────────────────────

    private static int Rewrite(IReadOnlyList<string> inputs, string? explicitLedger, int window, bool compact, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        var verb = compact ? "compact" : "prune";
        if (inputs.Count > 0)
        {
            error.WriteLine($"{verb} takes no positional arguments; name the ledger with --history.");
            return 2;
        }

        var ledger = Locate(explicitLedger, null, getEnv, error, mustExist: true);
        if (ledger is null)
            return 2;

        try
        {
            var result = compact
                ? HistoryLedgerWriter.Compact(ledger, window, Commands.Version)
                : HistoryLedgerWriter.Prune(ledger, window, Commands.Version);
            @out.WriteLine(compact
                ? $"compacted {ledger}: {result.RunsKept.ToString(CultureInfo.InvariantCulture)} run(s) kept in format v{result.Version.ToString(CultureInfo.InvariantCulture)}, error text kept for the last {window.ToString(CultureInfo.InvariantCulture)} run(s) per suite, {result.RostersDropped.ToString(CultureInfo.InvariantCulture)} unreferenced roster(s) dropped"
                  + (result.RunsWrittenSmaller > 0 ? $", {result.RunsWrittenSmaller.ToString(CultureInfo.InvariantCulture)} run line(s) written smaller" : "")
                : $"pruned {ledger}: {result.RunsDropped.ToString(CultureInfo.InvariantCulture)} run(s) dropped, {result.RunsKept.ToString(CultureInfo.InvariantCulture)} kept (the last {window.ToString(CultureInfo.InvariantCulture)} per suite), {result.RostersDropped.ToString(CultureInfo.InvariantCulture)} unreferenced roster(s) dropped");
            if (!compact)
                @out.WriteLine("Note: pruning makes the repository larger, not smaller — dropping the oldest line breaks git's delta chains. It is a read-cost control.");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error.WriteLine($"Could not {verb} {ledger}: {exception.Message}");
            return 1;
        }
    }

    // ─── usage ─────────────────────────────────────────────────

    public static void PrintUsage(TextWriter writer)
    {
        writer.WriteLine("kronikol history <command> [args]   Maintain the cross-run history ledger (.kronikol/history.jsonl).");
        writer.WriteLine();
        writer.WriteLine("  record   <reports-dir|History.run.json>...   fold a run's fragments into the ledger: one line per run, shards folded, duplicates skipped");
        writer.WriteLine("  init                                          create the ledger above the working directory and add the merge=union attribute");
        writer.WriteLine("  show     [--suite NAME] [--window N]          what the ledger holds: per suite, the runs, the streams, the last run");
        writer.WriteLine("  verify                                        check the file's structure; exit 1 with every finding when it is not sound");
        writer.WriteLine("  prune    [--window N]                         rewrite without the runs outside the window (default 50) - a read-cost control");
        writer.WriteLine("  compact  [--window N]                         rewrite in the current format, every run kept, error text kept for the window");
        writer.WriteLine("  gate     <report|dir> [--fail-on LIST]         exit 1 on what the ledger says is new: --fail-on new-failures,flaky,duration-regression,behaviour-change");
        writer.WriteLine("           [--max-new-failures N] [--min-pass-rate X] [--flaky-threshold X] [--slower-by X] [--slower-min-ms N] [--alternating-runs N] [--count-runs N] [--degraded-by X] [--min-runs N] [--branch NAME] [--suite NAME]   (default: new-failures; --branch: a pull request's target; --suite: one test project of a merged report)");
        writer.WriteLine("  quarantine <sid> --reason TEXT [--by NAME] [--until DATE] | <sid> --release | --list   .kronikol/quarantine.json beside the ledger");
        writer.WriteLine("  rename   <old-sid> <new-sid>                  alias an old stableId to its replacement (.kronikol/aliases.json); record suggests them");
        writer.WriteLine("  doctor [<reports-dir>...]                     the ledger, its companions, the merge attribute and what is expired or damaged;");
        writer.WriteLine("                                                with a reports directory, the runs kept under runs/ and what a killed rotation left");
        writer.WriteLine("  import   <report|dir>... [--from-ctrf|--from-allure] [--suite NAME] [--branch NAME] [--run-id ID]   runs from reports the run did not write:");
        writer.WriteLine("                                                the reports of one run are one line, as record makes one of fragments; --run-id names the line");
        writer.WriteLine();
        writer.WriteLine("  --history FILE   the ledger, instead of $KRONIKOL_HISTORY or the .kronikol/history.jsonl above the working directory");
        writer.WriteLine("  record --accept-renames   write the rename aliases record suggests");
        writer.WriteLine();
        writer.WriteLine("  Reading the ledger against a report is `kronikol query history <report>`.");
        writer.WriteLine("  Exit codes: 0 done, 1 could not read or write, 2 usage.");
    }
}
