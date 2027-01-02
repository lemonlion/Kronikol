using Kronikol.ComponentDiagram;

namespace Kronikol.Reports.Merge;

/// <summary>
/// Everything a finished run writes beside its report, written beside a merged one.
/// </summary>
/// <remarks>
/// <para>A test run ends in a tail of outputs that are not the report: the failures digest, the
/// instruction files, the schema, the CI job summary, the console pointer, the artifact publish. A merge
/// rendered the HTML and the data file and stopped - so a sharded suite, the one shape of run that is
/// always on CI, had none of the things the rest of this library builds for CI. No <c>Failures.md</c> to
/// read first, no <c>CLAUDE.md</c> to load, no pointer in the job log saying where the merged report went
/// or how big its data file is.</para>
///
/// <para>This is a separate writer rather than the run's own tail extracted, on a measured obstacle: that
/// tail reads process-ambient state - the in-process request log, the memoised diagram cache, the
/// diagnostics scope - and a merged report has none of it. Sharing the path would regenerate a merged
/// report's diagrams from an empty log and lose the summed component counts. Everything here arrives as a
/// parameter, which is also what lets a test drive the CI branches without a CI.</para>
///
/// <para>Each output is written on its own, so one that fails, for whatever reason, costs one file and not the tail;
/// the run's own outputs are isolated the same way.</para>
///
/// <para>Then the rest of what a run writes: the specifications, whole here where each shard's describe a part of the
/// suite, and the component diagram's page (#153, plans/MERGE_AS_ONE_RUN_PLAN.md R3). They come after everything that says
/// how the run went, and never over a file the merge read or wrote.</para>
/// </remarks>
public static class MergedRunOutputs
{
    /// <summary>
    /// Writes the run outputs beside <paramref name="htmlPath"/>, then says where it all is. Returns the
    /// names of the files written, so a caller can tell a partial tail from a full one.
    /// </summary>
    /// <param name="report">The merged report.</param>
    /// <param name="htmlPath">Where the merged HTML was written. Every other file lands in its directory, and takes its base name wherever a name is derived from the report's.</param>
    /// <param name="dataFilePath">Where the merged data file was written, or null when it was not - in which case there is nothing for a schema to describe and nothing for <c>kronikol query</c> to open.</param>
    /// <param name="options">The switches a run honours for the same outputs: <see cref="ReportConfigurationOptions.GenerateFailuresDigest"/>, <see cref="ReportConfigurationOptions.WriteAgentInstructions"/>, <see cref="ReportConfigurationOptions.WriteQueryScript"/>, <see cref="ReportConfigurationOptions.GenerateTestRunReportSchema"/>, <see cref="ReportConfigurationOptions.GenerateServiceCard"/>, <see cref="ReportConfigurationOptions.WriteCiSummary"/>, <see cref="ReportConfigurationOptions.WriteCiDebugSection"/>, <see cref="ReportConfigurationOptions.GenerateSpecificationsReport"/>, <see cref="ReportConfigurationOptions.GenerateSpecificationsData"/>, <see cref="ReportConfigurationOptions.GenerateSpecificationsMarkdown"/>, <see cref="ReportConfigurationOptions.GenerateComponentDiagram"/>, <see cref="ReportConfigurationOptions.GenerateCtrfReport"/>, <see cref="ReportConfigurationOptions.PublishCiArtifacts"/> and <see cref="ReportConfigurationOptions.WriteRunSummaryToConsole"/>. The specifications are written as a run writes them: blank where a test failed or has no verdict, and not at all where the reports hold a part of a suite, which each suite's own number says, or <see cref="ReportConfigurationOptions.ExpectedTestCount"/> of the whole where the caller gives another. The CI summary's pictures come from the PlantUML server the merged reports' runs use, or from <see cref="ReportConfigurationOptions.PlantUmlServerBaseUrl"/> where it is not at its default; where the reports differ or do not say, there are none, and the summary says why.</param>
    /// <param name="output">Where the pointer and any CI workflow commands go: the merge's stdout, which a CI step owns in a way the library under a test runner never does.</param>
    /// <param name="error">Where an output that could not be written is reported.</param>
    /// <param name="getEnvironmentVariable">The environment the CI detection and the CI writers read; the process's own when null.</param>
    /// <param name="history">The merged run read against a cross-run ledger, when <c>merge --history</c> named one: the digest works through regressions first and carries a history line per failure, and the pointer says what changed.</param>
    public static IReadOnlyCollection<string> Write(MergeableReport report, string htmlPath, string? dataFilePath,
        ReportConfigurationOptions options, TextWriter output, TextWriter error, Func<string, string?>? getEnvironmentVariable = null,
        History.HistoryVerdicts? history = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlPath);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var getEnv = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var html = Path.GetFullPath(htmlPath);
        var directory = Path.GetDirectoryName(html) ?? Directory.GetCurrentDirectory();
        var baseName = Path.GetFileNameWithoutExtension(html);
        var written = new List<string>();

        void Attempt(string name, Action write)
        {
            try
            {
                write();
                written.Add(name);
            }
            // Any exception, as in a run: a step's text with a character XML cannot hold, or no memory left for a page, costs that file and not the pointer.
            catch (Exception exception)
            {
                error.WriteLine($"Could not write {name}: {RunEndOutput.BreakCommands(exception.Message)}");
            }
        }

        // Settled before anything is written, because the digest - written first - tells its reader about
        // query.cs: planned, not yet written, and never a query.cs somebody else put here.
        var queryScriptBlockedBy = options.WriteQueryScript && dataFilePath is not null ? QueryScriptGenerator.CompilingProject(directory) : null;
        var queryScriptPlanned = options.WriteQueryScript && dataFilePath is not null && queryScriptBlockedBy is null
                                 && !QueryScriptGenerator.IsForeign(directory);

        if (options.GenerateFailuresDigest)
        {
            // The step paths are carried, not derived: the derivation walks diagram markers the shards no
            // longer have, and without them every call in the digest was attributed to the scenario rather
            // than to the step that made it.
            var digest = new Lazy<FailuresDigest>(() => FailuresDigestGenerator.Generate(
                report.Features,
                report.Interactions.Length > 0 ? report.Interactions : null,
                baseName,
                report.KronikolVersion,
                queryScriptPlanned,
                report.Diagnostics,
                report.Suite,
                report.StepPaths,
                history: history,
                // Combined.json, after -o Combined.html: a folder lookup would not find it, so every command names it.
                dataFileName: RunSummaryConsoleWriter.QueryTargetFor(dataFilePath) is { } named ? Path.GetFileName(named) : null,
                serviceId: report.ServiceId));

            Attempt(ReportGenerator.FailuresDigestFileName,
                () => File.WriteAllText(Path.Combine(directory, ReportGenerator.FailuresDigestFileName), digest.Value.Markdown));
            Attempt(ReportGenerator.FailuresDigestJsonlFileName,
                () => File.WriteAllText(Path.Combine(directory, ReportGenerator.FailuresDigestJsonlFileName), digest.Value.Jsonl));
        }

        if (options.WriteAgentInstructions)
        {
            // Naming the data file this merge wrote, as a run's do: a .krkl is named, with the reason it is not opened.
            var block = AgentInstructionsBlock.Wrap(ReportGenerator.NamingTheDataFile(AgentInstructionsGenerator.Build(baseName),
                options with
                {
                    HtmlTestRunReportFileName = baseName,
                    TestRunReportDataFormat = DataFormat.Json,
                    CompressTestRunReport = dataFilePath?.EndsWith(".krkl", StringComparison.OrdinalIgnoreCase) == true,
                }));
            foreach (var name in new[] { AgentInstructionsGenerator.ClaudeFileName, AgentInstructionsGenerator.AgentsFileName })
                Attempt(name, () => WriteInstructionFile(Path.Combine(directory, name), block));
        }

        // The run's own rule: beside a data file, and never where a C# project would compile it. The engine it
        // names is the one this merge ran, so a merged report is queried by what wrote it.
        if (options.WriteQueryScript && dataFilePath is not null)
        {
            if (queryScriptBlockedBy is { } project)
                error.WriteLine("⚠ WARNING: " + QueryScriptGenerator.NotApplied(project));
            else
                Attempt(QueryScriptGenerator.FileName, () => QueryScriptGenerator.Write(directory, QueryScriptGenerator.Build(directory),
                    text => File.WriteAllText(Path.Combine(directory, QueryScriptGenerator.FileName), text)));
            if (queryScriptPlanned && QueryScriptGenerator.TakesSettings(directory))
                Attempt(QueryScriptGenerator.SettingsFileName, () => QueryScriptGenerator.WriteSettings(directory));
        }

        // The card of the merged data file, as `kronikol card` writes it from that file: one card for all the shards.
        if (options.GenerateServiceCard && dataFilePath is not null)
        {
            Attempt(ServiceCardWriter.FileName, () =>
            {
                using var index = Query.ReportScanner.Scan(dataFilePath);
                var (runId, runAt) = ServiceCard.RunBeside(index);
                File.WriteAllText(Path.Combine(directory, ServiceCardWriter.FileName), ServiceCard.Build(index, runId, runAt).Text);
            });
        }

        if (options.GenerateTestRunReportSchema && dataFilePath is not null)
        {
            var schemaName = $"{baseName}.schema.json";
            Attempt(schemaName, () =>
            {
                using var scope = ReportGenerator.ScopeReportsDirectory(directory);
                ReportGenerator.GenerateTestRunReportSchema(schemaName, DataFormat.Json);
            });
        }

        // Gathered from what THIS merge wrote, as the run's own pointer is: a file the previous merge left
        // behind exists, and naming it would hand the reader another run's bytes under this run's heading.
        var candidates = new List<string> { Path.GetFileName(html) };
        if (dataFilePath is not null)
            candidates.Add(Path.GetFileName(dataFilePath));
        if (written.Contains(ReportGenerator.FailuresDigestFileName))
            candidates.Add(ReportGenerator.FailuresDigestFileName);
        // Written by the render before this, by the same rule: after the report, so the pointer's first .html is the report.
        if (MergeableReportRenderer.LabsPageWritten(report, options, history))
            candidates.Add(Path.GetFileName(MergeableReportRenderer.LabsPagePath(html)));

        var summary = RunSummaryConsoleWriter.Summarise(
            report.Features,
            directory,
            candidates,
            agentInstructionsWritten: written.Contains(AgentInstructionsGenerator.ClaudeFileName),
            suite: report.Suite,
            queryTarget: RunSummaryConsoleWriter.QueryTargetFor(dataFilePath),
            history: history is not null && (history.HasAnything || report.Features.Any(f => (f.Scenarios ?? []).Any(s => s.Result == ExecutionResult.Failed)))
                ? "history: " + History.HistorySummary.Line(history)
                : null) with
        {
            QueryScriptWritten = written.Contains(QueryScriptGenerator.FileName)
        };

        var ci = CiEnvironmentDetector.Detect(getEnv);
        // The merge's stdout is the step's own, so what is written to it is heard.
        var said = RunEndOutput.To(output.WriteLine);
        var postsDebugSection = options.WriteCiDebugSection && !options.WriteCiSummary && summary.Failures.Count > 0 && ci != CiEnvironment.None;
        // A merge's artifact keeps the name it was given: it is the one report of the build a pipeline fetches by name.
        var handoff = ci == CiEnvironment.AzureDevOps
            ? AzureDevOpsHandoff.ForOne(getEnv, ["merged report"], section: options.WriteCiSummary || postsDebugSection,
                upload: options.PublishCiArtifacts ? options.CiArtifactName : null)
            : null;
        // Said on stderr rather than in the report, which is written by now, and never the merge's exit code: the merged
        // report is there.
        if (handoff?.NotApplied is { } notHandedOver)
            error.WriteLine("⚠ WARNING: " + RunEndOutput.BreakCommands(notHandedOver));
        // Who reads the CI text, and from where: as for a run, off the runner (plans/CI_SUMMARY_AUDIENCE_PLAN.md).
        var reader = CiReader.Detect(getEnv, options, handoff?.ArtifactName);

        // Handing something to the CI costs a line on stderr when it fails, like the files above, and is no file of the merge's.
        void HandOver(string what, Action hand)
        {
            try
            {
                hand();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                error.WriteLine($"Could not hand over {what}: {RunEndOutput.BreakCommands(exception.Message)}");
            }
        }

        if (options.WriteCiSummary)
        {
            // Which server draws a picture is where its diagram's bodies go: the runs' own, unless the caller names another. Options at
            // their default name none; a merge asked the default's server on their word (plans/MERGE_AS_ONE_RUN_PLAN.md 2.7).
            var plantUmlServer = options.PlantUmlServerBaseUrl != ReportConfigurationOptions.DefaultPlantUmlServerBaseUrl
                ? options.PlantUmlServerBaseUrl ?? ""
                : report.PlantUmlServer;
            var noPictures = plantUmlServer is null ? report.NoPlantUmlServerBecause ?? MergeableReportMerger.SaysNoPlantUmlServer() : null;
            if (noPictures is not null && report.Diagrams.Length > 0)
                error.WriteLine($"⚠ WARNING: CiSummary.md shows its diagrams as their source, without pictures: {noPictures}.");

            string? markdown = null;
            Attempt(ReportGenerator.CiSummaryFileName, () =>
            {
                // The merged report carries each scenario's diagram source whole, so the summary shows the
                // one form rather than a truncated preview beside a full one.
                markdown = CiSummaryGenerator.GenerateMarkdown(
                        report.Features, report.Diagrams, report.Diagrams, report.StartTime, report.EndTime,
                        options.MaxCiSummaryDiagrams, options.DiagramFormat, plantUmlServer ?? "", noPictures)
                    + RunSummaryConsoleWriter.BuildCiSummarySection(summary, reader);

                File.WriteAllText(Path.Combine(directory, ReportGenerator.CiSummaryFileName), markdown);
            });
            if (markdown is { } text)
                HandOver("the job summary", () => CiSummaryWriter.Write(text, ci, getEnv, File.AppendAllText, said.Command, handoff));
        }
        else if (postsDebugSection)
        {
            // A failing merge on CI says how to debug itself on both channels, exactly as a failing run
            // does: the job summary is what people read, and the log is what `gh run view --log` shows.
            var section = RunSummaryConsoleWriter.BuildCiSummarySection(summary, reader);
            said.Say(section);
            HandOver("the job summary", () => CiSummaryWriter.Write(section, ci, getEnv, File.AppendAllText, said.Command, handoff));
        }

        // The rest of what a run writes, each made from the whole of it: after everything that says how the run went, and before the upload that takes them.
        // Never over a file this merge read or wrote, by where each is, as a link to a folder is that folder: `-o Specifications.html` would end as an
        // empty report. Anything else of the name is replaced, as Failures.md is.
        var places = new FolderSweep.RealPaths();
        var read = report.ReadFrom.Select(places.OfFile).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wrote = written.Select(name => Path.Combine(directory, name)).Append(html).Append(MergeableReportRenderer.LabsPagePath(html));
        if (dataFilePath is not null)
            wrote = wrote.Append(Path.GetFullPath(dataFilePath));
        var ours = wrote.Select(places.OfFile).ToHashSet(StringComparer.OrdinalIgnoreCase);

        string PlaceOf(string name) => places.OfFile(Path.GetFullPath(Path.Combine(directory, name)));

        void AttemptBeside(string name, Action write)
        {
            var place = PlaceOf(name);
            if (ours.Contains(place) || read.Contains(place))
                error.WriteLine($"{name} was not written: this merge {(ours.Contains(place) ? "wrote" : "read")} a file of that name.");
            else
                Attempt(name, () =>
                {
                    ours.Add(place);
                    write();
                });
        }

        if (options.GenerateSpecificationsReport || options.GenerateSpecificationsData || options.GenerateSpecificationsMarkdown)
        {
            // A suite's name is a report's word, so it is said as text is, with nothing in it a CI would act on.
            if (Lacking(report, options) is { } lacking)
                said.Say($"Specifications not written: {lacking}.");
            else
                WriteSpecifications();
        }
        if (options.GenerateComponentDiagram)
        {
            // With the title a diagram has that was given none, where the reports agree on some of its options and on no title; drawn by the page, as a merge
            // has no renderer.
            var componentOptions = (options.ComponentDiagramOptions ?? new ComponentDiagramOptions()) with { };
            if (string.IsNullOrWhiteSpace(componentOptions.Title))
                componentOptions.Title = EmbeddedComponentDiagram.DefaultHeading;
            AttemptBeside($"{componentOptions.FileName}.html", () =>
            {
                using var scope = ReportGenerator.ScopeReportsDirectory(directory);
                ComponentDiagramReportGenerator.WriteComponentDiagramReport(MergeableReportRenderer.DrawnRelationships(report, options),
                    options with { ComponentDiagramOptions = componentOptions, PlantUmlRendering = PlantUmlRendering.BrowserJs },
                    MergeableReportRenderer.DrawnSuites(report, options));
            });
        }
        if (options.GenerateCtrfReport)
            AttemptBeside(CtrfReportGenerator.FileName, () => File.WriteAllText(Path.Combine(directory, CtrfReportGenerator.FileName),
                CtrfReportGenerator.Generate(report.Features, report.StartTime, report.EndTime, report.CiMetadata, report.KronikolVersion, report.Suite, history, report.ServiceId)));

        void WriteSpecifications()
        {
            // A result that is a default in a file that cannot say which it is leaves them blank as one that is marked does.
            var unmarked = report.HoldsUnmarkedDefaults
                ? "a report says that some of its results are defaults and no verdicts, and an older Kronikol wrote it and did not mark which"
                : null;
            // Said of the files that will be there: one whose name is taken is not blank.
            var files = ReportGenerator.SpecificationFiles(options).Where(name => PlaceOf(name) is var place && !ours.Contains(place) && !read.Contains(place)).ToList();
            if (ReportGenerator.SaysSpecificationsAreBlank(files, report.Features, unmarked) is { } blank)
                said.Say(blank);

            void Specification(string name, Action write) =>
                AttemptBeside(name, unmarked is null ? write : () => File.WriteAllText(Path.Combine(directory, name), string.Empty));

            if (options.GenerateSpecificationsReport)
                Specification($"{options.HtmlSpecificationsFileName}.html", () => MergeableReportRenderer.WriteSpecifications(report, options, directory));
            if (options.GenerateSpecificationsData)
            {
                var name = $"{options.YamlSpecificationsFileName}.{ReportGenerator.GetDataFormatExtension(options.SpecificationsDataFormat)}";
                Specification(name, () =>
                {
                    using var scope = ReportGenerator.ScopeReportsDirectory(directory);
                    ReportGenerator.GenerateSpecificationsData(report.Features, name, options.SpecificationsTitle, options.SpecificationsDataFormat, generateBlankOnFailedTests: true);
                });
            }
            // Never blank, in a run either: it is for whoever is looking into the failure.
            if (options.GenerateSpecificationsMarkdown)
                AttemptBeside($"{options.YamlSpecificationsFileName}.md", () => File.WriteAllText(Path.Combine(directory, $"{options.YamlSpecificationsFileName}.md"),
                    SpecificationsMarkdownGenerator.Generate(report.Features, options.SpecificationsTitle)));
        }

        if (options.PublishCiArtifacts)
        {
            // The files the merge carried beside the merged report, which it links.
            HandOver("the reports", () => CiArtifactPublisher.Publish(CiArtifactPublisher.ReportFiles(directory), ci, options.CiArtifactRetentionDays,
                getEnv, File.AppendAllText, said, handoff,
                CiArtifactPublisher.AttachmentFiles(directory, AttachmentLinks(report))));
        }

        // Last, so it is the final thing the merge says.
        if (options.WriteRunSummaryToConsole)
            RunSummaryConsoleWriter.Write(summary, ci, said.Say, said.Command, reader);

        return written;
    }

    /// <summary>
    /// What the merge holds too little of to describe, and why, or null: each suite that its reports have a part of, or the whole, where the caller
    /// says how many tests it has and the reports' own numbers do not come to that. And whatever number they give, as a retry can give that of the tests it
    /// was to run alone, a merge can know that a run it was given had tests that are in none of its reports (<see cref="MergeableReport.LacksTestsOf"/>).
    /// </summary>
    private static string? Lacking(MergeableReport report, ReportConfigurationOptions options)
    {
        const string why = ". A shard's report is missing, or its run held a part of the suite";
        if (options.ExpectedTestCount?.Invoke() is not { } asked || asked == report.TestsOfItsSuites)
            return report.Incomplete.Count > 0
                ? string.Join("; ", report.Incomplete.Select(suite => $"{(suite.Suite is null ? "the merged reports hold" : $"{suite.Suite}:")} {suite.Held} of {suite.Expected} tests")) + why
                : report.LacksTestsOf.Count > 0 ? "the merged reports lack tests that an earlier process of their run had" : null;

        var held = report.Features.Sum(f => f.Scenarios.Count(s => s is { NotATest: false, RanAgain: false }));
        return held < asked ? $"the merged reports hold {held} of {asked} tests{why}" : null;
    }

    /// <summary>
    /// The protocol the run uses for the same two files: the block is spliced into a file that already
    /// exists, and a file the protocol cannot read safely - a block opened and never closed, two blocks -
    /// is left exactly as it is and reported, because every repair for those is a guess and a wrong guess
    /// deletes text nobody can get back.
    /// </summary>
    private static void WriteInstructionFile(string path, string block)
    {
        if (!File.Exists(path))
        {
            File.WriteAllText(path, block + "\n");
            return;
        }

        var existing = File.ReadAllText(path);
        if (AgentInstructionsBlock.Merge(existing, block, out var problem) is { } merged)
        {
            File.WriteAllText(path, merged);
            return;
        }

        throw new InvalidOperationException($"left it alone - it {problem}");
    }

    /// <summary>
    /// The links of every attachment <see cref="MergeableReportRenderer.CarryAttachments"/> placed, in report order. One it
    /// could not place is left out: a path that could not be read (a NUL in it) keeps an <c>attachments/</c> prefix it was
    /// given, and reading it again for the upload threw.
    /// </summary>
    private static IEnumerable<string> AttachmentLinks(MergeableReport report)
    {
        var links = new List<string>();
        AttachmentPlacement.ForEachList(report.Features.SelectMany(f => f.Scenarios), attachments =>
        {
            links.AddRange(attachments.Where(a => a.Problem is null).Select(a => a.RelativePath));
            return attachments;
        });
        return links;
    }
}
