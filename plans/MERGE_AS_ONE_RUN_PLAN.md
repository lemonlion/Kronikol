# Merge as one run plan: #153

**Written:** 2026-12-28, at 5.35.2 (`main` at `895980fe`). **Status: done**, 2026-12-29, as 5.37.1, 5.38.4, 5.41.0, 5.43.0 and 5.45.0. Green-lit in full on the day it was written, on the owner's word ("Go with
your recommendations and implement the plan in full"), so every question of section 13 is answered as recommended. Section 16 is the record: what
shipped, and where it differs from the sections above it, which stand as they were written.

Evidence labels: **RUN** (measured here; on the published 5.35.2 packages unless it says prototype), **READ** (in the source, `file:line` at
`895980fe`), **ISSUE** (taken from #153), **INFERRED** (reasoned from facts, stated by none). Wiki lines are at `3786d74`. Every RUN line has
its probe and its output in [`MERGE_AS_ONE_RUN_PLAN.harness/`](MERGE_AS_ONE_RUN_PLAN.harness/README.md).

#153 says that `kronikol merge` draws one component diagram for all its inputs, renders with default options, and writes neither the
Specifications files nor `ComponentDiagram.html`. It asks for a diagram per input suite, for `merge --options <file>`, and for the missing
files. Each of its facts is right. The first ask is mostly met by 5.0.0, which came after the issue. The second is the small end of a wider
fault: a merged report is not drawn as its runs drew theirs.

## 0. Summary

1. **The issue is valid (RUN).** All three facts hold on 5.35.2 (§1). Ten test projects merge into a report titled `Test Run Report`, with one
   diagram headed `Component Diagram` and no Specifications.
2. **What it reports is not about monorepos.** The wiki promises a report "with the same information as if every test had run together in one
   process", and the README says the same. One suite split over CI shards, the case merge was built for, breaks that promise in the same three
   places.
3. **The default options are the largest part (RUN).** Of the 67 option settings probed that change a report's page, `kronikol merge` loses 49:
   titles, logo, CSS, note format, step numbers, every start state that shows but one (§2.2). `MergeableReportRenderer.Render` is given options and
   still drops 16 of them. `ParticipantFilter`, the one the issue names, is a seventeenth.
4. **One lost option sends data where the project did not (RUN).** `kronikol merge --ci-summary` puts pictures from plantuml.com into the CI job
   summary, whatever `PlantUmlServerBaseUrl` the runs set. The address of such a picture holds the diagram's source, captured bodies and all. This
   is in today's release (§2.7).
5. **Faults with every option at its default (RUN).** A merged scenario that made no calls loses its line saying so. A parameterised test is drawn as
   two copies of one table. A test with an object for an argument loses its columns (§2.3).
6. **The missing files matter most to a sharded suite.** Each shard's Specifications hold that shard's part, blank where one of its tests failed,
   and not written at all where the suite set `ExpectedTestCount`. So nobody has the whole one, though the merge holds every test (§2.4).
7. **A diagram per service is already in the merged report (RUN).** Since 5.0.0 the Components tab draws only what the scenarios the filters show
   used. With a tag per project, `TestRunReport.html#tab=components&tags=checkout-journey` opens on that project's 5 components and 4
   connections, out of 19 and 27 (§2.5). What is missing is the suite as a filter, which #152's plan adds, and counts for that suite alone.
8. **Root cause: three things decide a report, and a merge has one of them (§3).** It has what the pages hold. What they look like, no file says
   and no flag can tell it. Which files stand beside them, it keeps as a list of its own, copied by hand from the run's.
9. **The fix is three releases, and a fourth after #152's.**

   | | What | Kind | Needs |
   |---|---|---|---|
   | R1 (§5) | One place turns options into a page, for a run's two pages and a merge's. `Render` obeys what it is given, and three faults at the defaults go | patch | nothing |
   | R2 (§6) | A mergeable file says how its run's report looked. A merge draws with what its reports agree on, and sends diagrams to no server they did not name. `--report-options <file>` has the last word | minor | R1 |
   | R3 (§7) | A merge writes what a run writes: the Specifications and `ComponentDiagram.html`. It writes no Specifications of a part of a suite | minor | R2 |
   | R4 (§8) | `ComponentDiagram.html` of several suites has a diagram for each, with its own counts | minor | R3, #152's first release |

10. **This is the second design.** An independent review broke the first in fifteen places, most of them by running it (§10.2). The worst: it followed
    what each shard had switched off, so a suite whose shards write only their data file got a merge of two files. The prototype now holds the
    second design (§10.1).
11. **Seven questions for the owner (§13).** Two weigh most: whether a merge writes the Specifications without being asked (Q3), and whether the
    picture server of item 4 should have a release of its own first (Q7).

## 1. The report (ISSUE)

| What #153 says | Verdict |
|---|---|
| `merge` renders with `new ReportConfigurationOptions()`: no `ComponentDiagramOptions`, not even the diagram's title | Right (READ `MergeCommand.cs:142`, and a second one at `:193`; RUN) |
| `Render` takes options, but `ParticipantFilter` does nothing | Right, and since 5.0.0 worse: it takes the tab's Filtered control away, because the excluded edges then have no known tests (READ `ComponentDiagramGenerator.cs:129-140`, `ReportGenerator.cs:3112`) |
| "A relationship is keyed by caller and service, so `ParticipantFilter` applied to merged relationships gives the same result" | Right (READ `:84-87`: it reads a call's caller and service and nothing else) |
| Beside the report there is no `Specifications.html` or `.yml` and no `ComponentDiagram.html` | Right (RUN) |
| Nine per-service diagrams become one graph with a single "Caller" | Right of the whole view. The Filtered view, new in 5.0.0, draws one project's part (§2.5). The one "Caller" is a default name: a project that sets `CallerName` keeps its own |
| Fix: a diagram per input suite, once #152 carries the suite | Half: the report needs only a suite filter. The page beside it needs the diagrams (§8) |
| Fix: `--options <file>`, "or at least the diagram title" | The file is right as the last word and wrong as the way: it asks a team to say in JSON what its nine projects already say in C# (§4) |
| Fix: write the Specifications and `ComponentDiagram` outputs too | Right |

## 2. What was measured

### 2.1 The issue's case (RUN)

Nine single-service projects and a multi-host suite, each run in a process of its own with its own title, its own diagram title and a
participant filter, merged by the published tool.

| | One project's report | The merged report |
|---|---|---|
| Title | `Orders tests` | `Test Run Report` |
| Components tab | `Orders and what it calls`: 4 components, 3 connections | `Component Diagram`: 19 components, 27 connections |
| Files | 14 | 9: no `Specifications.html`, `Specifications.yml`, `ComponentDiagram.html`, and by design no `Run.json` or `History.run.json` |

The participant each project filtered out is not in the merged diagram: the filter ran before the file was written.

### 2.2 Every option, one at a time (RUN)

Of the 132 report options, 91 settings (nested ones counted singly) were tried alone. The run's own page was compared with and without the
setting, element by element and diagram by diagram, and then the same shard was merged twice: as the command does it, with default options, and
through `Render` with the run's own.

| | Settings |
|---|---|
| Change the page | 67 |
| Kept by both, because the diagrams or the data hold them already | 18 |
| Lost by the command | 49 |
| Lost by `Render` as well, though it was given them | 16 |

The 16: `TestRunReportTitle`, `FixedNameForReceivingService`, the report title `ComponentDiagramOptions.Title` makes, `CustomCss`,
`CustomLogoHtml`, `CustomFaviconBase64`, `InternalFlowPopupCustomStyleSheet`, `GenerateComponentDiagram`,
`ComponentDiagramOptions.EmbedInTestRunReport`, `MaxParameterColumns`, `TitleizeParameterNames`, `TitleWords`, `SeparateBackgroundSteps`,
`CollapseRepeatedStepKeywords`, `TestRunReportShowStepNumbers` and `ShowNoInteractionsMarker`.

The labs page beside the merged report does take the CSS, logo and favicon (READ `MergeableReportRenderer.cs:161-164`), so the two pages of one
merge look different. What real suites set most is a title: sixteen of the example suites set one, as do BreakfastProvider's lanes.
Twenty-four of the 91 settings change nothing on the probe's model, so for those the probe says nothing.

### 2.3 Faults at the defaults (RUN, READ)

- **A scenario that made no calls says nothing.** A run writes "No interactions captured for this scenario." (`ShowNoInteractionsMarker`, on by
  default, `ReportConfigurationOptions.cs:648`). The page writer's own default for that parameter is off (`ReportGenerator.cs:1487`), and the
  merge does not pass it. A merge must not simply switch it on: a page decides by the diagram alone, and a file can hold a scenario's calls and no
  diagram. `The_merged_report_does_not_claim_a_scenario_touched_nothing` (`MergedJsonOutputTests.cs:254`) holds that case, and failed on the first
  prototype.
- **A parameterised test has its table twice.** Where a file says `exampleFlatValues: null`, the merge's reader fills in the example values
  (`MergeableReportReader.cs:186`). The page then draws a flattened table and a grouped one with the same columns, and a button that swaps them.
  Every adapter writes such a file: only Reqnroll ever sets the flattened values, and only where they differ (`ReqNRollTrackingHooks.cs:330`).
- **A test with an object for an argument loses its columns.** A run reads the object and draws a column for each property (`Sku`, `Quantity`).
  The file holds only its text, so the merged table has one column, `Order`, that reads `Shop.Order` on every row.
- **The Background calls table names its calls by the built-in rules**, though the merged file carries the suite's `HistoryShapeTemplates`. Three
  calls a run folds into one row, `/report_{tenant-period}`, are three rows. The merge does not pass `backgroundPaths` (`ReportGenerator.cs:1508`).

### 2.4 The files (RUN, READ)

What a run writes and a merge does not, `Run.json` and the history fragment apart: `Specifications.html`, `Specifications.yml`,
`ComponentDiagram.html`, and where they are switched on `Specifications.md` and `ctrf-report.json`.

For one suite over several shards that leaves no whole copy anywhere. Each shard's Specifications describe its own part, and are blank if one of
its tests failed. With `ExpectedTestCount` set, which is there to stop a partial run publishing half a specification, no shard writes them
(`ReportGenerator.cs:300-309`), and neither does the merge, which is the first to hold every test.

### 2.5 One project's diagram in the merged report (RUN, in Chromium)

The same ten projects, each tagging its features with its own name, merged by 5.35.2. The page was opened from a link and read once its drawing
had settled.

| Link | Drawn |
|---|---|
| `#tab=components` | 19 components, 27 connections |
| `#tab=components&tags=checkout-journey` | 5 components, 4 connections: the journey's own |
| `#tab=components&tags=orders` | 11 components, 11 connections, where the project's own report has 4 and 3 |
| The same link, with the nine `Health` features named apart | 4 components, 3 connections: Orders' own diagram |

Two things stand between that and "each project's own diagram":

- **Same-named features fold into one.** All nine projects have a `Health` feature with one scenario of one name, so the page holds one entry of
  nine rows, and a filter that shows it shows all nine projects' calls. That is #152's subject.
- **The counts are the whole run's.** The journey made one POST to Orders; its diagram says `HTTP: GET, POST - 4 calls across 4 tests`. The page
  says so above the drawing.

A diagram for each project is worth having. The whole one is drawn at every size tried, and is soon too large to read: nine services with eight
dependencies each make 37 components and 81 connections on 4,332 by 2,537 pixels, and thirty make 121 and 270 on 12,766 by 6,622.

### 2.6 Real suites (RUN)

Two of the repository's CI preview suites, xUnit v3 and LightBDD, taken from the run of `895980fe`. Each run's own page was compared with the page
5.35.2 merges from that run's file alone. The diagram sources are the same but for line ends. What differs is the History tab, which a merge
fills with `--history`, and the run's length: `466ms` reads `1s` and `386ms` reads `0ms`, because the data file writes the start and end in
whole seconds. Neither suite has a parameterised test or a scenario without calls, so neither shows §2.3.

### 2.7 Where a merge's CI summary sends diagrams (RUN)

A job summary cannot draw a diagram, so `CiSummary.md` shows each as a picture from a PlantUML server, with the diagram's source encoded in the
address. A run asks the server `PlantUmlServerBaseUrl` names. `kronikol merge --ci-summary` asks the default's (READ `MergedRunOutputs.cs:178-180`):

| | Address in the summary |
|---|---|
| The run, with `PlantUmlServerBaseUrl = "https://plantuml.corp.example"` | `https://plantuml.corp.example/svg/<source>` |
| The merge of its file | `https://plantuml.com/plantuml/svg/<source>` |

A project that runs its own server because its bodies must not leave the building has them sent to plantuml.com when the summary is shown. The merge
has no flag for it. It takes `--ci-summary` to happen, and the first ten diagrams are affected. The addresses were read in the written summary; no
summary was shown on GitHub for this.

## 3. Root cause (READ)

A report is three decisions. A merge was given the first and left to guess the other two.

| Decision | A run | A merge |
|---|---|---|
| **What the pages hold** | Its features, calls, diagrams, flows | The same, from the file, but for the objects a test was given (§2.3) |
| **What they look like** | `ReportConfigurationOptions` | Nothing. The file records what six options said, each under a key of its own (`suite`, `wholeTestVisualization`, `serviceId`, `parties`, `shapeTemplates`, and the payload form). The command builds the defaults twice |
| **Which files stand beside them** | The output list in `ReportGenerator.cs:535-720` | A second list in `MergedRunOutputs.cs:47-206`, copied from the first by hand |

The second row has a fault of its own inside it. `GenerateHtmlReportCore` has 52 parameters, 44 of them with a default
(`ReportGenerator.cs:1458-1509`). A run's call names nearly all. The merge's names 32 (`MergeableReportRenderer.cs:93-141`), and a parameter
nobody passed compiles.

So the gaps come back. Each of these was missing from a merge until somebody noticed, and each was closed alone: the digest, the agent files and
the schema (3.6.0), the diagnostics (4.6.0), the background calls (4.7.3), `DependencyColors` (4.14.10). `query.cs` (3.32.0) and the service card
(5.22.0) were remembered, and added twice. The work of 3.6.0 began from a list of what a merge did not write. The list had eight outputs, and not
the three #153 names.

## 4. Options

| | For | Against |
|---|---|---|
| A. `--options <file>` alone (the issue's) | Small. One place to say what the merged report looks like | Every team writes in JSON what its projects say in C#, and keeps the two in step. A sharded suite, whose shards all agree, must do it too |
| B. The file says it (R2) | No configuration. Follows what the merge does for the suite, the service id, the environment and the templates: kept where every report agrees | A new key in the mergeable file. Projects that differ need A as well |
| C. The merge loads the test project's own options from its assembly | Everything, delegates included | Runs test code in the merge job, which has no build of it |
| D. A flag per setting | Plain | 38 of them. `TOGGLE_DEFAULTS_PLAN` settled on no flags for the toggles |

**B, with A as the last word over it.** They share one form: what a run writes into its file is what `--report-options` reads. Playwright's
`merge-reports` has the same pair: what tells runs apart travels in the blob report (`tag`), and `--config` says what the merged report looks
like, which "can differ from the one used during the creation of blob reports".

#111 asks for the same file on `kronikol ingest`, by that name (Q5).

## 5. R1, a patch: one place turns options into a page

1. **`ReportGenerator.WritePage(content, options, specifications)`.** The mapping from options to the page's 52 parameters is written once, for the
   run report and the Specifications page, and a run and a merge both call it. `content` is what the page holds, and every member of it is
   `required`: whoever makes one says each, and one added later does not compile until both do.
2. **`Render` obeys its options**: the sixteen of §2.2, `ParticipantFilter` over the merged relationships, and the title a run takes from its
   options when no `title` is given.
3. **A merge still draws in the browser**, whatever `PlantUmlRendering` says, since it holds each diagram's source and not its picture. The doc
   comment says so.
4. **The line for a scenario without calls** is for one of which the file holds no call. A shard written before 3.1.0 (`kronikolVersion`) holds none
   at all: there a diagram counts as proof of some.
5. **The table that was drawn twice**: the merge's reader keeps what the file says. `ingest` draws the same pair from a copy of its own
   (`FeatureSynthesizer.cs:222`) and keeps it: past `MaxParameterColumns` the second table is the only one with the columns (§10.2).
6. **The Background calls table** is named by the rules the merged file carries.
7. **A run leaves the caller's options as it found them.** Today it switches the Specifications off in the object it was given when it sees fewer
   tests than `ExpectedTestCount` (`ReportGenerator.cs:300-309`), so a second, complete report written with that object has none (RUN). It works on a
   copy.

A run's own pages do not change: under all 92 settings of the probe, both of its pages are the same, byte for byte, as 5.35.2's (RUN, prototype).

**Behaviour changes, for the changelog.** A caller of `Render` or `MergeFilesToHtml` who passes options sees them all obeyed. A caller who passes
none, and the command, see the line, and one table where there were two.

## 6. R2, a minor: a merge draws as its runs did

### 6.1 The key

A root key of every mergeable file, `reportOptions`: how the run's report looked, by the options' own names in camelCase, each only where it is not at
its default. The standard data file does not change.

```jsonc
"reportOptions": {
  "recordedBy": "5.37.0",
  "testRunReportTitle": "Shop acceptance tests",
  "specificationsTitle": "What the shop does",
  "componentDiagramOptions": { "title": "The shop's services" },
  "notePayloadFormat": "Json",
  "testRunReportToggleDefaults": { "featuresExpanded": true },
  "plantUmlServerBaseUrl": "https://plantuml.corp.example",
  "expectedTestCount": 412
}
```

- **`recordedBy` is always there.** It tells a run that set nothing from a file that cannot say. It also says whose defaults the unnamed options have:
  a later release that changes a default adds the old one to a small table, and a fact with every default in it fails until it does.
- **What travels (38 options):** what a page or the CI summary looks like, and the outputs a run has to ask for (`Specifications.md`,
  `ctrf-report.json`).
- **What does not, though JSON could hold it (12):**
  - **The switches of the outputs a run writes by default.** A shard told to write its data file alone, or no Specifications of its part, says nothing
    of what the merge is for.
  - **`EmbedHistoryInReport` and `ShowHistorySection`.** Whoever gives `--history` wants to see it.
  - **The names of files.** A file somebody else wrote does not decide where a merge writes.
- **`expectedTestCount` is the answer of the delegate.** `ParticipantFilter` need not travel, since the file's relationships are already filtered by
  it. `RelationshipLabelFormatter` cannot, and the wiki says so.
- **An empty string stands for a null** in `htmlSpecificationsCustomStyleSheet`, whose default is not null. A `.krkl` leaves nulls out.
- **Format version 1 stays.** 5.35.2's `merge` and `query` read such a file and pass over the key (RUN).

Appendix A gives every one of the 132 options a place, and a fact holds the lists to the class by reflection.

### 6.2 What a merge does with them

1. **Agreed, option by option**, by the reports that can say: every one of them has it at the same value, or it is at its default. A report from an
   older Kronikol votes neither way. A title nobody agreed on is no title: one agreed colour must not bring in the default title beside it.
2. **`--report-options <file>`** over that, in the same shape. It may set the twelve as well. Anything it does not know, a wrong value and a file
   that is no object are refused with exit 2, by name, before a report is read.
3. **`-t`** over both, for the title.
4. **The merged file says what its page was drawn with**, the flags included, so a merge of it draws the same.
5. **What the reports differ on is said**, on the merge's own output, where the person who can act on it is reading:
   `The reports differ on 3 report options, left at their defaults: componentDiagramOptions.title, specificationsTitle, testRunReportTitle. Set
   one with --report-options.` No diagnostic in the report: nine projects have nine titles, and nothing is wrong with that.
6. **The picture server is never a default nobody chose.** Where reports name different ones, the CI summary has no pictures, and says why. (The
   prototype leaves them out, and says only that the reports differ.)
7. **A value is checked where it is read, as a page checks it**: the range of `payloadScrollLines`, an enum's members by name. From a report, what
   this build does not know is passed over.

For the library, `MergeableReport.RunOptions()` returns them as `ReportConfigurationOptions`, to change and pass on. `Render` and
`MergeFilesToHtml` use them where `options` is null.

**Behaviour change, for the changelog.** A sharded suite that sets a title, a logo or a start state sees it on its merged report from the first run
that writes the key.

## 7. R3, a minor: a merge writes what a run writes

- **`Specifications.html`, `Specifications.yml`** (or `.json`, `.xml`) and **`ComponentDiagram.html`**, always, and `Specifications.md` and
  `ctrf-report.json` where the runs agree on them. `--no-specifications` and `--no-component-diagram` leave them out; the second is `ingest`'s flag.
- **Never over a file this merge read or wrote.** `-o Specifications.html` would otherwise end as an empty report. The page is left out, and the merge
  says so. Anything else of those names is replaced, as `Failures.md` is today: `merge Reports -o Reports/Combined.html` puts the merge's
  Specifications in place of that run's own.
- **After the CI summary, one at a time, and each on its own.** What says how the run went is on disk first. An output that fails for any reason,
  memory included, costs that file, as in a run; today a merge survives three kinds of exception (`MergedRunOutputs.cs:60`). On 1,200 scenarios (66 MB
  of JSON) they cost a fifth more processor time (14.8 s against 12.1) and 3% more memory at the peak (RUN, prototype).
- **Blank where the runs could not vouch.** A run leaves its Specifications empty when a test failed, and when a result is a default and no verdict
  (`ReportGenerator.cs:7063`): a test that never ended, or every test of an xUnit v2 suite without Kronikol's framework. The file writes such a
  result as `Passed`. It gains `resultDefaulted` on the scenario, as it has `notATest`. In an older file the `ResultDefaulted` diagnostic says it for
  all. The merge says why the page is blank, as `ingest` does (Q4).
- **None of a part of a suite.** Where a suite says how many tests it has, a merge that holds fewer writes none, and says
  `Shop.Tests: 9 of 12 tests`. It counts a suite at a time, each against its own number, and a scenario once however many reports ran it: a shard and
  its re-run are not two shards.
- **Each scenario once.** One that two shards ran is described once.
- **The component diagram's page is drawn from the merged relationships**, not counted again from the calls, which would undo each run's filter.
- **`--no-json` still means the report alone.**
- **A guard:** one shard's merge writes the files its run wrote, but for a short list with reasons (`Run.json`, `History.run.json`). It would
  have caught the gaps of §3.

## 8. R4, a minor, after #152: a diagram for each suite

#152's plan gives each feature its suite, under `suite`, and in its second release a Suite row in the filter card with `suites=` in the address.
With that the merged report draws any suite's diagram from a link, and R4 adds nothing there. What R4 adds is the page that can be read without
filters, and the counts:

- **Relationships keep their suite.** In a report of several suites a row of `componentRelationships` has `suite`, as a feature does, and one row
  stands for one suite's calls. An older merge sums them to what it reads today. The schema's row is closed and has to be opened
  (`ReportGenerator.cs:7948`).
- **`ComponentDiagram.html` of several suites** has the whole diagram, then one for each suite, headed by its name and with its own counts.
- **Reports that name no suite** are one unnamed group, so where none does the page is as in R3. That is every `WebApplicationFactory` suite until
  #194 is fixed.
- **Parties follow the same rule (Q6).** Two projects that stub each other declare `Orders API` once as the service under test and once as a
  double. A merge records two `PartyDisagreement`s and leaves the kind unknown (RUN, in #152's harness, case `parties`).

## 9. What stays as it is

- **The columns of an object argument (§2.3)** need the values in the file, which holds a text for each. That is a change of format with a design of
  its own: an issue, not a stage here.
- **The whole diagram has one "Caller"** where every project left the name at its default. A project that wants its own sets `CallerName` on its
  trackers. Splitting it by suite would draw ten people on a diagram of nine services.
- **The Filtered view's counts** are the whole run's, and the page says so. Counting them in the page needs each scenario's calls for each
  connection, and the label's wrapping and cutting again in JavaScript. A single run would gain as much, so it belongs to neither issue.
- **A merge has no renderer.** Runs drawn by `NodeJs`, `Local` or `Server` merge into a page the browser draws, which needs the engine from the
  CDN. The wiki's page will say it.
- **A failed shard beside its passing re-run** leaves the merged report red, as now, and so the Specifications blank.
- **History's options** are #231's, which carries them beside the run's line. **What is uploaded, and how,** is the job's.
- **The run's length in whole seconds** (§2.6): the data file's own format, read by others.
- **Relationships of a scenario the merge drops** are still counted. #231's R1 takes them off.

## 10. The prototype

[`prototype.diff`](MERGE_AS_ONE_RUN_PLAN.harness/prototype.diff), on `895980fe`: R1 but for the old shards of its item 4, R2 but for the table of
changed defaults, R3 but for the two `--no-` flags and the guard. Never committed to `src/`.

### 10.1 What it does (RUN)

| Check | 5.35.2 | Prototype |
|---|---|---|
| Settings of §2.2 that `Render` keeps when given them | 51 of 67 | 67. For three of them, all of internal flow, the page stores its whole-test flows another way than the run's |
| A run's own report and Specifications pages under 92 settings | | The same as 5.35.2's, all 184 |
| `ParticipantFilter` given to `Render` alone | 5 components, 4 connections, and no Filtered control | 4 and 3, with it, as the filtered run has |
| Ten projects merged (§2.1) | 9 files | 12, all a run writes but `Run.json` and the history fragment. It names the three titles the projects differ on |
| One suite in four shards with `ExpectedTestCount`, no flags | No Specifications, default titles, no logo | `Specifications.yml` and `ComponentDiagram.html` the same bytes as one run of the whole suite, given the shards in the run's order (another order lists the diagram's lines in another) |
| Three of the four shards | Nothing said | `Specifications not written: Shop.Tests: 9 of 12 tests.` |
| A merge of three shards, merged with the fourth | | The same `Specifications.yml` as one merge |
| An options file with a misspelt name and a wrong value | | Both named, exit 2, nothing written |
| A file that carries `reportOptions`, read by 5.35.2 | Merges and answers `query` as before | |

**The existing facts (RUN).** On the prototype the merge suite (288), the tool's (1,432), the component diagram's (188), ingest's (514), internal
flow's (291), the parties' (146) and history's (474) pass. So does the report suite (3,103): three of its facts failed on the schema, and pass
since the prototype extends it. No fact had to change. The Playwright suites and the other test projects were not run.

### 10.2 What broke the first design

An independent reviewer was given the plan and the prototype and asked to break them. Fifteen findings, each checked here before it was used.
`probes/cases.ps1` holds ten of them as cases.

| The first design | What happened | Now |
|---|---|---|
| Followed every switch the runs agreed on | Shards that write only their data file merged into two files, with no Components tab | An "off" does not travel (§6.1) |
| Took a merge for one suite, and counted rows | A shard and its re-run stood in for a missing shard. Two half-run projects published Specifications | A suite at a time, a scenario once (§7) |
| Blanked the Specifications on a failure alone | A run that left them blank for want of a verdict merged into full ones | `resultDefaulted` (§7) |
| Wrote its files wherever their names led | `-o Specifications.html` ended as an empty report, and a file name from a shard could overwrite `CLAUDE.md` or an input | Never over what the merge read or wrote; no names from a shard |
| Left the picture server out | §2.7 stayed | It travels, and no default stands in for two (§6.2) |
| Survived three kinds of exception | An ANSI code in a step ended an XML merge without its pointer | Any exception costs one file |
| Made the component options to hold one agreed colour | The report was titled `Component Diagram - Test Run Report` | No title nobody agreed on |
| Took a file without the key for one at the defaults | One report from an older library reset everything | It does not vote |
| Kept `-t` and the options file out of the merged file | The next merge forgot them | The file says what its page was drawn with |
| Dropped `ingest`'s second table, then the page's | Outlines of more than ten columns lost them all; six existing facts failed | Both stay; only the reader changes |

The other five: the object arguments and the background calls of §2.3, the caller's options (§5, item 7), the order of the diagram's lines, and
smaller errors of fact in the plan.

## 11. Tests (red first, on 5.35.2)

### 11.1 R1

| | Fact |
|---|---|
| T1 | With every page option away from its default at once, a run's page and the page `Render` draws from its file with the same options are the same, element by element, but for the stored form of the whole-test flows |
| T2 | The same with every option at its default. Red on the line and the table |
| T3 | `ParticipantFilter` over unfiltered shards gives the diagram and the Filtered control the filtered run has |
| T4 | A merged scenario without calls says so. One with calls and no diagram does not (`MergedJsonOutputTests.cs:254`, today's fact). One with a diagram, from a shard before 3.1.0, does not |
| T5 | One table for a parameterised test in a merge; two where the run wrote flattened values |
| T6 | `EmbedInTestRunReport = false` and `GenerateComponentDiagram = false` leave no Components tab and no diagram source |
| T7 | The merged Background calls table has the rows the run's has under `HistoryShapeTemplates` |
| T8 | One options object writes a part of a suite and then the whole: the second has its Specifications |
| T9 | Playwright: a merged report with a logo, custom CSS and step numbers paints them |

### 11.2 R2

| | Fact |
|---|---|
| T10 | Every option of the three classes is in exactly one list of Appendix A (reflection), and every default is the one the golden list has |
| T11 | T1 through the command with no flags: the merge of a run's file is that run's page |
| T12 | One report differs on one option: that option is at its default, the others kept, and the output names it |
| T13 | `--report-options` beats the reports, `-t` and `--history` beat both. An unknown name, a wrong value, a number out of range, a null, an array and a missing file are exit 2 with nothing written |
| T14 | `merge(merge(a, b), c)` has the options of `merge(a, b, c)`, and what `-t` and the options file set |
| T15 | A standard data file has the bytes it had; a mergeable one at the defaults gains `recordedBy` alone |
| T16 | One report without the key among three: the other two decide |
| T17 | A null stylesheet survives a `.krkl` |
| T18 | From a report, an option, an enum member or a number this build does not know is passed over |
| T19 | A file with every option set passes its own schema |
| T20 | Reports that agree on a diagram colour and not on its title: the report is titled as if neither had one |
| T21 | A CI summary asks the server its runs named; two that differ leave it without pictures; never plantuml.com unless a run left it at the default |
| T22 | Shards told to write their data file alone merge into every file |

### 11.3 R3

| | Fact |
|---|---|
| T30 | One shard's merge writes the files its run wrote, but for the listed ones |
| T31 | A suite run whole and the same suite over four shards, merged: `Specifications.yml` is the same bytes, the component diagram has the same components and connections, and the Specifications page the same elements |
| T32 | A failing shard, and a result that is a default, blank them; from an older file its diagnostic does. The output says why |
| T33 | A suite short of its count writes none, and is named with both numbers: a missing shard, a shard beside its re-run, one of two suites. A suite without a count is not judged |
| T34 | A scenario two shards ran is described once; a report's own rows of one id all are |
| T35 | `-o Specifications.html`, `-o ComponentDiagram.html`, and an input of such a name: that page is left out and said, and the report stands |
| T36 | An output that throws anything costs that file, and the merge still ends with its pointer and exit 0 |
| T37 | The two `--no-` flags: none. `--no-json`: the report alone |
| T38 | Playwright: a merged `Specifications.html` opens and draws its diagrams |
| T39 | `Specifications.json` names no version at its root: #154's sweep would take it for a report, and the merge would fail |

### 11.4 R4

| | Fact |
|---|---|
| T40 | Two suites calling one service: a row each, summed by the whole diagram, apart in their own |
| T41 | 5.35.2 reads the new file and sums to the same whole (harness) |
| T42 | Unnamed reports: one group, and the bytes of R3 |
| T43 | Playwright: the page draws the whole and each suite |

Each fix is also checked by taking it out again: the fact that holds it must fail.

## 12. Records

- **Changelog:** R1 names the options `Render` now obeys and what changes on a merged page. R2 and R3 say what appears without being asked for.
- **Wiki:** `Merging-Parallel-Reports` (what a merge takes from its runs, `--report-options` with the example of §6.1, the Specifications, one
  project's diagram by a link; lines 3, 92-130 and 357 claim more than is true today), `Report-Configuration` (which options travel),
  `Component-Diagrams` (the filter in a merge, a page per suite), `Generated-Reports`, `CI-Artifact-Upload` (the solution of several projects),
  `API-Reference`.
- **Schema:** `reportOptions` in `TestRunReport.schema.json`, its members open, and `resultDefaulted` on a scenario.
- **The recipes:** the wiki's merge job lists its files by name, so R3 adds the three.
- **Kronikol4J:** a ledger entry for each release. The port has a merge of its own.
- **Doc comments:** `MergeableReportRenderer.Render` lists what its options influence, and is out of date after R1.
- **`PLANS_STATUS.md`** and, if it is green-lit, a row in `ROADMAP.md`.

## 13. Questions for the owner

Answered 2026-12-28, each as recommended.

| | Question | Recommendation |
|---|---|---|
| Q1 | R1 makes `Render` obey options it ignored, so a library caller's merged report can change. A patch? | **Yes.** The options were passed to be obeyed, and the changelog says so |
| Q2 | Does a merge take its runs' look without being asked? The other way is a flag, `--as-the-runs` | **Yes.** It is what "as if every test had run together" means, and nobody would find the flag |
| Q3 | Does a merge write the Specifications and `ComponentDiagram.html` without being asked? They cost a fifth more processor time (§7) | **Yes**, with `--no-specifications` for whoever does not want them |
| Q4 | One failing project blanks the Specifications of all nine. Keep the run's rule, or blank by suite? | **Keep it.** By suite is possible after #152, needs the page to say what it left out, and nobody has asked |
| Q5 | `--report-options` on `kronikol ingest` as well, which answers #111's second ask? | **Yes, in R2.** The reader and the file are the same |
| Q6 | Does R4 give the parties of several suites the same treatment as their relationships? | **Yes**, if a team has met it by then. It is a finding of #152's session, not of an issue |
| Q7 | The picture server (§2.7) waits for R2. Give it a patch of its own first: the file records `plantUmlServerBaseUrl` alone, and the merge follows it? | **Yes, before R1.** It is small, R2 keeps the key, and it is the one fault here that sends data somewhere |

## 14. Meanwhile

What a team can do on 5.35.2:

- **`--ci-summary` with a PlantUML server of your own:** leave the flag out. A failing merge still posts its short section, which has no pictures.
- **The title:** `kronikol merge -t`.
- **The look:** a file-based app of a few lines, `MergeableReportRenderer.MergeFilesToHtml(files, "Shop.html", title, options)`. It obeys the options
  the command loses, but for the 16.
- **One project's diagram:** give each project's features a tag of the project's name, and link to
  `TestRunReport.html#tab=components&tags=orders`. Features of one name in two projects still fold together (#152).
- **The Specifications of a sharded suite:** none. One job that runs the suite whole is the only source.

## 15. The neighbours

- **#152** (`MERGED_SUITES_PLAN.md`, being written in `C:/Code/Kronikol-152`): owns the suite on features, scenario ids and history across suites,
  the label and the filter. This plan owns relationships, options and files, and Q6. Its label belongs in the Specifications files R3 writes.
  Agreed with that session.
- **#154** (`MERGE_INPUTS_PLAN.md`): owns what a folder sweep reads. It takes a JSON file for a report by what its root names: `mergeableFormatVersion`,
  or `features` beside a version or `componentRelationships`. A `Specifications.json` has `features` and no version, so it is left, as long as nobody
  gives it a version (T39). Until #154 ships, one in the folder stops the next merge, as a run's own does today. A blank one holds no JSON, and a later
  sweep will name it as a shard that may be damaged.
- **#231** (`HISTORY_READING_PLAN.md`): its R1 changes `MergeRelationships`' inputs, and its R2 adds `historyRuns` with the history options, by the
  same rules as §6 (only what is not at its default, a flag wins, a disagreement falls back and is named, a report that cannot say does not vote).
  R4 is to be written over its R1, and its merge will read R3's `resultDefaulted`. Agreed with that session. Proposed to it: whichever of the two
  ships first adds the mark, that is the writer, the reader and the schema, as `prototype.diff` has them.
- **#194**: the suite of a `WebApplicationFactory` run. Without it R4 has one group.
- **#111**: Q5.

## 16. Record

### 16.1 The picture server, 5.37.1 (Q7)

On `main` at `870e20dd` (5.37.0), a patch.

- **The key** is the root key of section 6.1, with one member: `"reportOptions": { "plantUmlServerBaseUrl": "..." }`. It is written at the default too,
  and without `recordedBy`, which would say that every option not named is at its default. This release can say nothing of the others.
- **A change from section 6.2.** A report that cannot say votes neither way on how a page looks. On the server it keeps the pictures out. The wiki
  promises that a server of one's own keeps captured bodies inside, its recipe installs the newest tool beside whatever library the projects have,
  and the report that cannot say may be the one whose run named a server. So a merge of reports from before 5.37.1 has no pictures until the projects
  are upgraded, and says so in the summary and in its log. R2's `--report-options` will be the other way.
- **Where there is no picture the source stays.** The prototype left both out.
- **`MergedRunOutputs.Write` holds the rule**, and not the command, so a program that merges has it too. Its options at their default server name none.
- **An empty server names no picture**, in a run's summary as well: it wrote `![diagram](/svg/...)`.
- **A user name and password before the host are left out of the file.** It is an artifact people download, and the address in it is new.
- **Checked:** 30 cases in one new class. Of the first 28, 24 were red on 5.37.0 for the reason they state and four are controls. 27 deliberate breaks,
  each caught. `probes/server.ps1` over the build before the release: shards from it and from the published 5.37.0, each written in a process of its
  own, merged by both tools. 5.37.0 names two pictures on plantuml.com for two runs of a private server; the new tool names them on that server, in a
  merge of a merge too, and none where the runs differ or a shard is from 5.37.0, with the sources and the reason in the summary and in the log. The
  published 5.37.1 does the same (`results/server-5.37.1.txt`).

### 16.2 R1, 5.38.4: one place turns options into a page

On `main` after 5.38.3, a patch.

- **`ReportGenerator.WritePage(PageContent, options, specifications, …)`** is section 5's item 1. Every member of `PageContent` is `required`, and a
  fact reads the call and fails when a parameter of the page writer is not in it.
- **A change from item 4.** The diagram decides, and not the file's `kronikolVersion`: one that draws a call is proof of a call. Shards written
  before 3.29.0 with internal-flow tracking off have diagrams and no calls too, and their version is above 3.1.0.
- **The rows of a table** go by the same rule, so a row with calls and no diagram does not say it made none.
- **Options are left as they were by a merge as well**, which wrote its colours into the caller's component options.
- **A run's own pages did not change**: both pages under 92 settings have the bytes they had (`probes/parity`, `hash`). The two builds must write to
  one folder, as the Diagnostics tab prints its path.
- **Checked:** 64 cases in one new class, and a browser fact. 50 deliberate breaks: 45 caught, and five that change nothing, as a Specifications page
  keeps the run's data off itself, a merged component diagram has no link to a flow, and the note format reaches a page with the start states. The
  breaks showed facts that proved nothing: a rule for the background calls that says what the built-in rules say, a filter that named no caller, and
  every "this option changes the page", as two runs told the same differed by their random ids.
- **Left, for an issue:** a table of rows says of a row without calls that it made none only where another row has a diagram, and never where the
  row's own diagram has step bars alone. A plain scenario says it in both cases. It is so on a run's page, and this release changes none.

### 16.3 R2, 5.41.0: a merge draws as its runs did

On `main` after 5.40.1, a minor.

- **The key** is section 6.1's, over the one 5.37.1 began. A file without `recordedBy` (5.37.1 to 5.40.1) says the server alone, and nothing of the rest.
- **The server keeps 5.37.1's rule** (16.1): one report that cannot say keeps the pictures out, where on every other option it votes neither way.
  `plantUmlServerBaseUrl` in an options file is the merged report's server from then on, the public one included.
- **What was given is recorded, and not what the run made of it.** A run that holds a part of its tests switches the Specifications off for itself; its
  file says what was asked for. `ExpectedTestCount` is asked once.
- **An options file is refused whole**, with everything wrong in it named, what each option takes, and the likeliest name for a misspelt one.
- **The merge names no option of the Specifications or of the CTRF report among those the reports differ on**, until R3 writes those files.
- **Found on the way:** each fact of R1 gave an option to the run and to the merge. Given to the merge alone, which `--report-options` now does, one of the
  26 was half obeyed: the internal flow popups are in the file as the run's page had them, started on its tab. A merge starts them on its own page's.
- **Checked:** 167 cases in two new classes and three more in two others. 39 deliberate breaks, each caught, two of them after a fact was added for it. CI
  on this code before #152's release joined it: the core suite on Windows and Linux, the browser suites and the Release build, with one fact of 5.37.1
  corrected since, which said that a merged file whose reports name two servers has no `reportOptions` at all.


### 16.4 R3, 5.43.0: a merge writes what a run writes

On `main` after 5.42.3, a minor.

- **A scenario that ran again is marked in the merged file**, `ranAgain`, which section 7 did not have. A merged file holds both runs of a test that two
  shards ran, and a merge of that file took them for two tests of one name: described twice, and counted as the test a missing shard held.
- **A merged file says how many tests each of its suites has**, in the rows that #152 gave them (`suites[].expectedTestCount`), and how many they
  have together at the root. A merge of that file still knows which suite lacks a shard, and that the shard completes it. Two suites of 12 tests
  agreed on 12 in the merged file, so a merge of it with half of one missing would have read as complete.
- **`expectedTestCount` in a `--report-options` file** is the whole merge's, for runs that do not say how many tests there are; 0 publishes a part on
  purpose.
- **A merged report knows the files it was read from**, so nothing has to hand them to `MergedRunOutputs.Write`, and a program's merge is as safe as the
  command's. The options file and the ledger count as read.
- **Every run of a scenario is asked how it ended**, and one is described: a failed re-run beside its passing first run leaves the specifications blank.
- **A popup of internal flow on the merged Specifications page starts on that page's own tab** (16.3), so it is the run's page with every option set.
- **The history lane of the query reads the mark too** (`query history`, `history import`), agreed with #231.
- **Known limit:** two projects that name no suite are told apart by the numbers they give, and are one project where they give the same one or none.
- **Checked:** 46 cases in two new classes, eight more in two others and a browser fact. 60 deliberate breaks, each caught; two looked caught and were not, as
  the control had failed for a reason of the lab's, and their facts were made to hold what they say. 2,800 random worlds of suites, shards, re-runs, lost
  shards, copies and merges of merges agree with an answer worked out from section 7 alone, by code that knows which test each row is. One suite whole and in
  four shards: the same bytes of `Specifications.yml`, `.md` and `ComponentDiagram.html`, and the same elements of `Specifications.html`.

### 16.5 R4, 5.45.0: a diagram for each suite

On `main` after 5.44.0, a minor, over #152's 5.40.1.

- **A row for each suite** in `componentRelationships`, as section 8 has it. The report's own Components tab sums them: #152's second release filters it by suite.
- **On `ComponentDiagram.html`** the whole stands first, then each suite under its name, those that name none last, as "no suite", which is what the report calls
  them. A line at the top leads to each. The drawing is titled by its suite, as it may be saved by itself.
- **A suite's link stays where it leads.** The page draws a diagram as it comes near the window, so those above a heading are drawn after the jump and push it
  down: the link of the last of ten suites left the reader at the eighth, in Chromium, Firefox and WebKit alike (of forty: `results/landing-5.45.0.txt`). No fact had said so; a look at the finished page
  did. The heading is held until the reader moves (`suite-links-script.js`), as the report holds a landing since 5.42.1. Its address is the suite's name
  (`#suite-Orders.Tests`) and not its number, so a link that somebody keeps holds when another project is merged.
- **Not done, by Q6:** a party's kind for each suite. No team has met it. Two projects that stub each other's services still leave the kind of both unknown,
  with a `PartyDisagreement` for each: #300. Two faults of a parameterised test's table that the work turned up are filed as well: #298, an object of a class for an
  argument in a merged report, and #299, a row without calls in any report (fixed in 5.45.2).
- **Checked:** 13 facts in a new class and 13 cases in the browser. 37 deliberate breaks, each caught, ten of them after a fact was added or sharpened for them. The ten projects of 2.1
  merged: 31 rows of ten suites for 27 connections, which 5.35.2 adds up to the diagram it draws of the ten reports themselves (T41).

## Appendix A. Where each option goes

All 132 properties of `ReportConfigurationOptions` at `895980fe`, each in one list (`probes/py/classify.py` checks it). T10 holds the lists in the
product.

**Travels in `reportOptions` (38).** `TestRunReportTitle`, `FixedNameForReceivingService`, `SpecificationsTitle`, `CustomCss`, `CustomLogoHtml`,
`CustomFaviconBase64`, `HtmlSpecificationsCustomStyleSheet`, `InternalFlowPopupCustomStyleSheet`, `DependencyColors`, `ComponentDiagramOptions`,
`GroupParameterizedTests`, `MaxParameterColumns`, `TitleizeParameterNames`, `TitleWords`, `SeparateBackgroundSteps`, `CollapseRepeatedStepKeywords`,
`RenderCollapsedSubStepsOnExpand`, `TestRunReportShowStepNumbers`, `SpecificationsShowStepNumbers`, `ShowNoInteractionsMarker`,
`TestRunReportToggleDefaults`, `SpecificationsToggleDefaults`, `NotePayloadFormat`, `PayloadScrollLines`, `InternalFlowHasDataBehavior`,
`FullSearchIndex`, `LazyLoadDiagramImages`, `BrowserRenderWorkers`, `BrowserRenderCacheMegabytes`, `BrowserFragmentMaxHeight`,
`ShowScenarioHistory`, `ShowReportDiagnosticsSection`, `GenerateSpecificationsMarkdown`, `SpecificationsDataFormat`, `GenerateCtrfReport`,
`ExpectedTestCount`, `PlantUmlServerBaseUrl`, `MaxCiSummaryDiagrams`. Of `ComponentDiagramOptions`: `Title`, `EmbedInTestRunReport`,
`PlantUmlTheme`, `ArrowColorMode`, `DependencyColors`. Of the two `ReportToggleDefaults`: every member.

**The merge's alone (12):** `--report-options` may set it, no report decides it. `GenerateSpecificationsReport`, `GenerateSpecificationsData`,
`GenerateComponentDiagram`, `GenerateLabsReport`, `GenerateFailuresDigest`, `WriteAgentInstructions`, `WriteQueryScript`, `GenerateServiceCard`,
`EmbedHistoryInReport`, `ShowHistorySection`, `HtmlSpecificationsFileName`, `YamlSpecificationsFileName`.

**In the file already (35):** the diagrams, the flows, the names or a key of its own hold what they did. `RequestResponsePostProcessor`,
`RequestResponseMidProcessor`, `ExcludedHeaders`, `SeparateSetup`, `HighlightSetup`, `SetupHighlightColor`, `FocusEmphasis`, `FocusDeEmphasis`,
`PlantUmlTheme`, `SequenceDiagramArrowColors`, `SequenceDiagramParticipantColors`, `CollapseConsecutiveIdenticalCalls`, `CollapseThreshold`,
`MaxArrowsPerDiagram`, `ServiceTypeOverrides`, `GraphQlBodyFormat`, `DiagramNoteWrapWidth`, `InternalFlowTracking`, `InternalFlowSpanGranularity`,
`InternalFlowActivitySources`, `InternalFlowDiagramStyle`, `InternalFlowNoDataBehavior`, `InternalFlowShowFlameChart`,
`InternalFlowFlameChartPosition`, `WholeTestFlowVisualization`, `CapitaliseStepText`, `CapitaliseTitles`, `SuiteName`, `ServiceId`, `Parties`,
`PartiesFilePath`, `HistoryShapeTemplates`, `CompressTestRunReport`, `CompressTestRunReportPayloads`, `TestRunReportFullStepDetail`.

**The run's or the job's own (36):** where a run writes, what it uploads, what it says to its console, its history (#231). `ReportsFolderPath`,
`HtmlTestRunReportFileName`, `GenerateTestRunReport`, `GenerateTestRunReportData`, `GenerateTestRunReportSchema`, `GenerateMergeableData`,
`TestRunReportDataFormat`, `WriteRunSummaryToConsole`, `WriteCiSummary`, `WriteCiDebugSection`, `PublishCiArtifacts`, `CiArtifactName`,
`CiArtifactRetentionDays`, `ActivitySourceDiscovery`, `DiagnosticMode`, `KeepRuns`, `HistoryFilePath`, `HistoryRunId`, `HistoryWindow`,
`HistoryMinRuns`, `HistoryDurations`, `HistoryShapes`, `HistoryErrorKeys`, `HistoryFlakyRate`, `HistorySlowerBy`, `HistorySlowerMinMs`,
`HistoryAlternatingRuns`, `HistoryCountRuns`, `HistoryDegradedBy`, `HistoryPartialThreshold`, `HistoryPartialRun`, `HistoryReordered`,
`HistoryBranch`, `HistoryCompareBranch`, `GenerateHistoryFragment`, `WriteHistoryLedger`.

**A renderer a merge does not have (6).** `DiagramFormat`, `PlantUmlRendering`, `PlantUmlImageFormat`, `LocalDiagramRenderer`,
`LocalDiagramImageDirectory`, `InlineSvgRendering`.

**Read by nothing (5).** `InternalFlowDisplay`, `InternalFlowTrigger`, `InternalFlowContentStrategy`, `InternalFlowFragmentsFolderName`,
`InlineBackgroundSteps`.

## Appendix B. Harness

[`MERGE_AS_ONE_RUN_PLAN.harness/README.md`](MERGE_AS_ONE_RUN_PLAN.harness/README.md): the probes, the prototype, and every result quoted here.
