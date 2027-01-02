using System.Globalization;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Reports.Merge;

namespace Kronikol.Tool;

/// <summary>
/// Implements <c>kronikol merge</c>: combine several mergeable <c>TestRunReport.json</c> files into a
/// single combined <c>TestRunReport.html</c> and, beside it, everything a run writes beside its report -
/// the merged data file, so a sharded run is something <c>kronikol query</c> can read and something a
/// later run can diff against; the failures digest and the instruction files, so it is something an
/// agent can debug from; the specifications of the whole suite and the component diagram's page; the schema
/// when <c>--schema</c> asks for it; and the pointer, so the job log says where it all went.
/// Returns a process exit code (0 = success).
/// </summary>
internal static class MergeCommand
{
    public static int Run(IReadOnlyList<string> args, TextWriter @out, TextWriter error) =>
        Run(args, @out, error, Environment.GetEnvironmentVariable);

    /// <summary>
    /// <paramref name="getEnvironmentVariable"/> is the environment the CI detection and the CI writers
    /// read, so a test can drive the GitHub Actions branches without being on GitHub Actions.
    /// </summary>
    public static int Run(IReadOnlyList<string> args, TextWriter @out, TextWriter error, Func<string, string?> getEnvironmentVariable)
    {
        var inputs = new List<string>();
        string output = "TestRunReport.html";
        string? title = null;
        var writeJson = true;
        var schema = false;
        var ciSummary = false;
        var publishArtifacts = false;
        var specifications = true;
        var componentDiagram = true;
        string? historyPath = null;
        string? optionsPath = null;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-o" or "--output":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    output = args[i];
                    break;
                case "-t" or "--title":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    title = args[i];
                    break;
                case "--no-json":
                    writeJson = false;
                    break;
                case "--schema":
                    schema = true;
                    break;
                case "--ci-summary":
                    ciSummary = true;
                    break;
                case "--publish-artifacts":
                    publishArtifacts = true;
                    break;
                case "--no-specifications":
                    specifications = false;
                    break;
                case "--no-component-diagram":
                    componentDiagram = false;
                    break;
                case "--history":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    historyPath = args[i];
                    break;
                case "--report-options":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    optionsPath = args[i];
                    break;
                case "-h" or "--help":
                    PrintUsage(@out);
                    return 0;
                default:
                    if (arg.StartsWith('-'))
                    {
                        error.WriteLine($"Unknown option: {arg}");
                        return 2;
                    }
                    inputs.Add(arg);
                    break;
            }
        }

        if (inputs.Count == 0)
        {
            error.WriteLine("No inputs given. Specify one or more files, directories, or glob patterns containing mergeable TestRunReport.json or .krkl files.");
            PrintUsage(error);
            return 2;
        }

        // What the caller says the report looks like, over what its runs agree on: the file, and the title over the file.
        var told = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (optionsPath is not null)
        {
            if (ReportOptionsFile.Read(optionsPath, error) is not { } read)
                return 2;
            told = read;
        }
        if (title is not null)
            told[ReportOptionsData.Title] = System.Text.Json.JsonSerializer.Serialize(title);

        MergeInputs found;
        try
        {
            found = MergeInputs.Resolve(inputs, error, History.HistoryRunBuilder.CiRunId(CiMetadataDetector.Detect(getEnvironmentVariable)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be listed may hold a shard, and a merge without it would read as the whole run.
            error.WriteLine($"Could not look for reports: {exception.Message}");
            return 1;
        }

        var files = found.Files;
        if (files.Count == 0)
        {
            error.WriteLine("No report to merge: nothing given is a TestRunReport.krkl, a TestRunReport.json or another file that holds a Kronikol report.");
            return 1;
        }

        // -o names the data file when it ends .krkl (plans/REPORT_FORMAT_PLAN.md 4.3): the report beside it takes .html.
        var compressOutput = output.EndsWith(".krkl", StringComparison.OrdinalIgnoreCase);
        if (compressOutput)
            output = Path.ChangeExtension(output, ".html");

        // Before anything is read or written. The check used to live below the render, where it could
        // only ever report the damage: the HTML destination was never compared against the inputs at all
        // - only the .json name derived from it - so `-o <a-shard>.json` overwrote a shard with half a
        // megabyte of HTML and then printed a message saying the shard had been protected.
        if (RefuseAnOutputThatIsAnInput(output, writeJson, schema, files, error))
            return 2;


        @out.WriteLine($"Merging {files.Count} report file(s):");
        foreach (var f in files)
            @out.WriteLine("  " + f);

        string written;
        ReportConfigurationOptions options;
        MergeableReport merged;
        History.HistoryVerdicts? history = null;
        var phase = new MergePhase(files);
        try
        {
            try
            {
                merged = MergeableReportRenderer.MergeFiles(files, phase.Starting, phase.AlsoReading);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A shard that could not be read, which the catch for the output below reported as "Could not write".
                error.WriteLine("Could not read a report: " + ex.Message);
                return 1;
            }
            // Nor over a report kept beneath one of them, which has been read with it (#231).
            if (RefuseAnOutputThatIsAnInput(output, writeJson, schema, phase.Kept, error))
                return 2;
            // The merge writes over nothing it read, the files the caller named beside the reports among them.
            merged = merged with { ReadFrom = [.. merged.ReadFrom, .. new[] { optionsPath, historyPath }.OfType<string>().Select(Path.GetFullPath)] };
            // What may be missing is said in the report as well: whoever reads it does not see this job's log.
            if (found.Missing.Count > 0)
                merged = merged with { Diagnostics = [.. merged.Diagnostics, .. found.Missing.Select(said => new DiagnosticEntry(DiagnosticKind.Other, "The merge " + said))] };
            // Whose the scenarios are, where the reports are of several test projects: one whose suite was not found shows here.
            if (merged.Features.GroupBy(f => f.Suite ?? "", StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).ToList() is { Count: > 1 } suites)
                @out.WriteLine($"{suites.Count} suites: " + string.Join(", ", suites.Select(suite =>
                    $"{History.HistorySuites.Name(suite.Key.Length == 0 ? null : suite.Key)} ({suite.Sum(f => f.Scenarios.Length)} scenario{(suite.Sum(f => f.Scenarios.Length) == 1 ? "" : "s")})")));
            // What the merge did about a run that took several processes (#231): what it put back, and what it knows of and was not given.
            // What a process ran that left no report nobody knows, so a scenario that is not here was not taken out of the suite.
            if (found.StandIns.Count > 0)
                merged = merged with
                {
                    NotGiven = [.. found.StandIns.Select(one => one.Said), .. merged.NotGiven],
                    LacksTestsOf = [.. merged.LacksTestsOf.Concat(found.StandIns.Select(one => one.Suite)).Distinct(StringComparer.Ordinal)],
                    Diagnostics = [.. merged.Diagnostics, .. found.StandIns.Select(one => new DiagnosticEntry(DiagnosticKind.Other, one.Said))]
                };
            foreach (var putBack in merged.PutBack)
                @out.WriteLine(putBack);
            foreach (var missing in merged.NotGiven)
                error.WriteLine("Warning: " + missing);

            // The shards' files are carried beside the merged report before anything is written, so the entry saying which
            // could not be (#148) is on the report itself: its HTML, its data file, its digest, its labs page and kronikol
            // query all read the one list. Render alone could only add it to the HTML it draws.
            phase.Enter("carrying the shards' attachments beside the merged report", "attachments");
            if (MergeableReportRenderer.DestinationDirectory(output) is { Length: > 0 } destination)
                merged = MergeableReportRenderer.CarryAttachments(merged, destination);
            if (historyPath is not null)
            {
                history = ReadHistory(historyPath, merged, error, getEnvironmentVariable, out var historyExit);
                if (history is null)
                    return historyExit;
            }
            // As its runs drew theirs, with what the caller says over it (plans/MERGE_AS_ONE_RUN_PLAN.md 6.2).
            options = ReportOptionsData.Apply(told, merged.RunOptions());
            // The merged file says what its page is drawn with, the flags included, so a merge of it draws the same.
            if (merged.OptionsSet is not null || told.Count > 0)
                merged = merged with { OptionsSet = ReportOptionsData.NotAtDefault(options) };
            if (told.ContainsKey(ReportOptionsData.Server))
                merged = merged with { PlantUmlServer = options.PlantUmlServerBaseUrl, NoPlantUmlServerBecause = null };
            // After the options were recorded: what this merge leaves out says nothing of what the runs asked for.
            if (!specifications)
                options.GenerateSpecificationsReport = options.GenerateSpecificationsData = options.GenerateSpecificationsMarkdown = false;
            if (!componentDiagram)
                options.GenerateComponentDiagram = false;
            // Said where the person who can settle it reads, and not in the report: nine projects have nine titles, and nothing is wrong with that.
            var differing = merged.OptionsDiffering.Where(option => ReportOptionsData.ReadByAMerge(option, specifications) && !told.ContainsKey(option)).ToList();
            if (differing.Count > 0)
                @out.WriteLine($"The reports differ on {differing.Count} report option{(differing.Count == 1 ? ", left at its default" : "s, left at their defaults")}: {string.Join(", ", differing)}. Set {(differing.Count == 1 ? "it" : "one")} with --report-options.");
            phase.Enter($"rendering the HTML report {output}", "render");
            written = MergeableReportRenderer.RenderCarried(merged, output, title, options, history);
            @out.WriteLine($"Wrote combined report to {written}");
        }
        catch (OutOfMemoryException)
        {
            error.WriteLine(phase.OutOfMemory());
            return 1;
        }
        catch (FormatException ex)
        {
            error.WriteLine("Failed to read a report: " + ex.Message);
            return 1;
        }
        catch (System.Text.Json.JsonException ex)
        {
            error.WriteLine("A report file is not valid JSON: " + ex.Message);
            return 1;
        }
        catch (Exception ex) when (QueryWriter.IsAWriteFailure(ex))
        {
            error.WriteLine($"Could not write {output}: {ex.Message}");
            return 1;
        }

        // `--no-json` is documented as "the HTML only", and means it: no data file, and none of the files
        // that exist to help somebody read the data file.
        if (!writeJson)
            return 0;

        // Only after the render succeeded: a data file beside a report that was never written is worse
        // than neither, because the next command finds it and believes the merge worked.
        // Compressed when -o asked for it or any shard was, so that a merged report never loses ground against its shards.
        string? dataFile;
        try
        {
            phase.Enter("writing the merged data file; the HTML report was written", "data file");
            dataFile = WriteMergedData(merged, written, compressOutput || merged.FileCompressed, @out, error);
        }
        catch (OutOfMemoryException)
        {
            error.WriteLine(phase.OutOfMemory());
            return 1;
        }
        if (dataFile is null)
            return 1;

        // The rest of what a run writes beside its report. A merge used to stop at the two files above,
        // so the one shape of run that is always on CI had no Failures.md to read first, no CLAUDE.md to
        // load, no schema, no pointer in the job log and nothing in the job summary.
        try
        {
            options.GenerateTestRunReportSchema = schema;
            options.WriteCiSummary = ciSummary;
            options.PublishCiArtifacts = publishArtifacts;
            phase.Enter("writing the files beside the merged report; the report and its data file were written", "beside");
            MergedRunOutputs.Write(merged, written, dataFile, options, @out, error, getEnvironmentVariable, history);
            return 0;
        }
        catch (OutOfMemoryException)
        {
            error.WriteLine(phase.OutOfMemory());
            return 1;
        }
        catch (Exception ex)
        {
            // The report and its data file are on disk and usable; what is missing is the tail. Say so and
            // fail, rather than let a CI step that asked for a merged report believe it got everything.
            error.WriteLine($"The merged report was written, but the files beside it were not: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// The merged run read against the ledger <c>--history</c> named: the same analysis a run performs,
    /// over the merged features, so the labs page beside the merged report shows history and the digest works
    /// through regressions first. Never folds — the shards' fragments are <c>kronikol history record</c>'s job —
    /// because a merge is a render, and a render that also wrote to the ledger would record every
    /// re-render as a run.
    /// </summary>
    private static History.HistoryVerdicts? ReadHistory(string path, MergeableReport merged, TextWriter error, Func<string, string?> getEnvironmentVariable, out int exit)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            error.WriteLine($"No ledger at {full}. --history names the .kronikol/history.jsonl the shards' runs were recorded into (kronikol history record folds their History.run.json fragments into it).");
            exit = 2;
            return null;
        }

        // The analysis's window and the run before it, as query history reads (#192 R1): the merged run is the ledger's
        // newest line once its shards are recorded, and a read of the window alone sent the analysis back for one more.
        var window = new History.HistoryAnalysisOptions().Window;
        var read = History.HistoryLedgerReader.Read(full, ReportHistory.ReadWindow(window, merged.RunIds.Count));
        if (read.Ledger is not { } ledger)
        {
            error.WriteLine(read.Message);
            exit = 1;
            return null;
        }

        var branch = CiMetadataDetector.PullRequestTarget(getEnvironmentVariable);
        History.HistoryQuarantineList? quarantine = null;
        History.HistoryAliases? aliases = null;
        try
        {
            quarantine = History.HistoryQuarantineList.Load(History.HistoryQuarantineList.PathBeside(full));
            aliases = History.HistoryAliases.Load(History.HistoryAliases.PathBeside(full));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)
        {
            error.WriteLine($"The quarantine or alias file beside {full} could not be read and was ignored: {exception.Message}");
        }
        var runs = HistoryRunsOf(merged, ledger, aliases);

        exit = 0;
        // A pull request build reads against the branch it targets, as the shards' own runs did.
        return History.HistorySuites.Analyse(ledger, runs, new History.HistoryAnalysisOptions
        {
            Branch = branch
        }, quarantine, aliases);
    }

    /// <summary>
    /// The merged run as the history analysis reads it (#192 R2, plan 3.9): built with the rules the shards recorded, where
    /// it was built under none against runs recorded under them, and, given a ledger, found in it under the ids its runs are
    /// recorded under (#230) and bridged to the patterns the lines of its suite were recorded under, as query history does with
    /// a run it rebuilds from a report. Its calls are its own, and the list its call sets index into beside it: it has every one,
    /// where a report has none, so a change can be named whether or not the ledger holds the run.
    /// <para>
    /// A run for each suite the merged report holds (#152, plans/MERGED_SUITES_PLAN.md 5.4), in the report's order: its scenarios and the
    /// calls they made, as that suite's own run was built. A call of no scenario is in none, since a merge does not know whose it was, but
    /// for one that expired, which names the scenario it came from.
    /// </para>
    /// </summary>
    internal static IReadOnlyList<History.SuiteRun> HistoryRunsOf(MergeableReport merged, History.HistoryLedger? ledger = null, History.HistoryAliases? aliases = null)
    {
        // The order the run builder and every writer put a report's features in, so that a row is the scenario's sN.
        var (rows, row) = (new List<(Feature Feature, int First)>(), 0);
        foreach (var feature in merged.Features.OrderBy(f => f.DisplayName))
        {
            rows.Add((feature, row));
            row += feature.Scenarios.Length;
        }

        var several = FeatureSuites.Several(merged.Features);
        var runs = new List<History.SuiteRun>();
        foreach (var suite in rows.GroupBy(r => r.Feature.Suite ?? "", StringComparer.Ordinal))
        {
            var features = suite.Select(r => r.Feature).ToArray();
            var scenarios = features.SelectMany(f => f.Scenarios).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            // The runs its part is from: off CI, and where a project's report is an earlier run's, not the ones the others' are from.
            var its = merged.PartOf(several ? features[0].Suite : merged.Suite);
            var built = History.HistoryRunBuilder.Build(features,
                several ? [.. merged.Interactions.Where(i => scenarios.Contains(i.TestId) || i.ExpiredFromTestId is { } from && scenarios.Contains(from))] : merged.Interactions,
                its.Suite, its.CiMetadata, new DateTimeOffset(its.EndTime.ToUniversalTime()),
                new History.HistoryBuildOptions
                {
                    ServiceId = merged.ServiceId, ShapeRules = History.HistoryShapeRules.Create(merged.ShapeTemplates), FromDataFiles = true,
                    // What its scenarios' ids were while no release found its suite, as its own report says that none did (#194).
                    EarlierIds = ScenarioStableId.RulesBefore(its.FoundSince is not null)
                },
                its.RunIds.Count > 0 ? its.RunIds[^1] : null);
            var run = built.Run with
            {
                Ids = its.RunIds.Count > 0 ? its.RunIds : null, CiId = History.HistoryRunBuilder.CiRunId(its.CiMetadata),
                // A merge that knows of scenarios of the suite's that it does not have (#231) is no whole run of it: they were not taken out of the suite.
                Partial = merged.LacksSomeOf(its.Suite) ? true : built.Run.Partial
            };
            if (ledger is not null)
                run = ReportHistory.Bridged(ReportHistory.FoundIn(ledger, built.Roster, run), built.Roster, built.RawCalls, ledger, aliases);
            runs.Add(new History.SuiteRun(new History.HistoryFragment(History.HistoryFormat.Version, built.Roster, run, built.Shapes),
                [.. suite.SelectMany(r => Enumerable.Range(r.First, r.Feature.Scenarios.Length))], HasCalls: true));
        }
        return runs;
    }

    /// <summary>
    /// Refuses, before a byte is written, an <c>-o</c> that names one of the files being merged.
    /// </summary>
    /// <remarks>
    /// <para><b>Both</b> destinations are checked, because <c>merge</c> writes two files from one
    /// argument. The guard used to compare only the <c>.json</c> name derived from <c>-o</c>, so the
    /// <c>.html</c> spelling was protected and the <c>.json</c> spelling destroyed the shard it was
    /// pointed at - while printing a refusal that described a protection which had not happened. Because
    /// a directory input is swept recursively for <c>*.json</c>, the next run of the same command would
    /// then merge its own output back in and double-count everything.</para>
    ///
    /// <para><c>--no-json</c> skipped the helper the old check lived inside, so the one invocation that
    /// produces no data file at all was also the one with no protection and nothing on stderr. It is now
    /// the reason the JSON destination is checked only when it will actually be written, and the reason
    /// the HTML destination is checked unconditionally.</para>
    ///
    /// <para>The schema <c>--schema</c> asks for is checked too, as a report may be called as one is. The other files the tail
    /// writes, <c>Failures.md</c> and <c>CLAUDE.md</c> among them, need no check: none has a name that a shard is given.</para>
    /// </remarks>
    private static bool RefuseAnOutputThatIsAnInput(string output, bool writeJson, bool schema, List<string> inputs, TextWriter error)
    {
        var html = Path.GetFullPath(output);
        // Either name the data file may take: .krkl when -o or a shard asks for it, which is known once the shards are read.
        var json = Path.GetFullPath(Path.ChangeExtension(output, ".json"));
        var krkl = Path.GetFullPath(Path.ChangeExtension(output, ".krkl"));

        // By where they are: a link to a shard's folder is that folder, and the shard would be written over through it.
        var places = new FolderSweep.RealPaths();
        var read = inputs.Select(places.OfFile).ToHashSet(StringComparer.OrdinalIgnoreCase);

        (string, string)[] written = writeJson ? [(html, "combined report"), (json, "merged data file"), (krkl, "merged data file")] : [(html, "combined report")];
        if (writeJson && schema)
            written = [.. written, (Path.GetFullPath(Path.ChangeExtension(output, ".schema.json")), "schema")];
        foreach (var (destination, what) in written)
        {
            if (!read.Contains(places.OfFile(destination)))
                continue;

            error.WriteLine($"Not merging: the {what} would be written to {destination}, which is one of the inputs.");
            error.WriteLine("Choose a different -o — outside the directory being merged, or with a name no shard uses.");
            return true;
        }

        return false;
    }

    /// <summary>
    /// Writes the merged data file beside the merged HTML, taking its name from <c>-o</c> so the two
    /// always travel together. Returns the path written, or null when it could not be.
    /// </summary>
    /// <remarks>
    /// Unguarded until 3.5.0, and masked only by the HTML render running first: an unwritable -o
    /// reached this line as an unhandled throw after the merge had already succeeded. Since 3.6.0 the
    /// caller acts on the answer rather than discarding it - a merge that wrote a report and failed to
    /// write the data file beside it has not done what it was asked, and must not exit 0.
    /// </remarks>
    private static string? WriteMergedData(MergeableReport merged, string writtenHtml, bool compress, TextWriter @out, TextWriter error)
    {
        var destination = Path.GetFullPath(Path.ChangeExtension(writtenHtml, compress ? ".krkl" : ".json"));

        var wrote = compress
            ? QueryWriter.TryWriteFile(destination, stream =>
            {
                PhaseHookForTests.Value?.Invoke("data");
                MergeableReportRenderer.WriteCompressed(merged, stream);
            }, error, "-o")
            // Streamed as the compressed file is, the same bytes Serialize returns (plans/LARGE_SHARDS_MERGE_PLAN.md 5.6).
            : QueryWriter.TryWriteFile(destination, stream =>
            {
                PhaseHookForTests.Value?.Invoke("data");
                MergeableReportRenderer.WritePlain(merged, stream);
            }, error, "-o");
        if (!wrote)
            return null;

        @out.WriteLine($"Wrote merged data to {destination}");
        return destination;
    }

    /// <summary>Called with each phase's key as it starts, for the facts that run out of memory in one (T11).</summary>
    internal static readonly AsyncLocal<Action<string>?> PhaseHookForTests = new();

    /// <summary>Where to read what a merge holds in memory, named in its out-of-memory message.</summary>
    internal const string MemoryHelp = "https://github.com/lemonlion/Kronikol/wiki/Merging-Parallel-Reports#memory";

    /// <summary>
    /// What the merge is doing, so that running out of memory names the phase and the shard rather than letting the runtime
    /// print "Out of memory." and abort (#244). It cannot name what it cannot catch: a process the operating system kills
    /// for its memory (exit 137 on Linux) ends without an exception.
    /// </summary>
    private sealed class MergePhase(IReadOnlyList<string> files)
    {
        private string _doing = "reading the shards";
        private int _shard = -1;

        public void Starting(int index)
        {
            if (index < files.Count)
            {
                _shard = index;
                _doing = $"reading shard {index + 1} of {files.Count} ({Describe(files[index])})";
                if (index > 0 && JsonBytes(files.Take(index)) is { } before)
                    _doing += string.Create(CultureInfo.InvariantCulture, $" after reading {before:N0} bytes of JSON from {(index == 1 ? "shard 1" : $"shards 1 to {index}")}");
                PhaseHookForTests.Value?.Invoke($"read {index + 1}");
            }
            else
            {
                _shard = -1;
                _doing = JsonBytes(files) is { } all
                    ? string.Create(CultureInfo.InvariantCulture, $"merging the {files.Count} shards ({all:N0} bytes of JSON)")
                    : $"merging the {files.Count} shards";
                PhaseHookForTests.Value?.Invoke("merge");
            }
        }

        /// <summary>The reports read with the shards they are kept beneath.</summary>
        public List<string> Kept { get; } = [];

        /// <summary>An earlier process's report, kept beneath one of the shards and put back with it (#231).</summary>
        public void AlsoReading(string file)
        {
            Kept.Add(file);
            Enter($"reading {Describe(file)}, which an earlier process of a shard's run wrote", "read kept");
        }

        public void Enter(string doing, string key)
        {
            _shard = -1;
            _doing = doing;
            PhaseHookForTests.Value?.Invoke(key);
        }

        public string OutOfMemory() =>
            $"Ran out of memory {_doing}. The merge holds every shard's scenarios in memory at once, about what one run of the "
            + $"whole suite holds; see {MemoryHelp} for what it needs and how to split the run.";

        private static string Describe(string path) =>
            JsonBytes([path]) is { } json ? string.Create(CultureInfo.InvariantCulture, $"{path}, {json:N0} bytes of JSON") : path;

        /// <summary>The JSON the files hold, where each says: a compressed file's marker, a plain file's length.</summary>
        private static long? JsonBytes(IEnumerable<string> paths)
        {
            long total = 0;
            // Once for all the files: in the loop it was taken from the stack again for each, which the build warned of (CA2014).
            Span<byte> head = stackalloc byte[Kronikol.Compression.ReportFileFormat.MarkerLength];
            foreach (var path in paths)
            {
                try
                {
                    using var file = File.OpenRead(path);
                    var read = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
                    var form = Kronikol.Compression.ReportFileFormat.Detect(head[..read], out var declared);
                    if (declared is { } length)
                        total += length;
                    else if (form == Kronikol.Compression.ReportForm.Json)
                        total += file.Length;
                    else
                        return null;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }
            return total;
        }
    }

    /// <summary>The report files the inputs come to (<see cref="MergeInputs"/>).</summary>
    internal static List<string> ResolveInputFiles(IEnumerable<string> inputs, TextWriter error) => MergeInputs.Resolve(inputs, error).Files;

    public static void PrintUsage(TextWriter w)
    {
        w.WriteLine("Usage: kronikol merge <inputs...> [-o <output.html>] [-t <title>] [--no-json] [--schema] [--ci-summary] [--publish-artifacts] [--no-specifications] [--no-component-diagram] [--history <ledger>] [--report-options <file>]");
        w.WriteLine();
        w.WriteLine("  Combines several mergeable TestRunReport.json or .krkl files (produced with");
        w.WriteLine("  ReportConfigurationOptions.GenerateMergeableData = true) into one combined HTML report, and");
        w.WriteLine("  writes beside it what a run writes beside its report: the merged data file - readable with");
        w.WriteLine("  `kronikol query`, and usable as the baseline a later run diffs against - plus Failures.md and");
        w.WriteLine("  Failures.jsonl, CLAUDE.md and AGENTS.md, Specifications.html and Specifications.yml,");
        w.WriteLine("  ComponentDiagram.html, the data file's schema with --schema, and the labs page");
        w.WriteLine("  (<output>.labs.html) when --history read a ledger or a shard recorded a diagnostic. Ends with the pointer");
        w.WriteLine("  a run prints: where the files are, how big the data file is, what failed, and the command");
        w.WriteLine("  that explains it. A shard given twice - the same artifact in two folders, a previous merge's");
        w.WriteLine("  output left in the directory - is counted once.");
        w.WriteLine("  Reports of several test projects stay apart where each names its suite (SuiteName): each feature");
        w.WriteLine("  says which project it is from, and --history reads each against its own runs. The merge prints the");
        w.WriteLine("  suites it found; with no such line it found one, or none was named.");
        w.WriteLine();
        w.WriteLine("Arguments:");
        w.WriteLine("  <inputs...>          Files, directories (searched recursively), or patterns with a wildcard in the");
        w.WriteLine("                       last part. A directory or a pattern gives the reports in it, known by their name");
        w.WriteLine("                       or by what they hold, and the merge says which other files it left. A `baseline`,");
        w.WriteLine("                       `runs` or `attachments` folder is not searched: last-green, the runs before this");
        w.WriteLine("                       one, and files a report attached, none of them a shard. What an earlier process");
        w.WriteLine("                       of a report's own run left in the `runs` folder beside it, the step before in one");
        w.WriteLine("                       job or the first try before a retry, is put back into that report.");
        w.WriteLine("Options:");
        w.WriteLine("  -o, --output <path>  Output HTML path (default: TestRunReport.html). The data file takes the same");
        w.WriteLine("                       name with .json (.krkl, compressed, when a shard was or -o names a .krkl),");
        w.WriteLine("                       and the schema --schema writes takes it with .schema.json.");
        w.WriteLine("  -t, --title <text>   Report title (default: the one the runs' reports share, else \"Test Run Report\").");
        w.WriteLine("      --no-json        Write the HTML only (the report, and its labs page when it has one): no data");
        w.WriteLine("                       file, and none of the other files beside it.");
        w.WriteLine("      --schema         Also write the data file's schema beside it, <output>.schema.json; 5.0.0");
        w.WriteLine("                       writes none unless asked.");
        w.WriteLine("      --ci-summary     Also write CiSummary.md and post it to the CI job summary (GitHub Actions");
        w.WriteLine("                       step summary, Azure DevOps upload). Its pictures come from the PlantUML server");
        w.WriteLine("                       the runs use (PlantUmlServerBaseUrl); where the reports name different ones, or");
        w.WriteLine("                       do not say, it has none. Off, a failing merge on CI still posts the short");
        w.WriteLine("                       \"Debug this run\" section, as a failing run does.");
        w.WriteLine("      --publish-artifacts");
        w.WriteLine("                       Hand the output directory to the CI artifact upload (GitHub Actions");
        w.WriteLine("                       `reports-path` output, Azure DevOps artifact.upload).");
        w.WriteLine("      --no-specifications");
        w.WriteLine("                       Write no specifications. Without it a merge writes them as a run does, for the");
        w.WriteLine("                       whole suite: blank where a test failed or has no verdict, and none where the");
        w.WriteLine("                       reports hold a part of a suite, by its ExpectedTestCount, which the merge says.");
        w.WriteLine("                       Specifications.md and ctrf-report.json are written where the runs asked for them.");
        w.WriteLine("      --no-component-diagram");
        w.WriteLine("                       Write no ComponentDiagram.html, and leave the report's Components tab out.");
        w.WriteLine("      --history <path> Read the cross-run ledger (.kronikol/history.jsonl) and show what the last runs");
        w.WriteLine("                       said: the report's History tab, the History section, sparklines and verdicts");
        w.WriteLine("                       on the labs page beside it, and the history lines in Failures.md and the");
        w.WriteLine("                       pointer. Never writes to the ledger; `kronikol history record` folds the");
        w.WriteLine("                       shards' History.run.json fragments into it.");
        w.WriteLine("      --report-options <file>");
        w.WriteLine("                       What the merged report looks like, as a JSON object of report options:");
        w.WriteLine("                       { \"testRunReportTitle\": \"Shop tests\", \"testRunReportToggleDefaults\":");
        w.WriteLine("                       { \"featuresExpanded\": true } }. Without it the report looks as its runs' own do:");
        w.WriteLine("                       a mergeable file says what its run was told (reportOptions, from 5.41.0), and an");
        w.WriteLine("                       option the reports differ on is left at its default, which the merge says. The");
        w.WriteLine("                       file has the last word, but for -t. A name or a value it does not know: exit 2.");
        w.WriteLine("  -h, --help           Show this help.");
        w.WriteLine();
        w.WriteLine("Example:");
        w.WriteLine("  kronikol merge ./artifacts -o TestRunReport.html -t \"Nightly\"");
    }
}
