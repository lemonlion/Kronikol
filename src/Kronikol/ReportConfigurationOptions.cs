using Kronikol.ComponentDiagram;
using Kronikol.Reports;

namespace Kronikol;

/// <summary>
/// Configuration options for generating test reports with sequence diagrams.
/// </summary>
public record ReportConfigurationOptions
{
    /// <summary>Options for C4-style component diagram generation. <c>null</c> uses defaults.</summary>
    public ComponentDiagramOptions? ComponentDiagramOptions { get; set; }

    /// <summary>Base URL of the PlantUML server used for diagram rendering. Default: <c>"https://plantuml.com/plantuml"</c>.
    /// The CI summary's pictures come from it whatever the renderer (<see cref="WriteCiSummary"/>), each at an address that holds
    /// its diagram's source, captured bodies included, and a mergeable file records it, so that the summary of a merge asks the
    /// same server. Empty, the summary names no picture and shows each diagram's source alone.</summary>
    public string PlantUmlServerBaseUrl { get; set; } = DefaultPlantUmlServerBaseUrl;

    internal const string DefaultPlantUmlServerBaseUrl = "https://plantuml.com/plantuml";

    /// <summary>
    /// Optional post-processor applied to each request and response note after all other processing. It is given the
    /// note as PlantUML source, header lines included, with Kronikol's markup and escapes in place: a header value is
    /// cut onto several lines, and a character PlantUML would act on is written as its code point, <c>&lt;U+hhhh&gt;</c>.
    /// What it returns is drawn as written.
    /// </summary>
    public Func<string, string>? RequestResponsePostProcessor { get; set; }

    /// <summary>
    /// Optional mid-processor applied to each request and response body once it is laid out (JSON pretty-printed, a form
    /// body split into its fields one per line, anything else as captured) and before Kronikol escapes it for PlantUML.
    /// It is given the body as captured, and never the header lines. What it returns is escaped like the payload, so markup in it is drawn as
    /// text; <see cref="RequestResponsePostProcessor"/> is the place for markup.
    /// </summary>
    public Func<string, string>? RequestResponseMidProcessor { get; set; }

    /// <summary>Title displayed at the top of the test run report. When set, overrides the default title derived from <see cref="ComponentDiagram.ComponentDiagramOptions.Title"/> or <see cref="FixedNameForReceivingService"/>. Default: <c>null</c> (auto-derived).</summary>
    public string? TestRunReportTitle { get; set; }

    /// <summary>
    /// The suite this run belongs to. It scopes every <c>stableId</c>, so it is what stops two projects
    /// that both have a <c>Cake</c> feature with an <c>Order a cake</c> scenario from minting the same id
    /// and colliding when their reports are combined — by <c>kronikol merge</c>, by an ingest folding two
    /// runners, or by a cross-run ledger, which keeps one history for each suite. A merged report of several
    /// suites says whose each feature is, and reads each suite against its own runs.
    ///
    /// <para>Default: <c>null</c>, which means Kronikol resolves it from the test assembly that produced
    /// the run, whichever runner started it and whatever it references (see <see cref="Reports.RunSuite"/>).
    /// An empty or blank value is read as not set. Set it explicitly when the assembly name is not the
    /// identity you want carried across runs — for example when an assembly is renamed and existing ids must
    /// survive, when two projects of one repository build assemblies of one name, or when one assembly is
    /// sharded into several jobs that should stay distinguishable. A merge keeps such jobs apart too: a
    /// feature split over two of them is two features there. Where no suite is set or found the run says so
    /// in its diagnostics.
    /// </para>
    ///
    /// <para>Set it in each project's own options. A constant in a class that several projects share makes
    /// them one suite, and their tests of one name one test.</para>
    ///
    /// <para>Changing this value re-keys every scenario in the run: deep links of the form
    /// <c>#sid-&lt;id&gt;</c>, any stored baseline and the suite's history are keyed on it.</para>
    /// </summary>
    public string? SuiteName { get; set; }

    /// <summary>Whether a run with no suite is as it should be: an ingest's, which no test assembly produced.</summary>
    internal bool SuiteMayBeMissing { get; set; }

    /// <summary>
    /// The id of the service the tests are about, such as its catalogue name (<c>breakfast-provider</c>), so a reader
    /// can join this run's report with other services' (#190). The subject's row in the report's parties table takes it,
    /// whether that row was declared, observed or inferred, and it goes on the history ledger's run line,
    /// <c>Run.json</c>, <c>Failures.jsonl</c>'s header and the CTRF document's <c>environment.appName</c>.
    ///
    /// <para>Default: <c>null</c>. Setting it, or <see cref="Parties"/>, or a parties file, writes <c>serviceId</c> and
    /// <c>parties</c> into the data file, and lays out the run's sequence diagrams by the table: each test's parties, then
    /// the parties under test, then the rest (#228). A run that declares nothing keeps its bytes.</para>
    /// </summary>
    public string? ServiceId { get; set; }

    /// <summary>
    /// What this run declares about its parties (#190): for each participant by name, its id, its kind
    /// (<see cref="Kronikol.Parties.PartyKind"/>: the test, the service under test, real, or a test double) and a note,
    /// each member optional. A declaration here beats the parties file's, field by field, which beats what Kronikol
    /// observed or inferred. Names match the calls exactly; a near miss and a name no call carries are diagnostics.
    /// <code>options.Parties.Add(new("Cow Service") { Kind = PartyKind.Double, Note = "WireMock stub" });</code>
    /// </summary>
    public IList<Kronikol.Parties.PartyDescriptor> Parties { get; set; } = [];

    /// <summary>
    /// The parties file: the parties a repository's suites share, as JSON
    /// (<c>{ "partiesFormatVersion": 1, "parties": [ { "name", "id", "kind", "note" } ] }</c>). When null, it is
    /// <c>KRONIKOL_PARTIES</c>, then <c>.kronikol/parties.json</c> at the repository above the run if it exists. A
    /// relative path is taken against that repository. A file that cannot be used is a diagnostic, never a failed run.
    /// </summary>
    public string? PartiesFilePath { get; set; }

    /// <summary>Title displayed at the top of the specifications report. Default: <c>"Service Specifications"</c>.</summary>
    public string SpecificationsTitle { get; set; } = "Service Specifications";

    /// <summary>File name (without extension) for the HTML specifications report. Default: <c>"Specifications"</c>.</summary>
    public string HtmlSpecificationsFileName { get; set; } = "Specifications";

    /// <summary>File name (without extension) for the HTML test run report. Default: <c>"TestRunReport"</c>.</summary>
    public string HtmlTestRunReportFileName { get; set; } = "TestRunReport";

    /// <summary>Custom CSS stylesheet for the HTML specifications report, appended after the built-in stylesheets (so its
    /// rules win over theirs at equal specificity) and before <see cref="InternalFlowPopupCustomStyleSheet"/> and
    /// <see cref="CustomCss"/>. Default: <see cref="Stylesheets.VioletThemeStyleSheet"/>, the violet theme, which sets the
    /// report's colour tokens for the light and the dark theme; <c>null</c> leaves the report in the built-in blue.</summary>
    public string? HtmlSpecificationsCustomStyleSheet { get; set; } = Stylesheets.VioletThemeStyleSheet;

    /// <summary>File name (without extension) for the YAML specifications data file. Default: <c>"Specifications"</c>.</summary>
    public string YamlSpecificationsFileName { get; set; } = "Specifications";

    /// <summary>
    /// Folder where reports are written. A relative path is resolved against the test output directory
    /// (<c>AppDomain.CurrentDomain.BaseDirectory</c>); an absolute path is used as-is. Honoured by every
    /// file the standard pipeline emits (HTML, data, schema, component diagram, CI summary, diagnostic
    /// report, copied attachments). Default: <c>"Reports"</c>.
    /// </summary>
    public string ReportsFolderPath { get; set; } = "Reports";

    /// <summary>HTTP headers to exclude from diagram annotations. Default: empty.</summary>
    public string[] ExcludedHeaders { get; set; } = [];

    /// <summary>
    /// When <c>true</c>, a sequence diagram draws the calls a test made before its Setup/Action boundary inside a
    /// <c>Setup</c> partition. In a BDD scenario the boundary is the first When or Then step, but where that is a Then with no
    /// Given before it there is none. On a suite of step attributes it is the first <c>[WhenStep]</c> after a <c>[GivenStep]</c>, if
    /// no <c>[WhenStep]</c> or <c>[ThenStep]</c> came earlier. <c>StartAction()</c> sets it by hand. For a framework that starts no
    /// steps it is the one its client logs before its first request after a request made in a Given step, and
    /// <c>kronikol ingest --separate-setup</c> places it from the test's steps or its calls' phases; neither places one after an
    /// act it has seen. A test with no boundary, or no call drawn before it, draws no partition. Default: <c>false</c>.
    /// </summary>
    public bool SeparateSetup { get; set; }

    /// <summary>When <c>true</c>, the <see cref="SeparateSetup"/> partition is drawn with <see cref="SetupHighlightColor"/> behind it. Default: <c>true</c>.</summary>
    public bool HighlightSetup { get; set; } = true;

    /// <summary>Background color for the setup partition when <see cref="HighlightSetup"/> is <c>true</c>. Default: <c>"#F6F6F6"</c>.</summary>
    public string SetupHighlightColor { get; set; } = "#F6F6F6";

    /// <summary>When <c>true</c>, diagram images use lazy loading for better page performance. Default: <c>true</c>.</summary>
    public bool LazyLoadDiagramImages { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, HTML reports embed a compact full-text search index over everything the
    /// report contains — note payloads, diagram message text, SQL, flame-chart span names and
    /// parameterized example values — so the report search box can find text the plain
    /// per-scenario search data does not cover. Adds roughly 0.25-1&#160;MB to large reports
    /// (measured ~1&#160;MB at a 147&#160;MB corpus). Default: <c>true</c>.
    /// </summary>
    public bool FullSearchIndex { get; set; } = true;

    /// <summary>Visual emphasis style applied to the focused participant in a sequence diagram. Default: <see cref="FocusEmphasis.Bold"/>.</summary>
    public FocusEmphasis FocusEmphasis { get; set; } = FocusEmphasis.Bold;

    /// <summary>Visual de-emphasis style applied to non-focused participants. Default: <see cref="FocusDeEmphasis.LightGray"/>.</summary>
    public FocusDeEmphasis FocusDeEmphasis { get; set; } = FocusDeEmphasis.LightGray;

    /// <summary>
    /// PlantUML theme name (e.g. <c>"cerulean"</c>) written as <c>!theme &lt;name&gt;</c> into every diagram
    /// source, so it is in the report's JSON and mergeable output too. Applied by the engine under
    /// <see cref="PlantUmlRendering.Server"/> and <see cref="PlantUmlRendering.Local"/>, unvalidated against
    /// Kronikol's notes and page. <b>No effect under <see cref="PlantUmlRendering.BrowserJs"/> (the default) and
    /// <see cref="PlantUmlRendering.NodeJs"/></b>: those renderers load the engine without its theme bundle, the
    /// diagrams are drawn unthemed, and the run records a <see cref="Reports.DiagnosticKind.OptionNotApplied"/>
    /// entry saying so. <c>null</c> (the default) writes no directive.
    /// </summary>
    public string? PlantUmlTheme { get; set; }

    /// <summary>Image format for PlantUML diagrams. Default: <see cref="PlantUmlImageFormat.Png"/>.</summary>
    public PlantUmlImageFormat PlantUmlImageFormat { get; set; } = PlantUmlImageFormat.Png;

    /// <summary>Optional callback for rendering PlantUML diagrams locally (e.g. via IKVM) instead of using a remote server.</summary>
    public Func<string, PlantUmlImageFormat, byte[]>? LocalDiagramRenderer { get; set; }

    /// <summary>Directory path for caching locally-rendered diagram images. <c>null</c> disables caching.</summary>
    public string? LocalDiagramImageDirectory { get; set; }

    /// <summary>Diagram notation format. Default: <see cref="DiagramFormat.PlantUml"/>.</summary>
    public DiagramFormat DiagramFormat { get; set; } = DiagramFormat.PlantUml;

    /// <summary>How PlantUML diagrams are rendered in the browser. Default: <see cref="PlantUmlRendering.BrowserJs"/>.</summary>
    public PlantUmlRendering PlantUmlRendering { get; set; } = PlantUmlRendering.BrowserJs;

    /// <summary>When <c>true</c>, SVG diagrams are inlined directly in the HTML instead of using <c>&lt;img&gt;</c> tags.</summary>
    public bool InlineSvgRendering { get; set; }

    /// <summary>
    /// <c>BrowserJs</c> only. Number of Web Workers the report page renders diagrams on, so the PlantUML
    /// engine (7 MB of JavaScript) never runs on the main thread: the page is interactive immediately,
    /// diagrams render in parallel and note/assertion/step toggles never freeze the page. The page caps
    /// this at the viewer's <c>navigator.hardwareConcurrency</c>. <c>0</c> renders on the main thread — the
    /// pre-3.0.45 behaviour (also what the page falls back to on its own when Workers, <c>fetch</c> or
    /// <c>OffscreenCanvas</c> are unavailable, or the engine cannot be fetched — e.g. offline with a
    /// cold cache). Default: <c>4</c>. See the wiki page <em>PlantUML Browser Rendering</em>.
    /// </summary>
    public int BrowserRenderWorkers { get; set; } = Constants.TrackingDefaults.BrowserRenderWorkers;

    /// <summary>
    /// <c>BrowserJs</c> only. Byte bound (in megabytes) of the page's rendered-SVG cache, keyed by fragment
    /// source. Every successful render fills it, so a toggle that re-splits a big diagram is a series of
    /// cache hits rather than re-renders; the toggle paths also pre-render their new fragments in parallel.
    /// Oldest entries are evicted first. <c>0</c> disables the cache. Default: <c>64</c>.
    /// </summary>
    public int BrowserRenderCacheMegabytes { get; set; } = Constants.TrackingDefaults.BrowserRenderCacheMegabytes;

    /// <summary>
    /// <c>BrowserJs</c> only. Estimated rendered height (px; 45 per arrow, 18 per note line) at which the
    /// browser splits one diagram into fragments rendered separately. On the current engine the default is the
    /// fastest height measured: at 4,000 a note-heavy report took 56 to 66% longer to render and 41 to 77% longer
    /// to re-render on a note toggle, with three times the fragment seams (plans/ENGINE_PIN_PLAN.md §10.2; the
    /// 1.2026.6 engine measured smaller fragments faster). Default: <c>12000</c>.
    /// </summary>
    public int BrowserFragmentMaxHeight { get; set; } = Constants.TrackingDefaults.BrowserFragmentMaxHeight;

    /// <summary>
    /// <c>BrowserJs</c> only. The most body lines a payload note draws before it scrolls (5.4.0). A request, response or
    /// message body that would draw more lines is drawn this many lines tall (fewer when its lines are so long that this
    /// many would pass the 15,000 characters at which the page cuts a note across diagrams), with a <c>...</c> line under
    /// them, and a scroll box over its body holds the whole of it, so a long payload stays in its diagram instead of being
    /// cut across several. The payload's headers stay drawn above the box. It caps an expanded payload, and one cut to a
    /// Payload length above this value; a copied picture draws the lines the note draws, and the box's text is the payload's.
    /// <para>
    /// <c>0</c> never caps: a payload is drawn in full, and one longer than 15,000 characters is cut into pieces, each in a
    /// diagram of its own, as through 5.3. Otherwise <c>10</c> to <c>1000</c>; any other value fails report generation,
    /// whatever draws the diagrams. The <c>Server</c>, <c>Local</c> and <c>NodeJs</c> renderers and the CI summary run none
    /// of the page's scripts and never cap a payload: they draw each as through 5.3. Default: <c>40</c>.
    /// </para>
    /// </summary>
    public int PayloadScrollLines { get; set; } = Constants.TrackingDefaults.PayloadScrollLines;

    /// <summary>When <c>true</c>, internal flow tracking data (OpenTelemetry spans) is included in reports. Default: <c>true</c>.</summary>
    public bool InternalFlowTracking { get; set; } = true;

    /// <summary>How internal flow diagrams are displayed. Default: <see cref="InternalFlowDisplay.Popup"/>. Not implemented: no report
    /// reads it, and every report shows the flow in a popup.</summary>
    public InternalFlowDisplay InternalFlowDisplay { get; set; } = InternalFlowDisplay.Popup;

    /// <summary>User interaction that opens an internal flow diagram. Default: <see cref="InternalFlowTrigger.Click"/>. Not implemented:
    /// no report reads it, and every report opens the popup on a click.</summary>
    public InternalFlowTrigger InternalFlowTrigger { get; set; } = InternalFlowTrigger.Click;

    /// <summary>Diagram style for internal flow visualisation. Default: <see cref="InternalFlowDiagramStyle.ActivityDiagram"/>.</summary>
    public InternalFlowDiagramStyle InternalFlowDiagramStyle { get; set; } = InternalFlowDiagramStyle.ActivityDiagram;

    /// <summary>Granularity of spans included in internal flow diagrams. Default: <see cref="InternalFlowSpanGranularity.AutoInstrumentation"/>.</summary>
    public InternalFlowSpanGranularity InternalFlowSpanGranularity { get; set; } = InternalFlowSpanGranularity.AutoInstrumentation;

    /// <summary>
    /// The activity source names whose spans internal flow draws, read only when <see cref="InternalFlowSpanGranularity"/>
    /// is <see cref="Kronikol.InternalFlowSpanGranularity.Manual"/>. <c>null</c> or empty includes all sources. It
    /// filters what a report draws, not what is captured: the listener hears every source.
    /// </summary>
    public string[]? InternalFlowActivitySources { get; set; }

    /// <summary>Behaviour when no internal flow data is available for a step. Default: <see cref="InternalFlowNoDataBehavior.HideLink"/>.</summary>
    public InternalFlowNoDataBehavior InternalFlowNoDataBehavior { get; set; } = InternalFlowNoDataBehavior.HideLink;

    /// <summary>Behaviour when internal flow data is available for a step. Default: <see cref="InternalFlowHasDataBehavior.ShowLinkOnHover"/>.</summary>
    public InternalFlowHasDataBehavior InternalFlowHasDataBehavior { get; set; } = InternalFlowHasDataBehavior.ShowLinkOnHover;

    /// <summary>When <c>true</c>, flame chart visualisation is included in internal flow popups. Default: <c>true</c>.</summary>
    public bool InternalFlowShowFlameChart { get; set; } = true;

    /// <summary>Position of the flame chart relative to the activity diagram. Default: <see cref="InternalFlowFlameChartPosition.BehindWithToggle"/>.</summary>
    public InternalFlowFlameChartPosition InternalFlowFlameChartPosition { get; set; } = InternalFlowFlameChartPosition.BehindWithToggle;

    /// <summary>Strategy for including internal flow HTML content. Default: <see cref="InternalFlowContentStrategy.Embedded"/>. Not
    /// implemented: no report reads it, and every report embeds the data, gzipped, in one element.</summary>
    public InternalFlowContentStrategy InternalFlowContentStrategy { get; set; } = InternalFlowContentStrategy.Embedded;

    /// <summary>Folder name for external internal flow fragment files. Default: <c>"spans"</c>. Not implemented: no report writes
    /// fragment files (see <see cref="InternalFlowContentStrategy"/>).</summary>
    public string InternalFlowFragmentsFolderName { get; set; } = "spans";

    /// <summary>Custom CSS stylesheet for the internal flow popups and controls, applied to both HTML reports when
    /// <see cref="InternalFlowTracking"/> is on: after the built-in stylesheets and
    /// <see cref="HtmlSpecificationsCustomStyleSheet"/>, before <see cref="CustomCss"/>.</summary>
    public string? InternalFlowPopupCustomStyleSheet { get; set; }

    /// <summary>Controls whole-test flow visualization mode. Default: <see cref="WholeTestFlowVisualization.Both"/>.</summary>
    public WholeTestFlowVisualization WholeTestFlowVisualization { get; set; } = WholeTestFlowVisualization.Both;

    /// <summary>When <c>true</c>, a C4-style component diagram is generated alongside reports. Default: <c>true</c>.</summary>
    public bool GenerateComponentDiagram { get; set; } = true;

    /// <summary>When <c>true</c>, the HTML specifications report is generated. Default: <c>true</c>.</summary>
    public bool GenerateSpecificationsReport { get; set; } = true;

    /// <summary>When <c>true</c>, the HTML test run report is generated. Default: <c>true</c>.</summary>
    public bool GenerateTestRunReport { get; set; } = true;

    /// <summary>When <c>true</c>, the specifications data file (YAML/JSON/XML) is generated. Default: <c>true</c>.</summary>
    public bool GenerateSpecificationsData { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, the test run report data file (JSON/XML/YAML, or <c>TestRunReport.krkl</c> with
    /// <see cref="CompressTestRunReport"/>) is generated. Default: <c>true</c>.
    /// </summary>
    public bool GenerateTestRunReportData { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, the data file's schema is written beside it: <c>TestRunReport.schema.json</c> for a JSON or
    /// compressed data file, <c>TestRunReport.schema.xsd</c> for XML. Nothing in Kronikol reads it; it is there for a consumer who validates
    /// the data file, or the JSON <c>kronikol decode</c> writes from a <c>TestRunReport.krkl</c>. Default: <c>false</c> from
    /// 5.0.0; <c>true</c> in 4.x.
    /// </summary>
    public bool GenerateTestRunReportSchema { get; set; }

    /// <summary>
    /// When <c>true</c>, the test run report data file (JSON) is enriched with everything required to
    /// reconstruct a full HTML report later: component relationships, precomputed internal-flow segment
    /// data, precomputed whole-test-flow fragments, and CI metadata. This enables several such files
    /// (e.g. from parallel CI runners) to be merged into a single combined <c>TestRunReport.html</c>
    /// via <c>kronikol merge</c>. The enriched file is larger than the standard report. Default: <c>false</c>.
    /// Only honoured when <see cref="GenerateTestRunReportData"/> is also <c>true</c> and the format is JSON. With
    /// <see cref="CompressTestRunReport"/> the enriched file is <c>TestRunReport.krkl</c>, which <c>kronikol merge</c> reads
    /// as it reads the JSON.
    /// </summary>
    public bool GenerateMergeableData { get; set; }

    /// <summary>
    /// When <c>true</c>, a large payload in <c>TestRunReport.json</c>, a captured body or a diagram's PlantUML
    /// source of 8,192 characters or more (512 through 4.0.1), is written compressed in its place:
    /// <c>{"$h": "b:…", "$n": length, "$z": "…"}</c>, where <c>$z</c> is the base64 of the gzip of the text's
    /// UTF-8, <c>$h</c> its <c>b:</c> address in eight digits and <c>$n</c> its length. A payload that would not get smaller stays
    /// text, and a file holding a compressed payload declares <c>formatVersion</c> 2, which a
    /// <c>kronikol</c> older than 3.35.0 refuses rather than half-reads. The file stays JSON, and
    /// <c>kronikol query</c>, <c>kronikol merge</c> and the <c>query.py</c> of this release read it as they read an
    /// uncompressed one (#85). Default: <c>true</c> from 4.0.0; <c>false</c> through 3.x. Only honoured when the
    /// format is JSON and <see cref="CompressTestRunReport"/> is <c>false</c>: <c>TestRunReport.krkl</c>, the default from
    /// 5.0.0, holds every payload as text inside a file compressed whole, which comes out smaller than payloads compressed
    /// one by one. Obsolete from 5.0.0 for that reason, and removed in v6.
    /// </summary>
    [Obsolete("TestRunReport.krkl, the default data file from 5.0.0, holds every payload as text inside a file compressed whole, so this reaches only the TestRunReport.json a run writes with CompressTestRunReport = false. It will be removed in v6.")]
    public bool CompressTestRunReportPayloads { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, every step in the test run report data file carries its full detail: parameters
    /// (inline values, data tables, tree values), text segments, doc string, comments and bypass reason.
    /// This is what makes a parameterised failure legible from the data file alone — without it the inputs
    /// that produced the failure are only in the HTML. In <c>TestRunReport.krkl</c> (<see cref="CompressTestRunReport"/>),
    /// written compact, a step costs a few hundred bytes before compression however deep it is. The indented
    /// <c>TestRunReport.json</c> indents every line of a sub-step four spaces further at each level, so there a suite of
    /// deeply nested composite steps can spend more of the file on steps than on payloads: a LightBDD step 20 levels
    /// down takes about 5 KB. Turn this off only if the file size genuinely matters. Default: <c>true</c>.
    ///
    /// <para><b>JSON only.</b> The XML and YAML writers emit the reduced step shape whatever this is set
    /// to — they were never handed the flag — so on those formats a step carries keyword, text, status,
    /// duration, failure message, source location, sub-steps and attachments, and nothing else. Setting
    /// this to <c>false</c> to shrink an XML or YAML file therefore changes nothing. Closing that gap
    /// means porting the parameter, tree and text-segment shapes to both writers and to the XSD; it is
    /// tracked as its own item rather than implied by this flag.</para>
    /// </summary>
    public bool TestRunReportFullStepDetail { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, the run prints one closing block naming the reports directory, the size of the
    /// data file, the failing scenarios and the <c>kronikol query failures</c> command that explains them.
    /// Paths, counts, stableIds and scenario names only — never a message, a URI or a body, because CI logs
    /// are read far more widely than artifacts. On GitHub Actions a matching <c>::notice</c> annotation
    /// follows it. Default: <c>true</c>.
    /// </summary>
    /// <remarks>
    /// On Azure DevOps and GitHub Actions the block is in the output of <c>dotnet test</c>: under VSTest a logger in this
    /// package prints it. The MSBuild property <c>KronikolTestLogger</c> says where that is registered: unset, on a CI only;
    /// <c>true</c>, on every machine; <c>false</c>, nowhere. Without it the console is a best-effort channel: the runner holds the
    /// test process's output, and what it shows of a run's last lines differs. Measured on the .NET 10 SDK at its default
    /// verbosity (2026-12-28): under VSTest, a failing MSTest run's are shown, and nothing of xUnit v2, xUnit v3 or
    /// NUnit 4; on Microsoft.Testing.Platform (TUnit), a failing run's are shown and a passing one's are not, or neither where
    /// MSBuild starts it (<c>TestingPlatformDotnetTestSupport</c>). On CI a test program run by itself (<c>dotnet run</c>)
    /// shows them always, as <c>kronikol merge</c> and <c>kronikol ingest</c> do.
    /// The channels that always work are the files — see
    /// <see cref="GenerateFailuresDigest"/> and <see cref="WriteAgentInstructions"/> — and, on GitHub Actions,
    /// the job summary, which is a file the runner reads. Azure DevOps takes its summary and its artifact as logging
    /// commands on stdout, so they arrive where these lines do.
    /// </remarks>
    public bool WriteRunSummaryToConsole { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, writes <c>Failures.md</c> and <c>Failures.jsonl</c> next to the report: every
    /// failure in context — error, parsed expected/actual, the failing step and its source location, the
    /// calls made inside it, attachments, and the query address of each — grouped by the first line of the error so that
    /// twenty scenarios stopped by one cause are worked through once rather than twenty times. Written on a green run too (as <c>No failures</c>,
    /// meaning nothing failed in the newest run: when the run it replaced had failures, the line under the heading says so and where that
    /// run is kept, see <see cref="KeepRuns"/>), so its absence always means the run did not finish. Never contains a payload, a header or a diagram.
    /// Default: <c>true</c>.
    /// </summary>
    public bool GenerateFailuresDigest { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, writes byte-identical <c>CLAUDE.md</c> and <c>AGENTS.md</c> files into the reports
    /// directory telling an AI agent to read <c>Failures.md</c> and use <c>kronikol query</c> rather than
    /// open the report. Static text — no scenario names, no captured content — because an instruction file
    /// carrying attacker-influenceable text is a prompt-injection channel. Default: <c>true</c>.
    /// </summary>
    public bool WriteAgentInstructions { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, writes <c>query.cs</c> into the reports directory beside a JSON data file, or its compressed
    /// <c>TestRunReport.krkl</c>:
    /// <c>kronikol query</c> for a machine where the tool is not installed and cannot be, such as an AI
    /// agent's session that may not install tools or reach the NuGet feed. From the reports directory,
    /// <c>dotnet run --file query.cs -- summary .</c> prints what <c>kronikol query summary .</c> prints,
    /// because it runs the same engine: the <c>Kronikol</c> that wrote the report, loaded from the test
    /// run's output or from the NuGet cache. It restores and downloads nothing, and needs the .NET 10 SDK.
    /// It is never written into a folder a C# project would compile (below one holding a <c>.csproj</c>,
    /// outside that project's <c>bin</c>, its <c>obj</c> and any folder whose name starts with a dot, which no
    /// project compiles by default); there the run records a
    /// <see cref="Reports.DiagnosticKind.OptionNotApplied"/> instead. A <c>query.cs</c> that Kronikol did not
    /// write is left as it is. With it goes a <c>Directory.Build.props</c> that keeps the build settings of the
    /// repository the folder lies in out of <c>query.cs</c>, and of nothing else that is built there. It is never written
    /// over one that is there, nor into a folder that holds a repository's build files or its <c>.git</c>, where
    /// <c>query.cs</c> has only its own settings. Default: <c>true</c>.
    /// </summary>
    public bool WriteQueryScript { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, writes <c>ctrf-report.json</c> next to the report: the run in the Common Test
    /// Report Format, for the CI tooling that already speaks it — annotation actions, PR comment bots,
    /// flaky-test dashboards. One test per scenario with its status, duration, failure message and trace,
    /// plus the <c>sN</c> address that leads back into <c>kronikol query</c>. It carries failure messages
    /// verbatim and is swept up by <see cref="PublishCiArtifacts"/> like every other <c>.json</c> in the
    /// folder. Off by default: it is written for a consumer, and a run with no such consumer should not
    /// pay for it. Default: <c>false</c>.
    /// </summary>
    public bool GenerateCtrfReport { get; set; }

    /// <summary>
    /// When <c>true</c>, writes <c>service.json</c> next to the report: the run's service card, which says what the
    /// service did in the run (its parties, every operation between them with its statuses, and whether each call was
    /// the test's, made while serving a request, or made in the background) in one small file a service catalogue or
    /// an indexer reads without the report. It is written from the data file this run has just written, so it is the
    /// card <c>kronikol card</c> writes from that file, and <c>Run.json</c> carries its <c>behaviourHash</c>. A run whose
    /// data file is off or written as XML writes none. Default: <c>true</c>.
    /// </summary>
    public bool GenerateServiceCard { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, writes <c>&lt;YamlSpecificationsFileName&gt;.md</c> next to the report: the
    /// specification as prose — every feature, rule, scenario and step, with no result, no duration, no
    /// interaction and no diagram. The same suite run red and run green produces the same bytes, which is
    /// what makes it safe to commit to a docs site, and it is deliberately NOT blanked on a failed run the
    /// way <c>Specifications.html</c> and the specifications data file are: a reader who reaches for it
    /// mid-failure needs the narrative most. Suppressed by <see cref="ExpectedTestCount"/> like every
    /// other specification output. Default: <c>false</c>.
    /// </summary>
    public bool GenerateSpecificationsMarkdown { get; set; }

    /// <summary>
    /// When <c>true</c>, writes a test summary to the CI job summary (on GitHub Actions the job's, on Azure DevOps a section
    /// of the build's page named for the test project) and to
    /// <c>CiSummary.md</c> beside the report. It ends with the section <see cref="WriteCiDebugSection"/>
    /// describes when something failed, and on a green run with that section's part for people, under
    /// "The report": which file to open and where the run's artifacts are, then the history line and where the
    /// previous run is kept when either has something to say.
    /// </summary>
    public bool WriteCiSummary { get; set; }

    /// <summary>
    /// When <c>true</c> (the default), a CI run with failures writes a short "Debug this run" section - to
    /// <b>stdout and, additionally, to the job summary</b>. It speaks to people first: which report to open
    /// (<c>TestRunReport.html</c>, or <c>Failures.md</c>), the folder this job wrote it to, relative to the
    /// workspace, and a link to the run's artifacts, with an upload stated only where Kronikol made one. Then,
    /// labelled for AI agents, the rule not to open the report and the commands that query it: on GitHub Actions
    /// a download of the run's artifacts (<c>gh run download</c>) and queries on the download, since the
    /// runner's folder is gone once the job ends; on Azure DevOps queries on a download of the build's
    /// artifact, the one Kronikol uploads or the folder the pipeline publishes; off CI, the folder.
    ///
    /// <para><b>Who reads which channel</b> (plans/CI_SUMMARY_AUDIENCE_PLAN.md, measured 2026-10-13): a GitHub
    /// job summary is read by signed-in people in a browser, and by no API, <c>gh</c> command or MCP tool; the
    /// job log by agents (<c>gh run view --log</c>) and people; the <c>::notice</c> annotation by both, which is
    /// why it carries the download and the query on its own. The log copy and the annotation are written to the
    /// console, so they arrive where the pointer does (<see cref="WriteRunSummaryToConsole"/>); the job summary, a file
    /// the runner reads, always does. On Azure DevOps the section is a file handed to the agent with a logging command
    /// on stdout, so it too arrives where the pointer does, and a failing run leaves the section beside the report as
    /// <c>CiSummary.md</c>, for a step of the pipeline's own to post where it does not.</para>
    ///
    /// <para><b>Why it is separate from <see cref="WriteCiSummary"/>.</b> That option generates the full
    /// <c>CiSummary.md</c>, which carries rendered diagrams and has been measured at 48&#160;KB; turning it
    /// on to get four lines of debugging advice is a different cost/benefit entirely, and merging the two
    /// behind one flag is what left a failing CI job saying nothing about how to debug itself. This is a
    /// new option defaulting to on rather than a change to either existing default, because flipping a
    /// default so existing code behaves differently without being touched is a MAJOR bump under this
    /// repository's own rule.</para>
    ///
    /// <para><b>Why both channels, measured.</b> The step summary is not the job log: content written only
    /// to <c>$GITHUB_STEP_SUMMARY</c> is absent from <c>gh run view --log</c>, which is the command an
    /// agent reaches for, and no API returns a job summary at all - so a summary-only block reaches agents
    /// only through a person who pastes it. And the console alone is not enough either: a few runs' last
    /// lines are kept by what runs them (<see cref="WriteRunSummaryToConsole"/>). That is why this writes to two places and why
    /// the files beside the report remain the channel that always works.</para>
    ///
    /// <para>Silent on a green run and off CI: a block that speaks on every run is a block people learn to
    /// skip. Default: <c>true</c>.</para>
    /// </summary>
    public bool WriteCiDebugSection { get; set; } = true;

    /// <summary>Maximum number of diagrams to include in the CI summary output. Default: <c>10</c>.</summary>
    public int MaxCiSummaryDiagrams { get; set; } = 10;

    /// <summary>
    /// When <c>true</c>, hands the reports to the CI's artifact store. On Azure DevOps it copies them into the agent's
    /// temp folder and asks the agent, with one <c>##vso[artifact.upload]</c> logging command on stdout, to upload that
    /// folder as an artifact of the run's own (<see cref="CiArtifactName"/>). On GitHub Actions it uploads nothing: it
    /// writes <c>reports-path</c> and <c>reports-retention-days</c> to <c>$GITHUB_OUTPUT</c> for the job's own
    /// <c>actions/upload-artifact</c> step to read, and that step names the artifact.
    /// </summary>
    /// <remarks>
    /// The logging command arrives where the pointer does (<see cref="WriteRunSummaryToConsole"/>). The agent uploads after
    /// it has read the command, and an upload that then fails fails the step the tests ran in, as a publish step's would
    /// fail its own. Nothing is uploaded, and the run records a <see cref="Reports.DiagnosticKind.OptionNotApplied"/> saying
    /// why, in a classic release pipeline, which takes no artifact, and where the agent's temp folder
    /// (<c>AGENT_TEMPDIRECTORY</c>) is not here: the agent would fail the step. A container the pipeline starts itself needs
    /// that folder at the same path, that variable, and the agent's <c>SYSTEM_</c> ones, which say what build and job it is.
    /// </remarks>
    public bool PublishCiArtifacts { get; set; }

    /// <summary>
    /// Name of the CI artifact containing the reports. Default: <c>"TestReports"</c>. On Azure DevOps a test run's artifact
    /// is this name followed by the test project and its framework, <c>TestReports-Shop.Tests-net10.0</c>, then by the
    /// stage, the job and the leg of its matrix where the pipeline names them, by the attempt after a re-run, and by a
    /// number when a job runs the project again: <c>TestReports-Shop.Tests-net10.0-Staging-Smoke-attempt2</c>. An artifact
    /// belongs to the whole build, so under one name two projects would write over each other. <c>kronikol merge</c>
    /// uploads under exactly this name. On GitHub Actions the job's own upload step names the artifact.
    /// </summary>
    public string CiArtifactName { get; set; } = "TestReports";

    /// <summary>Number of days to retain CI artifacts. Default: <c>1</c>.</summary>
    public int CiArtifactRetentionDays { get; set; } = 1;

    /// <summary>
    /// The service the report is about, used to title it (<c>{name} - Test Run Report</c>) when neither
    /// <see cref="TestRunReportTitle"/> nor the component diagram's title is set. It names no call's receiving service:
    /// that is <see cref="Kronikol.Tracking.TestTrackingMessageHandlerOptions.FixedNameForReceivingService"/>, on the
    /// handler that tracks the calls.
    /// </summary>
    public string? FixedNameForReceivingService { get; set; }

    /// <summary>When <c>true</c>, step numbers are shown in the specifications report. Default: <c>true</c>.</summary>
    public bool SpecificationsShowStepNumbers { get; set; } = true;

    /// <summary>When <c>true</c>, step numbers are shown in the test run report.</summary>
    public bool TestRunReportShowStepNumbers { get; set; }

    /// <summary>Additional CSS injected into all generated HTML reports, after every other stylesheet.</summary>
    public string? CustomCss { get; set; }

    /// <summary>Base64-encoded favicon to use in generated HTML reports.</summary>
    public string? CustomFaviconBase64 { get; set; }

    /// <summary>Custom HTML for a logo displayed in the report header.</summary>
    public string? CustomLogoHtml { get; set; }

    /// <summary>Data format for the test run report output. Default: <see cref="DataFormat.Json"/>.</summary>
    public DataFormat TestRunReportDataFormat { get; set; } = DataFormat.Json;

    /// <summary>
    /// When <c>true</c> and <see cref="TestRunReportDataFormat"/> is JSON, the run writes its data file as
    /// <c>TestRunReport.krkl</c> in place of <c>TestRunReport.json</c>: the same report, compact, without the keys that hold
    /// nothing (unless the schema requires them), every payload as text, and the whole compressed with zstd: a twentieth
    /// of the JSON's size on a report of small payloads, less of a saving where large ones fill it. <c>formatVersion</c> 3
    /// says so. Only Kronikol's tools read it: <c>kronikol query</c>,
    /// <c>kronikol merge</c> and the rest from 4.30.0, and <c>kronikol decode</c> writes the JSON out for a script that needs
    /// it. <see cref="CompressTestRunReportPayloads"/> does not apply to it. A mergeable run (<see cref="GenerateMergeableData"/>)
    /// writes its mergeable file the same way. Set it to <c>false</c> for the JSON file every release before 5.0.0
    /// wrote. Default: <c>true</c> from 5.0.0; <c>false</c> in 4.x.
    /// </summary>
    public bool CompressTestRunReport { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, the sub-steps of a closed composite step whose HTML is 2 KB or more are written compressed into
    /// the HTML reports and drawn the first time the step is opened, so a report of deeply nested composite steps stays
    /// small. A step on the way to a failure is drawn and open, as before. The browser's own find (Ctrl+F) cannot see the
    /// text of a step nobody has opened; the report's search box still finds it. Set it to <c>false</c> to draw every step
    /// as 4.x did. Default: <c>true</c> (5.0.0).
    /// </summary>
    public bool RenderCollapsedSubStepsOnExpand { get; set; } = true;

    /// <summary>Data format for the specifications data output. Default: <see cref="DataFormat.Yaml"/>.</summary>
    public DataFormat SpecificationsDataFormat { get; set; } = DataFormat.Yaml;

    /// <summary>When <c>true</c>, automatically discovers OpenTelemetry activity sources.</summary>
    public bool ActivitySourceDiscovery { get; set; }

    /// <summary>
    /// When <c>true</c>, the run also writes <c>DiagnosticReport.html</c> beside its other reports: a page for
    /// troubleshooting the tracking setup, with the options that shape capture, the logged calls per service and
    /// per test, requests with no response, test ids with no scenario and scenarios with no calls, what each tracking
    /// component saw, the calls of a scenario that none of them recorded, and HTTP client names nothing maps. A pass that finds no
    /// scenarios while calls were logged writes it too, unless the previous run's <c>Run.json</c> lists its own
    /// copy. Default: <c>false</c>.
    /// </summary>
    /// <remarks>
    /// The page's assertion value resolution section fills only when
    /// <see cref="Kronikol.Tracking.Track.DiagnosticMode"/> is on as well; this option does not turn it on.
    /// </remarks>
    public bool DiagnosticMode { get; set; }

    /// <summary>
    /// Whether <c>TestRunReport.html</c> has a Diagnostics tab when the run recorded something about itself, such as
    /// a tap whose decoder gave up, a skipped capture line or a render that failed: the list, open in its tab, with
    /// the count of its entries on the tab. Default: <c>true</c> since 5.0.0, where the section is a tab beside the
    /// features rather than a line above them (4.6.0 to 4.x: <c>false</c>). A healthy run has nothing to list and no
    /// tab. The list is also on the labs page beside the report (<see cref="GenerateLabsReport"/>), and every
    /// diagnostic still reaches <see cref="Kronikol.Ingestion.IngestResult.Diagnostics"/>, the <c>diagnostics</c>
    /// array of the data file, and <c>kronikol query</c>'s <c>!</c> lines; <c>kronikol ingest</c> prints every one.
    /// An in-process run prints to the console only what a reader must not miss: the attachments the report does not
    /// hold (<see cref="DiagnosticKind.AttachmentFailure"/>) and an option it ignored
    /// (<see cref="DiagnosticKind.OptionNotApplied"/>), each as a <c>⚠ WARNING:</c> line, beside the run summary's own
    /// lines. <see cref="ReportToggleDefaults.DiagnosticsOpen"/> has nothing to open in a tab; the labs page's list is
    /// always open.
    /// </summary>
    public bool ShowReportDiagnosticsSection { get; set; } = true;

    /// <summary>
    /// Whether the run writes the labs page beside its report, <c>{HtmlTestRunReportFileName}.labs.html</c>
    /// (<c>TestRunReport.labs.html</c> by default): the views still being designed. It holds the History section and
    /// every scenario's sparkline and verdict when the run read history and <see cref="EmbedHistoryInReport"/> is on
    /// (a default report carries the section as its History tab, and the sparklines and verdicts only where
    /// <see cref="ShowScenarioHistory"/> asks), and the Report diagnostics list when the run recorded a diagnostic;
    /// with neither, no page is written. Its only scripts are the report's two for the theme, and its scenario names
    /// link into the report.
    /// Default: <c>true</c>.
    /// </summary>
    public bool GenerateLabsReport { get; set; } = true;

    /// <summary>When <c>true</c>, background steps are rendered inline with the scenario steps instead of in a separate collapsible section.</summary>
    [Obsolete("Background steps are inlined by default. Set SeparateBackgroundSteps = true for the old separate section.")]
    public bool InlineBackgroundSteps { get; set; }

    /// <summary>
    /// When <c>true</c>, a scenario's background steps are rendered in their own collapsible
    /// <c>Background Steps</c> section above the scenario's own <c>Steps</c>. Default: <c>false</c> —
    /// background steps are listed inline, first, in the one <c>Steps</c> list, matching the order the
    /// data files and step paths already use (<c>b0</c>, <c>b1</c>, then <c>0</c>, <c>1</c>).
    /// Applies to both HTML reports; the data outputs keep the two collections separate either way.
    /// </summary>
    public bool SeparateBackgroundSteps { get; set; }

    /// <summary>
    /// When <c>true</c>, a step repeating the primary keyword already in force is displayed as
    /// <c>And</c> — so a background <c>Given</c> followed by a scenario <c>Given</c> reads
    /// <c>Given / And</c> rather than <c>Given / Given</c>. Default: <c>true</c>. Purely a rendering
    /// choice: the keyword the producer recorded is what every data output emits. Localised Gherkin
    /// keywords are not recognised and pass through unchanged.
    /// </summary>
    public bool CollapseRepeatedStepKeywords { get; set; } = true;

    /// <summary>When <c>true</c>, parameterized tests are grouped into a single collapsible table. Default: <c>true</c>.</summary>
    public bool GroupParameterizedTests { get; set; } = true;

    /// <summary>When <c>true</c>, sequence diagram arrows are colored by dependency type. Default: <c>true</c>.</summary>
    public bool SequenceDiagramArrowColors { get; set; } = true;

    /// <summary>When <c>true</c>, sequence diagram participant headers get colored backgrounds matching their dependency type. Default: <c>false</c>.</summary>
    public bool SequenceDiagramParticipantColors { get; set; }

    /// <summary>
    /// When <c>true</c>, maximal runs of consecutive identical calls within one test — same caller,
    /// service, method, path+query, GraphQL operation and status code — are collapsed into a single
    /// request/response pair wrapped in a PlantUML <c>loop ×N</c> fragment (with the min–max duration
    /// when timestamps are available). Keeps poll/retry-heavy traffic legible. When the report's Databases or Events
    /// toggle hides a loop's calls, the loop goes with them (5.9.1; it was drawn as an empty loop). Default: <c>false</c>.
    /// </summary>
    public bool CollapseConsecutiveIdenticalCalls { get; set; }

    /// <summary>Minimum run length that triggers collapsing when <see cref="CollapseConsecutiveIdenticalCalls"/> is on. Default: <c>2</c>.</summary>
    public int CollapseThreshold { get; set; } = 2;

    /// <summary>
    /// Maximum number of request/response pairs rendered per test's sequence diagram (counted after
    /// collapsing). The remainder is summarised as a single <c>… +N more calls omitted …</c> line.
    /// Default: <c>null</c> (unlimited).
    /// </summary>
    public int? MaxArrowsPerDiagram { get; set; }

    /// <summary>
    /// When <c>true</c>, a scenario whose id matched no tracked interaction renders an explicit
    /// "No interactions captured" marker instead of silently omitting the diagram section. Default: <c>true</c>.
    /// </summary>
    public bool ShowNoInteractionsMarker { get; set; } = true;

    /// <summary>User overrides for dependency-type colors. Keys are <see cref="Tracking.RequestResponseLog.DependencyCategory"/> strings (e.g. <c>"CosmosDB"</c>), values are hex colors (e.g. <c>"#E74C3C"</c>).</summary>
    public Dictionary<string, string>? DependencyColors { get; set; }

    /// <summary>User overrides mapping service names to dependency categories. Keys are service names, values are category strings (e.g. <c>"CosmosDB"</c>, <c>"Redis"</c>).</summary>
    public Dictionary<string, string>? ServiceTypeOverrides { get; set; }

    /// <summary>Controls how GraphQL request bodies are displayed in sequence diagram notes. Default: <see cref="GraphQlBodyFormat.FormattedWithMetadata"/>.</summary>
    public GraphQlBodyFormat GraphQlBodyFormat { get; set; } = GraphQlBodyFormat.FormattedWithMetadata;

    /// <summary>
    /// <c>BrowserJs</c> only. The initial display format for JSON note payloads in sequence diagrams.
    /// <see cref="Reports.NotePayloadFormat.Yaml"/> starts every eligible JSON payload in the derived
    /// YAML view; readers can still switch any note — or all of them via the JSON/YAML toolbar
    /// dropdowns — either way in the report itself. Default: <see cref="Reports.NotePayloadFormat.Yaml"/> from
    /// 4.0.0; <see cref="Reports.NotePayloadFormat.Json"/> through 3.x.
    /// </summary>
    public NotePayloadFormat NotePayloadFormat { get; set; } = NotePayloadFormat.Yaml;

    /// <summary>
    /// How wide, in pixels, a sequence-diagram note body is drawn before PlantUML breaks it at a
    /// space (<c>skinparam wrapWidth</c>). Default: <c>800</c>.
    /// <para>
    /// Raise it when your notes carry wide content — analytics SQL, XML, tabular text — and the report
    /// is not rendered with <see cref="PlantUmlRendering.BrowserJs"/>: this is the only note-width
    /// control that reaches <c>Local</c>, <c>NodeJs</c> and a source a reader copies out of the report,
    /// because the reader's per-note width control (Wide) is client-side. Under <c>BrowserJs</c> it
    /// sets the width every note <em>starts</em> at; readers can still widen individual notes.
    /// </para>
    /// <para>
    /// Valid range 720-4096. The floor is the width a form-url-encoded note chunk needs to stay on one
    /// drawn line; the ceiling is PlantUML's own <c>PLANTUML_LIMIT_SIZE</c>, past which a rasterised
    /// diagram (a PNG render, or a source pasted into plantuml.com) is silently cropped. A value
    /// outside it fails report generation with the range in the message.
    /// </para>
    /// </summary>
    public int DiagramNoteWrapWidth { get; set; } = PlantUml.PlantUmlCreator.DefaultNoteWrapWidth;

    /// <summary>
    /// Default start states for the interactive report controls (Details radio, truncate lines,
    /// headers/assertions/steps/databases toggles, note format, expand states, diagram tab, panels,
    /// filter modes, disclosure sections). Applies to the HTML test run report AND, unless a
    /// property is specifically overridden via <see cref="SpecificationsToggleDefaults"/>, to
    /// Specifications.html. Default: all unset (built-in defaults).
    /// </summary>
    public ReportToggleDefaults TestRunReportToggleDefaults { get; set; } = new();

    /// <summary>
    /// Specifications.html overrides for <see cref="TestRunReportToggleDefaults"/>. Any property
    /// left <c>null</c> inherits the effective TestRunReport value. Default: all unset (full
    /// inheritance).
    /// </summary>
    public ReportToggleDefaults SpecificationsToggleDefaults { get; set; } = new();

    /// <summary>Maximum number of parameter columns shown per parameterized test group. Default: <c>10</c>.</summary>
    public int MaxParameterColumns { get; set; } = 10;

    /// <summary>When <c>true</c>, parameter names are converted to title case in report tables. Default: <c>true</c>.</summary>
    public bool TitleizeParameterNames { get; set; } = true;

    /// <summary>
    /// Upper-case the first letter of every step and assertion label that carries no Gherkin keyword, so
    /// the step list reads as sentences however inconsistent the producers were. Default: <c>true</c>.
    /// See <see cref="Reports.StepText"/> for the exact rule — Gherkin steps, quoted literals and
    /// markers (<c>✓ ✗ ⚠</c>) are all handled deliberately. <c>kronikol ingest --no-capitalise</c> turns
    /// it off.
    /// </summary>
    public bool CapitaliseStepText { get; set; } = true;

    /// <summary>
    /// Upper-case the first letter of every feature, rule and scenario title (including an outline's
    /// template title), so the headings read as sentences however the producer wrote them — a Gherkin
    /// <c>Scenario: the overview renders</c> becomes <c>The overview renders</c>. Default: <c>true</c>.
    /// Same helper and same exceptions as <see cref="CapitaliseStepText"/> (a title starting with a
    /// quote, bracket, digit or symbol is left alone); <c>kronikol ingest --no-capitalise</c> turns both
    /// off. Note that a scenario's <c>stableId</c> is computed from the capitalised title, so a title
    /// this rule changes gets a new one — titles that already start with a capital are unaffected.
    /// </summary>
    public bool CapitaliseTitles { get; set; } = true;

    /// <summary>
    /// Words as the suite spells them (<c>AcmePay</c>, <c>API</c>, <c>gRPC</c>, <c>PostgreSQL</c>, <c>iOS</c>), put back
    /// into the titles Kronikol makes from a class's or a method's name: a feature named after its class, a scenario after
    /// its method, LightBDD's names, BDDfy's own titles, the headings made from them, and the parameter columns'
    /// headers when <see cref="TitleizeParameterNames"/> is on. An entry matches a run of whole words whose letters and
    /// digits, read without case, are its own, so <c>AcmePay</c> mends "Acme pay webhook tests" into "AcmePay webhook
    /// tests" and <c>gRPC</c> both "Grpc" and "g RPC"; longer entries are tried first, and the digits after the run's last
    /// word stay (<c>xUnit</c> mends "X unit3" into "xUnit3"). A plural is an entry of its own (<c>APIs</c>), and an entry
    /// that is a run of ordinary words rewrites them too (<c>CheckOut</c> turns "Check out the basket" into "CheckOut the
    /// basket"). A name a person wrote (a Gherkin title, a DisplayName, a TestName), a row's arguments and a value written
    /// into a title are never changed, and no <c>stableId</c> moves when an entry is added, edited or removed. Default:
    /// empty.
    /// </summary>
    public string[] TitleWords { get; set; } = [];

    /// <summary>
    /// Optional delegate returning the total number of test scenarios expected in this assembly.
    /// When set, report generation is skipped if the actual scenario count is less than the expected
    /// count — preventing partial test runs (e.g. single-test filtering) from overwriting the
    /// full Specifications report. A scenario that is not a test (<see cref="Reports.Scenario.NotATest"/>) is not counted.
    /// </summary>
    public Func<int>? ExpectedTestCount { get; set; }

    // ─── Cross-run history ─────────────────────────────────────

    /// <summary>
    /// The history ledger this run reads and appends to: an append-only <c>history.jsonl</c> holding the
    /// last runs of every suite, so a report can say whether a failure is new, whether the scenario has
    /// been failing since a particular run, and whether it flips.
    ///
    /// <para>Default: <c>null</c>, which resolves the ledger in this order: the <c>KRONIKOL_HISTORY</c>
    /// environment variable (the value <c>off</c> switches history off for the run), then
    /// <c>&lt;repository root&gt;/.kronikol/history.jsonl</c> for the nearest repository or
    /// <c>.kronikol</c> directory above the test output or the reports directory (for an ingest, above the
    /// directory it is run in, then the reports directory). A relative path is taken against the repository
    /// root when there is one. When nothing resolves, the run still writes
    /// its <c>History.run.json</c> fragment and records a <c>HistoryUnavailable</c> diagnostic saying how
    /// to enable it.</para>
    /// </summary>
    public string? HistoryFilePath { get; set; }

    /// <summary>
    /// The identity this run is recorded under, for a CI provider Kronikol does not detect. Default:
    /// <c>null</c>, which derives it: <c>gh:&lt;run id&gt;:&lt;attempt&gt;</c> on GitHub Actions,
    /// <c>ado:&lt;build id&gt;:1</c> on Azure DevOps, and a timestamped <c>local:</c> id elsewhere. Set it
    /// from the pipeline's own variables — <c>gitlab:$CI_PIPELINE_ID:1</c> — so that shards of one pipeline
    /// fold into one run and a re-run does not overwrite the run it re-ran. One identity per suite per
    /// run: a second append under the same identity is ignored as a duplicate. The run's data file carries it
    /// (<c>runIds</c>), so that a merge, the gate and a query of the file know the run's line in the ledger.
    /// </summary>
    public string? HistoryRunId { get; set; }

    /// <summary>
    /// How many earlier runs the verdicts look back over: runs of the suite in the branch stream the run is
    /// read against, recorded before the run's own line. Default: 50. The ledger is scanned end to end
    /// whatever the window; only the windowed runs are parsed, so this bounds the cost of reading history
    /// at the end of a run. <c>kronikol history prune</c> drops runs outside it.
    /// </summary>
    public int HistoryWindow { get; set; } = 50;

    /// <summary>
    /// How many pass-or-fail verdicts a scenario needs before it can be called flaky or slower.
    /// Default: 5. Below it the status verdicts (new, broke, failing, fixed) still apply, and the History
    /// section says how many runs are recorded.
    /// </summary>
    public int HistoryMinRuns { get; set; } = 5;

    /// <summary>Whether per-scenario durations are recorded, which is what the slower verdict and the duration trend need. Default: <c>true</c>.</summary>
    public bool HistoryDurations { get; set; } = true;

    /// <summary>
    /// Whether the interaction fingerprint — the set of calls each scenario made, with ids, timestamps
    /// and what a statement carried as data templated away — and the call count are recorded. They are
    /// what the behaviour-changed verdict compares. Default: <c>true</c>.
    /// </summary>
    public bool HistoryShapes { get; set; } = true;

    /// <summary>
    /// Whether the first line of each failure message (at most 200 characters) is kept in the ledger as
    /// the failure's cluster key. Default: <c>true</c>. Set <c>false</c> to keep only a hash of that
    /// line: failures still cluster across runs and no message text reaches the ledger.
    /// </summary>
    public bool HistoryErrorKeys { get; set; } = true;

    /// <summary>
    /// The flip rate — changes between pass and fail over the transitions between verdicts — at or above
    /// which a scenario is flaky, once it has failed, recovered and failed again. Default: 0.1. Flip rate
    /// rather than fail rate: a scenario that failed five of ten in a row broke and was fixed, one that
    /// failed five of ten alternating is flaky, and the fail rate cannot tell them apart.
    /// </summary>
    public double HistoryFlakyRate { get; set; } = 0.1;

    /// <summary>
    /// The factor over the window's 95th-percentile duration that makes a scenario slower, when both this
    /// run and the previous one exceed it. Default: 1.5. Every duration is read against the speed of its
    /// run — the median of the other scenarios' durations in that run — so a slow runner lifts the bar
    /// with the readings, and a scenario is slower only when it got slower than its run did.
    /// </summary>
    public double HistorySlowerBy { get; set; } = 1.5;

    /// <summary>
    /// The least a scenario must be over the bar, in milliseconds, before it is slower. Default: 100.
    /// A scenario measured in single digits clears the factor on runner jitter alone; the floor keeps a
    /// verdict for a change somebody would notice.
    /// </summary>
    public int HistorySlowerMinMs { get; set; } = 100;

    /// <summary>
    /// How many runs back a set of calls the scenario held counts as a known state. Default: 10. A
    /// scenario back on a set it held within this many passing runs, with a different set in between,
    /// reads <c>alternating</c> rather than <c>behaviour-changed</c>: two states, both its own, and which
    /// one a run sees depends on ordering. The memory is short so that a regression back to how the
    /// scenario behaved long ago still reads as a change.
    /// </summary>
    public int HistoryAlternatingRuns { get; set; } = 10;

    /// <summary>
    /// How many consecutive runs a changed call count must hold before the change is behaviour. Default: 2.
    /// The same set of calls made a different number of times is an N+1 regression when it stays and the
    /// processor's timing when it does not, and it does not stay more often than it does (measured on a
    /// consumer's ledger: ten of thirteen such changes reverted the next run). The run that shows the new
    /// count reads it out in the evidence; the run that still holds it is the verdict, and names both. 1 is
    /// the 3.15.0 rule, a verdict on the run the count changes. Whatever this is set to, the count must
    /// have been constant over <see cref="HistoryMinRuns"/> runs before the change.
    /// </summary>
    public int HistoryCountRuns { get; set; } = 2;

    /// <summary>
    /// What is variable in THIS application's paths and statement heads, for the interaction fingerprint:
    /// an ordered list of regular expressions and what to write in place of each match, applied before the
    /// built-in rules (GUIDs, hex ids, ULIDs, timestamps, numbers, bytes captured as text). Cache-key
    /// formats are the application's own and no built-in rule covers them all; a key that holds a tenant,
    /// a hash and a period makes its scenario read <c>behaviour-changed</c> on every run until somebody
    /// who knows the format says which part varies:
    /// <code>options.HistoryShapeTemplates.Add(new(@"(?&lt;=app:_report_)\d+-\w+", "{tenant-period}"));</code>
    /// The evidence of a <c>behaviour-changed</c> verdict says when the calls differ only in what looks like
    /// an id, which is the sign that a rule is missing, and <c>kronikol query history s3 --calls</c> prints
    /// what the templater made of a scenario's calls. A rule sees the path as the data file writes it, unescaped
    /// (<c>/a b/</c> where the request had <c>%20</c>), and a pattern that holds a <c>%XX</c> escape is reported
    /// as a diagnostic naming what to match instead (5.17.0). The rules have a hash, recorded on the run line as
    /// <c>shapeRules</c>, and since 5.17.0 their patterns too (<c>shapeTemplates</c>): a run fingerprints its
    /// calls under every earlier set of patterns the last runs of its suite were made under as well, and is compared
    /// through that, so editing a rule costs no quiet run, in process or through <c>kronikol history record</c>: the
    /// fragment of a run that read no ledger carries its calls before any rule for it, while it has rules. An edit away
    /// from rules last used before 5.17.0, whose lines recorded no patterns, costs one, and so does removing the last
    /// rule in a run that read no ledger. A pattern that does not compile,
    /// or that runs past 250 ms on some text, is skipped and reported as a
    /// <see cref="Reports.DiagnosticKind.HistoryShapeTemplate"/> diagnostic; it never fails the run. A fold of
    /// shards given different rules keeps its fingerprints under a rule every shard reaches. The same rules fold
    /// the ids in the shapes the first-call warm-up is judged by (<c>warmUp</c> in the data files): without one,
    /// a path whose ids no built-in rule knows is a new shape on every call, and its first call is never marked.
    /// Since 5.19.0 the data files record the rules too (<c>shapeTemplates</c>, only when there are some), so a
    /// query of the report templates as the run did: <c>kronikol query interactions --group-by route</c>, and the
    /// call pairing of <c>diff --body</c> and <c>compare</c>, read a call under them, a merge keeps them when every
    /// shard records the same ones, and <c>kronikol ingest --shape-templates FILE</c> gives an ingested run its own.
    /// Default: none.
    /// </summary>
    public IList<History.HistoryShapeTemplate> HistoryShapeTemplates { get; set; } = [];

    /// <summary>
    /// The pace at or above which a run is <b>degraded</b>: its passing scenarios took this many times their
    /// usual, the usual being a scenario's median passing duration over the other full runs in the window.
    /// A degraded run is labelled on every history surface, a failure inside one says so, and no
    /// <c>slower</c> verdict is read in it or against it: under contention the slowdown is nowhere near
    /// uniform, so the run-speed normalisation cannot absorb it (measured: 5, 20 and 7 false <c>slower</c>
    /// verdicts of 203 scenarios in three contended runs, none with the rule). Pass and fail are never
    /// discounted. Default: 2.0 - measured on one suite, 407 healthy runs never read above 1.56 and three
    /// runs under real CPU contention never below 6.85.
    /// </summary>
    public double HistoryDegradedBy { get; set; } = 2.0;

    /// <summary>
    /// The share of the previous run's scenarios a run may lack before it is recorded as partial — a
    /// filtered run, a crashed half — so its missing scenarios are not reported absent, and its durations
    /// and calls are not what a full run is compared against. Its passes and failures are read like any
    /// other run's. Default: 0.10.
    /// </summary>
    public double HistoryPartialThreshold { get; set; } = 0.10;

    /// <summary>
    /// Whether this run is partial. Default: <c>null</c>, which applies <see cref="HistoryPartialThreshold"/>.
    /// <c>true</c> records it as partial whatever it holds; <c>false</c> records it as complete.
    /// </summary>
    public bool? HistoryPartialRun { get; set; }

    /// <summary>
    /// Whether the same calls in a different order is a verdict (<c>reordered</c>). Default: <c>false</c>,
    /// because parallel steps reorder calls run to run without anything having changed.
    /// </summary>
    public bool HistoryReordered { get; set; }

    /// <summary>
    /// The branch stream to read the run against. Default: <c>null</c> — on a pull request build, the
    /// branch the pull request targets (<c>GITHUB_BASE_REF</c> on GitHub Actions,
    /// <c>SYSTEM_PULLREQUEST_TARGETBRANCH</c> on Azure DevOps, both set only on pull request builds);
    /// otherwise the run's own branch (<c>local</c> off CI). Verdicts are computed within a stream, and
    /// a pull request's runs form their own, so reading them against their own earlier runs would be a
    /// cold start when the question is what changed against the branch they target. An empty string is
    /// the run's own branch even on a pull request build; any other value names the stream to read
    /// against. The run's own line still records under its own branch.
    /// </summary>
    public string? HistoryBranch { get; set; }

    /// <summary>
    /// A second branch stream to read the same run against, reported beside the run's own reading (on the
    /// failures digest, the run-end pointer and the History section, which is on the labs page and in a report that
    /// asks for it) as <c>on main: 1 broke (against 12 earlier runs on main)</c>. Default: <c>null</c>, no second
    /// reading.
    /// </summary>
    public string? HistoryCompareBranch { get; set; }

    /// <summary>
    /// Whether the run writes <c>History.run.json</c> into the reports directory: its own line of history,
    /// with the roster it needs. Default: <c>true</c>. It is what a sharded or CI build hands to
    /// <c>kronikol history record</c>, which folds the fragments of one run into one ledger line.
    /// </summary>
    public bool GenerateHistoryFragment { get; set; } = true;

    /// <summary>
    /// Whether the run appends its line to the ledger itself. Default: <c>null</c>: append when the ledger
    /// was named explicitly (<see cref="HistoryFilePath"/> or <c>KRONIKOL_HISTORY</c>), or when the run is
    /// not on CI. A CI run that merely found the repository's ledger writes only its fragment — the
    /// checkout is discarded, and the fragments are what the workflow records — while a developer's run
    /// appends to the working tree's ledger directly. <c>true</c> always appends; <c>false</c> never does.
    /// </summary>
    public bool? WriteHistoryLedger { get; set; }

    /// <summary>
    /// Whether the history a run read reaches its HTML: the labs page beside the report
    /// (<see cref="GenerateLabsReport"/>) and the report's own opt-ins (<see cref="ShowScenarioHistory"/>,
    /// <see cref="ShowHistorySection"/>). Default: <c>true</c>. <c>false</c> keeps history out of both;
    /// <c>Failures.md</c>, the CTRF document, the console pointer, the fragment and the ledger are not affected.
    /// A run with no ledger to read (history off, or no ledger found) has no history to show either way; one whose
    /// ledger file does not exist yet reads it as empty, and shows its own first run.
    /// </summary>
    public bool EmbedHistoryInReport { get; set; } = true;

    /// <summary>
    /// Whether <c>TestRunReport.html</c> has a History tab when the run read history: the run's summary line, the
    /// trend of the last runs, and the lists of what changed. Default: <c>true</c> since 5.0.0, where the section is a
    /// tab beside the features rather than a section above them (4.6.0 to 4.x: <c>false</c>); nothing of it is in the
    /// features unless <see cref="ShowScenarioHistory"/> asks. The section is also on the labs page beside the report
    /// (<see cref="GenerateLabsReport"/>), and the history a run read is still in <c>Failures.md</c>, the CTRF
    /// document and the ledger, and still what <c>kronikol query history</c> answers from. It needs
    /// <see cref="EmbedHistoryInReport"/>.
    /// </summary>
    public bool ShowHistorySection { get; set; } = true;

    /// <summary>
    /// Whether <c>TestRunReport.html</c> carries each scenario's history in its header: a sparkline of the last
    /// runs, a pill for a verdict that is not <c>stable</c>, and the <c>data-history-verdicts</c> attribute the
    /// search box reads for <c>$flaky</c>, <c>$broke</c> and the other verdict operators, with the stylesheet and
    /// the search code they need. Default: <c>false</c>: a run's history is the report's History tab
    /// (<see cref="ShowHistorySection"/>), not part of its features, and the same sparklines and verdicts are on the
    /// labs page beside it (<see cref="GenerateLabsReport"/>). It needs <see cref="EmbedHistoryInReport"/>, and a
    /// ledger to read.
    /// </summary>
    public bool ShowScenarioHistory { get; set; }

    /// <summary>
    /// How many earlier runs are kept under <c>&lt;reports&gt;/runs/&lt;run&gt;/</c>. Before a run writes,
    /// the run before it — exactly the files its <c>Run.json</c> lists — is moved there, so a failure
    /// followed by the instinctive re-run is still on disk; the top level of the reports directory stays
    /// the newest run, byte for byte what it always was, plus <c>Run.json</c>.
    ///
    /// <para>Default: <c>null</c>, which reads the <c>KRONIKOL_KEEP_RUNS</c> environment variable (a
    /// number, or <c>off</c>) and otherwise keeps <b>3 off CI and 0 on CI</b>. Locally is where the re-run
    /// happens; a CI pipeline that uploads or publishes the whole reports directory would otherwise
    /// multiply every artifact and publish old runs without anything saying so. This option wins over the
    /// variable. <c>0</c> rotates nothing.</para>
    ///
    /// <para>Two things hold whatever the number. The newest retained run that <b>failed</b> is never the
    /// one pruned, so the directory holds at most <c>KeepRuns + 1</c> runs and the last failure survives
    /// any number of green re-runs. And on CI, at <c>0</c> too, the earlier attempts <em>of this same
    /// run</em> are kept — a test runner's retry extension, a second workflow step — because a retry that
    /// passes would otherwise overwrite the failure it retried two seconds after it was written.</para>
    /// </summary>
    public int? KeepRuns { get; set; }
}