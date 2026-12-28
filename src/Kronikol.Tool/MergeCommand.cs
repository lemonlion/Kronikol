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
/// agent can debug from; the schema when <c>--schema</c> asks for it; and the pointer, so the job log
/// says where it all went.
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
        string? historyPath = null;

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
                case "--history":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    historyPath = args[i];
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

        List<string> files;
        try
        {
            files = ResolveInputFiles(inputs, error);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be listed may hold a shard, and a merge without it would read as the whole run.
            error.WriteLine($"Could not look for reports: {exception.Message}");
            return 1;
        }

        if (files.Count == 0)
        {
            error.WriteLine("No matching report files found. Ensure the tests were run with GenerateMergeableData enabled.");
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
        if (RefuseAnOutputThatIsAnInput(output, writeJson, files, error))
            return 2;


        @out.WriteLine($"Merging {files.Count} report file(s):");
        foreach (var f in files)
            @out.WriteLine("  " + f);

        string written;
        MergeableReport merged;
        History.HistoryVerdicts? history = null;
        var phase = new MergePhase(files);
        try
        {
            try
            {
                merged = MergeableReportRenderer.MergeFiles(files, phase.Starting);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A shard that could not be read, which the catch for the output below reported as "Could not write".
                error.WriteLine("Could not read a report: " + ex.Message);
                return 1;
            }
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
            // A default report, as a run writes: what --history read is on the labs page beside it, with the
            // shards' diagnostics (plans/HISTORY_AND_DIAGNOSTICS_MOVE_PLAN.md).
            phase.Enter($"rendering the HTML report {output}", "render");
            written = MergeableReportRenderer.RenderCarried(merged, output, title, options: new ReportConfigurationOptions(), history: history);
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
            var options = new ReportConfigurationOptions
            {
                GenerateTestRunReportSchema = schema,
                WriteCiSummary = ciSummary,
                PublishCiArtifacts = publishArtifacts
            };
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
        var (roster, run) = HistoryRunOf(merged, ledger);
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

        exit = 0;
        // A pull request build reads against the branch it targets, as the shards' own runs did.
        return History.HistoryAnalyzer.Analyse(ledger, roster, run, new History.HistoryAnalysisOptions
        {
            Branch = branch
        }, quarantine, aliases);
    }

    /// <summary>
    /// The merged run as the history analysis reads it (#192 R2, plan 3.9): built with the rules the shards recorded, where
    /// it was built under none against runs recorded under them, and, given a ledger, found in it under the ids its runs are
    /// recorded under (#230) and bridged to the patterns the lines of its suite were recorded under, as query history does with
    /// a run it rebuilds from a report. Its calls are its own: it has every one, where a report has none.
    /// </summary>
    internal static (History.HistoryRoster Roster, History.HistoryRun Run) HistoryRunOf(MergeableReport merged, History.HistoryLedger? ledger = null)
    {
        var built = History.HistoryRunBuilder.Build(merged.Features, merged.Interactions, merged.Suite, merged.CiMetadata,
            new DateTimeOffset(merged.EndTime.ToUniversalTime()),
            new History.HistoryBuildOptions { ServiceId = merged.ServiceId, ShapeRules = History.HistoryShapeRules.Create(merged.ShapeTemplates) },
            merged.RunIds.Count > 0 ? merged.RunIds[^1] : null);
        var run = built.Run with { Ids = merged.RunIds.Count > 0 ? merged.RunIds : null, CiId = History.HistoryRunBuilder.CiRunId(merged.CiMetadata) };
        if (ledger is not null)
            run = ReportHistory.Bridged(ReportHistory.FoundIn(ledger, built.Roster, run), built.RawCalls, ledger);
        return (built.Roster, run);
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
    /// <para>The files the tail writes - <c>Failures.md</c>, <c>CLAUDE.md</c>, the schema - need no
    /// check: an input is a <c>*.json</c> that is not a <c>*.schema.json</c>, and none of them is one.</para>
    /// </remarks>
    private static bool RefuseAnOutputThatIsAnInput(string output, bool writeJson, List<string> inputs, TextWriter error)
    {
        var html = Path.GetFullPath(output);
        // Either name the data file may take: .krkl when -o or a shard asks for it, which is known once the shards are read.
        var json = Path.GetFullPath(Path.ChangeExtension(output, ".json"));
        var krkl = Path.GetFullPath(Path.ChangeExtension(output, ".krkl"));

        // By where they are: a link to a shard's folder is that folder, and the shard would be written over through it.
        var paths = new FolderSweep.RealPaths();
        string Real(string file) => Path.Combine(paths.Of(Path.GetDirectoryName(file)!), Path.GetFileName(file));
        var read = inputs.Select(Real).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (destination, what) in writeJson
                     ? new[] { (html, "combined report"), (json, "merged data file"), (krkl, "merged data file") }
                     : [(html, "combined report")])
        {
            if (!read.Contains(Real(destination)))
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
            foreach (var path in paths)
            {
                try
                {
                    using var file = File.OpenRead(path);
                    Span<byte> head = stackalloc byte[Kronikol.Compression.ReportFileFormat.MarkerLength];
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

    /// <summary>
    /// Expands the supplied inputs into a deduplicated, ordered list of report files. Each input may be a
    /// file, a directory (searched recursively for <c>*.json</c>), or a glob pattern. Schema files
    /// (<c>*.schema.json</c>) are excluded.
    /// </summary>
    internal static List<string> ResolveInputFiles(IEnumerable<string> inputs, TextWriter error)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var besideAReport = new SortedSet<string>(StringComparer.Ordinal);
        var skipped = 0;
        var underAttachments = 0;

        void Add(string path)
        {
            if (path.EndsWith(".schema.json", StringComparison.OrdinalIgnoreCase))
                return;
            var full = Path.GetFullPath(path);
            if (seen.Add(full))
                result.Add(full);
        }

        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
            {
                // A `baseline/` folder is last-green, kept beside a run for `query diff --baseline`, and
                // `runs/` holds the runs before this one. Sweeping either in as a shard would merge
                // yesterday's results into today's: a green report gained a retained run's failure.
                // What a sweep FINDS, not what it is GIVEN: `merge Reports/runs/gh_1_1` is still read.
                var found = FolderSweep.Files(input, leftOut: f => ReportFolders.IsReserved(input, f))
                    .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".krkl", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                // A run's or last-green's are routine, but a shard someone put under attachments/ would be lost without a word.
                underAttachments += found.Count(f => ReportFolders.IsAttachment(input, f));
                foreach (var f in QueryCommand.DistinctReports(found.Where(f => !ReportFolders.IsReserved(input, f)), error))
                {
                    // What Kronikol itself writes beside a report, by name: none of them is a report, and
                    // the reader fails the whole merge on the first one (every history-enabled run has
                    // written History.run.json since 3.9.0). By NAME, and only when FOUND: a rule that
                    // skipped anything without `features` would drop a truncated shard without a word,
                    // and a file named on the command line is still read and refused for what it is.
                    if (ReportFolders.IsWrittenBesideAReport(Path.GetFileName(f)))
                    {
                        skipped++;
                        besideAReport.Add(Path.GetFileName(f));
                        continue;
                    }

                    Add(f);
                }
            }
            else if (File.Exists(input))
            {
                Add(input);
            }
            else
            {
                // Treat as a glob relative to the current directory (or a rooted base).
                var dir = Path.GetDirectoryName(input);
                var pattern = Path.GetFileName(input);
                var baseDir = string.IsNullOrEmpty(dir) ? Directory.GetCurrentDirectory() : dir;
                if (string.IsNullOrEmpty(pattern) || !Directory.Exists(baseDir))
                {
                    error.WriteLine($"Input not found: {input}");
                    continue;
                }
                var matches = Directory.EnumerateFiles(baseDir, pattern, SearchOption.TopDirectoryOnly)
                    .OrderBy(x => x, StringComparer.Ordinal).ToArray();
                if (matches.Length == 0)
                    error.WriteLine($"No files matched: {input}");
                foreach (var f in matches)
                    Add(f);
            }
        }

        if (underAttachments > 0)
            error.WriteLine($"left {underAttachments} file{(underAttachments == 1 ? "" : "s")} under attachments/, where a report's attachments are kept: name one explicitly to merge it");
        if (skipped > 0)
            error.WriteLine($"skipped {skipped} file{(skipped == 1 ? "" : "s")} Kronikol writes beside a report ({string.Join(", ", besideAReport)}) — name one explicitly to have it read");

        return result;
    }

    public static void PrintUsage(TextWriter w)
    {
        w.WriteLine("Usage: kronikol merge <inputs...> [-o <output.html>] [-t <title>] [--no-json] [--schema] [--ci-summary] [--publish-artifacts] [--history <ledger>]");
        w.WriteLine();
        w.WriteLine("  Combines several mergeable TestRunReport.json or .krkl files (produced with");
        w.WriteLine("  ReportConfigurationOptions.GenerateMergeableData = true) into one combined HTML report, and");
        w.WriteLine("  writes beside it what a run writes beside its report: the merged data file - readable with");
        w.WriteLine("  `kronikol query`, and usable as the baseline a later run diffs against - plus Failures.md and");
        w.WriteLine("  Failures.jsonl, CLAUDE.md and AGENTS.md, the data file's schema with --schema, and the labs page");
        w.WriteLine("  (<output>.labs.html) when --history read a ledger or a shard recorded a diagnostic. Ends with the pointer");
        w.WriteLine("  a run prints: where the files are, how big the data file is, what failed, and the command");
        w.WriteLine("  that explains it. A shard given twice - the same artifact in two folders, a previous merge's");
        w.WriteLine("  output left in the directory - is counted once.");
        w.WriteLine();
        w.WriteLine("Arguments:");
        w.WriteLine("  <inputs...>          Files, directories (searched recursively), or glob patterns.");
        w.WriteLine("                       A `baseline`, `runs` or `attachments` folder is skipped: last-green, the runs");
        w.WriteLine("                       before this one, and files a report attached, none of them a shard.");
        w.WriteLine("Options:");
        w.WriteLine("  -o, --output <path>  Output HTML path (default: TestRunReport.html). The data file takes the same");
        w.WriteLine("                       name with .json (.krkl, compressed, when a shard was or -o names a .krkl),");
        w.WriteLine("                       and the schema --schema writes takes it with .schema.json.");
        w.WriteLine("  -t, --title <text>   Report title (default: \"Test Run Report\").");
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
        w.WriteLine("      --history <path> Read the cross-run ledger (.kronikol/history.jsonl) and show what the last runs");
        w.WriteLine("                       said: the report's History tab, the History section, sparklines and verdicts");
        w.WriteLine("                       on the labs page beside it, and the history lines in Failures.md and the");
        w.WriteLine("                       pointer. Never writes to the ledger; `kronikol history record` folds the");
        w.WriteLine("                       shards' History.run.json fragments into it.");
        w.WriteLine("  -h, --help           Show this help.");
        w.WriteLine();
        w.WriteLine("Example:");
        w.WriteLine("  kronikol merge ./artifacts -o TestRunReport.html -t \"Nightly\"");
    }
}
