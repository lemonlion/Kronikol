# every option there is, against the plan's four lists. usage: classify.py <repo>
import re, subprocess, sys
sys.stdout.reconfigure(encoding="utf-8")
repo = sys.argv[1]
src = subprocess.run(["git", "-C", repo, "show", "HEAD:src/Kronikol/ReportConfigurationOptions.cs"], capture_output=True, encoding="utf-8").stdout
props = re.findall(r"^    public [^(\n]*?(\w+) \{ get; set; \}", src, re.M)
L = {
"carried": """TestRunReportTitle FixedNameForReceivingService SpecificationsTitle CustomCss CustomLogoHtml CustomFaviconBase64 HtmlSpecificationsCustomStyleSheet InternalFlowPopupCustomStyleSheet DependencyColors ComponentDiagramOptions GroupParameterizedTests MaxParameterColumns TitleizeParameterNames TitleWords SeparateBackgroundSteps CollapseRepeatedStepKeywords RenderCollapsedSubStepsOnExpand TestRunReportShowStepNumbers SpecificationsShowStepNumbers ShowNoInteractionsMarker TestRunReportToggleDefaults SpecificationsToggleDefaults NotePayloadFormat PayloadScrollLines InternalFlowHasDataBehavior FullSearchIndex LazyLoadDiagramImages BrowserRenderWorkers BrowserRenderCacheMegabytes BrowserFragmentMaxHeight ShowScenarioHistory ShowReportDiagnosticsSection GenerateSpecificationsMarkdown SpecificationsDataFormat GenerateCtrfReport ExpectedTestCount PlantUmlServerBaseUrl MaxCiSummaryDiagrams""",
"the merge's alone": """GenerateSpecificationsReport GenerateSpecificationsData GenerateComponentDiagram GenerateLabsReport GenerateFailuresDigest WriteAgentInstructions WriteQueryScript GenerateServiceCard EmbedHistoryInReport ShowHistorySection HtmlSpecificationsFileName YamlSpecificationsFileName""",
"in the data already": """RequestResponsePostProcessor RequestResponseMidProcessor ExcludedHeaders SeparateSetup HighlightSetup SetupHighlightColor FocusEmphasis FocusDeEmphasis PlantUmlTheme SequenceDiagramArrowColors SequenceDiagramParticipantColors CollapseConsecutiveIdenticalCalls CollapseThreshold MaxArrowsPerDiagram ServiceTypeOverrides GraphQlBodyFormat DiagramNoteWrapWidth InternalFlowTracking InternalFlowSpanGranularity InternalFlowActivitySources InternalFlowDiagramStyle InternalFlowNoDataBehavior InternalFlowShowFlameChart InternalFlowFlameChartPosition WholeTestFlowVisualization CapitaliseStepText CapitaliseTitles SuiteName ServiceId Parties PartiesFilePath HistoryShapeTemplates CompressTestRunReport CompressTestRunReportPayloads TestRunReportFullStepDetail""",
"the run's or the job's own": """ReportsFolderPath HtmlTestRunReportFileName GenerateTestRunReport GenerateTestRunReportData GenerateTestRunReportSchema GenerateMergeableData TestRunReportDataFormat WriteRunSummaryToConsole WriteCiSummary WriteCiDebugSection PublishCiArtifacts CiArtifactName CiArtifactRetentionDays ActivitySourceDiscovery DiagnosticMode KeepRuns HistoryFilePath HistoryRunId HistoryWindow HistoryMinRuns HistoryDurations HistoryShapes HistoryErrorKeys HistoryFlakyRate HistorySlowerBy HistorySlowerMinMs HistoryAlternatingRuns HistoryCountRuns HistoryDegradedBy HistoryPartialThreshold HistoryPartialRun HistoryReordered HistoryBranch HistoryCompareBranch GenerateHistoryFragment WriteHistoryLedger""",
"a renderer the merge does not have": """DiagramFormat PlantUmlRendering PlantUmlImageFormat LocalDiagramRenderer LocalDiagramImageDirectory InlineSvgRendering""",
"read by nothing": """InternalFlowDisplay InternalFlowTrigger InternalFlowContentStrategy InternalFlowFragmentsFolderName InlineBackgroundSteps""",
}
seen = {}
for k, v in L.items():
    for n in v.split():
        if n in seen: print("TWICE", n)
        seen[n] = k
print("options:", len(props))
for k, v in L.items(): print(f"  {len(v.split()):3} {k}")
print("not listed:", [p for p in props if p not in seen])
print("listed but no such option:", [n for n in seen if n not in props])
