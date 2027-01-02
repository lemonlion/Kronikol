# Markers in the log plan (#137)

**Status:** ✅ **executed as 5.46.2, 2027-01-02**, on the owner's word of that day ("implement the plan in full, going with your
recommendations"), the three questions of §9 as recommended. What building it found and changed is in §12. Written 2026-12-27 at
5.35.2 (`895980fe`); sections 1 to 11 are as they were then but for what §12 names. Issue:
[#137](https://github.com/lemonlion/Kronikol/issues/137), filed 2026-10-07 at 4.6.0, closed with the release.
Harness, with the tested prototype: [`MARKERS_IN_THE_LOG_PLAN.harness/`](MARKERS_IN_THE_LOG_PLAN.harness/README.md).

Evidence labels: **RUN** (measured here by something in the harness), **READ** (in the source, `file:line` at `895980fe`) and
**ISSUE** (taken from the issue). DRG is `src/Kronikol/Reports/DiagnosticReportGenerator.cs` and RD is
`src/Kronikol/Reports/ReportDiagnostics.cs`.

A *marker* is a record Kronikol puts in the log to draw something: a step's bar, an assertion's note, the line between Setup and
Action, a fragment the suite injects. It is not a call, but it is logged as one: a request to `http://override.com`, from nobody to
nobody, that nothing ever answers.

## 1. In short

- **#137 is right, and half of it is already fixed.** Section 2 (the accessor column) was done in 4.12.1 and 4.13.0. The loudest
  part of section 1, markers listed as unpaired requests, was fixed in 5.31.0 by a commit that does not name the issue, so nobody
  closed it or said so.
- **What is left on 5.35.2 (RUN).** On Kronikol's own Reqnroll example the largest "service" on the page has no name and 154 of the
  200 entries. 18 of the 22 tests are listed under their GUID with a count of entries, and the same 18 are listed again, by name,
  as scenarios with *no* entries.
- **Two effects the issue does not mention, and they matter more.**
  - A suite whose steps are tracked and whose clients are not captures nothing, and the console says `102 log entries across 6
    test(s)`, with no warning. That line is where a user looks to see whether tracking works.
  - The page and the console give two answers about one run: 2 unpaired and 2 orphaned on the page, 1 and 1 on the console.
- **Root cause.** The page and the console each read the raw log by rules of their own, so a fix to one leaves the other (§4). Under
  that, the marker's disguise: every reader has to know to skip it. There are 39 such checks in 19 files, and five releases have
  each fixed a reader that did not.
- **#24 was this bug too, and its fix fixed nothing.** It blamed ASP.NET Core's TestServer for `override.com`. No test
  host of ASP.NET Core from 6.0 to 10.0 contains that address; Kronikol's own markers do. The false explanation is still in the
  option's documentation and on two wiki pages (§3.5).
- **The fix: one patch release.** One internal reading of the log that both the page and the console take; the ingest's count and a
  diagram's test name corrected the same way; the documentation corrected; and one fact that compares everything a run writes with
  its markers and without them, so the next reader to make this mistake fails a test.
- **Where this departs from the issue.** It suggests leaving markers out of the tables. That is right for the counts, but the page
  should say how many it left out, and a marker must stay evidence that its test ran (§5.2).
- **Proved on a prototype** (`prototype.patch`): §7.
- **Three questions for the owner**, each with a recommendation: §9.

## 2. The issue, claim by claim

| #137 says | Found |
|---|---|
| Markers have no response, and the page counts every request without one as unpaired | True until 5.31.0 (`3287826e`, 2026-11-05), which skips them there (DRG:122). The console had skipped them since 3.0.45 (2026-08-22) |
| A service with a blank name in "Entries per Service" | **Still true** (DRG:76, RUN) |
| "Entries per Test" names a test by its id when its first entry is a marker | Half fixed in 5.31.0 (DRG:92). A test with only markers still has only its id: 18 of 22 rows on the example (RUN) |
| #24 saw the same entries and put them down to TestServer; "in our case they were all markers" | They were in #24's case too (§3.5) |
| Exclude entries that have `MarkerKind` or `IsOverride*` set | `MarkerKind` cannot tell: it is `Custom` on every ordinary call, the enum's default (READ, `RequestResponseLog.cs:130`). `IsDiagramMarker` is the test |
| Exclude them from the unpaired check and both tables | Right for those. Not everywhere: an id that only markers carry is the one sign of a test that never reached the report (§5.2) |
| Section 2: the accessor column reads the first instance | Fixed in 4.12.1 and 4.13.0, as the issue's first comment says |
| Markers are 876 of 1,232 entries in one run, 2,795 of 6,621 and 11,493 of 72,885 in others (ISSUE, 5.9.1) | 71%, 42% and 16% of what the page and the console call "log entries". Nothing since has changed that count |

## 3. What was measured

### 3.1 A real suite's page (RUN)

`Example.Api.Tests.Component.ReqNRoll.xUnit3`, 22 tests, all passed, with `DiagnosticMode` on
(`results/reqnroll-example-page.txt`):

```
200 total log entries across 22 distinct test ID(s).

Entries per Service          Entries per Test (top 50)
  (blank)            154       The baked cake contains the requested milk     19
  Dessert Provider    32       ... three more named tests ...
  Cow Service          8       2ac6998c-8ad4-451b-9813-89e0c9c462ff           15
  Event broker         6       ... seventeen more GUIDs ...

⚠ 18 Scenario(s) with No Log Entries      <- the same 18, by name
```

5.31.0 made that last contradiction. It taught the list of empty scenarios to skip markers and left the table above it counting them.

### 3.2 A run that captured nothing (RUN)

Six tests with tracked steps and assertions, and no tracked client (`probe untracked`):

| | Says |
|---|---|
| In the log | 102 records, 0 calls |
| Console | `Report diagnostics: 102 log entries across 6 test(s).` No warning |
| Page | `102 total log entries across 6 distinct test ID(s).` |

The wiki sends people to this page "to confirm whether SQL tracking is working"
(`Integration-EF-Core-Relational-Extension.md`).

### 3.3 One log, two answers (RUN)

One run, with one request nobody answered, one click (a user action, a single record by design), one call that belongs to no test,
and one test that never reached the report (`probe surfaces`):

| | Console | Page |
|---|---|---|
| Unpaired requests | 1 | 2: the click is counted |
| Orphaned test ids | 1 | 2: `Unknown (unknown)` is counted, and has a section of its own above |
| Log entries | 148, of which 104 are markers | the same |

#198's session found the first two rows on its own, with a probe of its own.

### 3.4 The ingest's count (RUN)

`kronikol ingest` of a capture of 4 lines, with a tests file of 5 steps and 1 assertion, prints `Replayed 16 interaction
record(s)`. The other 12 are the markers it drew from the tests file. `IngestResult.InteractionCount` is documented as "Interaction
lines replayed into the store" (READ, `IngestPipeline.cs:350`, counted at `:663` and `:705`).

### 3.5 #24 (READ, RUN)

- At v2.28.7, the version #24 was filed on, `TestTrackingMessageHandler` itself logged a marker to `http://override.com` when a test
  left its Given steps (`InjectImplicitActionStartIfNeeded`). So the entries came with the handlers `TrackDependenciesForDiagrams()` attached, as
  the reporter saw, and were not anybody's request.
- The fix (`55ced608`, 2.28.23) made the handler ignore *requests to* `override.com`: `ExcludedHosts = ["override.com"]`. A marker
  is not a request that passes through the handler, so nothing changed.
- 27 of ASP.NET Core's test-host assemblies, 6.0.16 to 10.0.16, were searched. None contains `override.com`; all contain
  `http://localhost`. The domain is a real one: it resolves.
- The false explanation is in `TestTrackingMessageHandlerOptions.cs:81`, `TestTrackingMessageHandler.cs:153`, and the wiki's
  `HTTP-Tracking-Setup.md` and `Tracking-Dependencies.md`. The second tells readers who see these entries to upgrade to 2.28.22.

### 3.6 Every output, with the markers and without (RUN)

The same run was written twice, once from the whole log and once with the markers taken out, and every file compared. The two HTML
reports draw the markers, so they differ, and the data file differs only in the diagrams' source. The component diagram,
`Failures.md`, the history line, the CTRF file and the service card say the same either way. **Two outputs do not and should:
`DiagnosticReport.html` and the console's lines.** So the other readers are right today, and the fix is bounded. `kronikol export` is no
file of a run: it leaves markers out and counts them as skipped, as it says it does (READ, `OtlpExporter.cs:17`).

## 4. Root cause

**The direct cause: one set of rules, written twice.** DRG and RD each decide what is an entry, what is unpaired and what is an
orphan, from the same raw array. They began the same and have been fixed apart:

| Rule | Console (RD) | Page (DRG) |
|---|---|---|
| A step's bar or a boundary is not an unanswered request | 3.0.45, 2026-08-22 | 5.31.0, 2026-11-05 |
| Nor is a click | 3.0.45 | never |
| The unknown id is not an orphan | 3.17.0, 2026-09-15 | never |
| A marker is not a log entry | never | never |

**The cause under it: a marker is dressed as a call.** It has to sit in the log, because where it sits among the calls is what it
means. But it is a `RequestResponseLog` of type `Request`, with a URL, a blank service and its test's id for a name, so a reader
that does not know better counts a call. The rule "skip the markers" is written 39 times in 19 files, 11 of them spelling out its
three flags by hand. The same mistake has been fixed for: the console's warning and the data files (3.0.45), the capture files
(3.29.0, #93), scenario names after an ingest (3.29.1), internal flow (3.31.4, #100) and part of this page (5.31.0), besides #24's
attempt. No test caught any of them before it shipped.

## 5. What to do

### 5.1 Options

| | Option | Verdict |
|---|---|---|
| (a) | Skip markers in the page's tables, as the issue suggests | Fixes the page. Leaves two copies of the rules, the console's line, the ingest, and the next reader |
| **(b)** | **One reading for the page and the console, and a fact that compares a run's outputs with its markers and without** | **Recommended.** Fixes every surface found, ends the drift, and catches the next one whoever writes it |
| (c) | Give markers a type of their own, or leave them out of the public log | The cure for the disguise. It breaks `RequestAndResponseLogs`, which hosts replay into capture files, and the other readers are right today. For v6, if at all: Q3 |
| (d) | Give the marker another address | Fixes no count, and breaks the filter a user who met #24 would have written, `Uri.Host != "override.com"` |
| (e) | A source check that every reader mentions `IsDiagramMarker` | The page has mentioned it three times since 5.31.0 and is still wrong. The comparison reads the result, not the code |

### 5.2 What a marker still counts for

Leaving markers out everywhere would lose two true findings, so these keep reading the whole log:

- **An orphaned test id.** A test that ran its steps and never reached the report may have logged nothing else. The page lists its
  id with "(diagram markers only)" in place of repeating the id as a name.
- **"Logs were recorded but no test contexts were provided."** A step's bar is as good a sign as a call that tests ran.

And the page and the console say how many they left out. Otherwise the count falls from 200 to 46 on upgrade without a word, and a
suite with only its steps tracked reads as if nothing at all had been logged.

### 5.3 What a reader sees

| | 5.35.2 | After |
|---|---|---|
| Console, the example | `200 log entries across 22 test(s).` | `46 log entries across 4 test(s), and 85 diagram markers.` |
| Console, nothing captured | `102 log entries across 6 test(s).` | `0 log entries across 0 test(s), and 54 diagram markers.` |
| Page, under the total | | `Not counted: 85 diagram markers (69 step bars, 16 Setup/Action boundaries). They are logged to draw the diagrams and are not calls.` |
| Page, the tables | a blank service, tests by GUID | services and tests with calls only |
| Ingest | `Replayed 16 interaction record(s)` | `Replayed 4 interaction record(s)` |

A run with no markers keeps both of its total lines as they are.

## 6. The change

One release, a **patch**: bug fixes, no new public member, no option. The prototype holds S1 to S5.

| Step | What | Where |
|---|---|---|
| S1 | `LogSummary`, internal: the entries, how many tests they name, the markers by kind (a bar's two records are one marker), the unpaired requests, the orphans, the scenarios with no entries | new `Reports/LogSummary.cs` |
| S2 | The page and the console take it; RD's own `CountUnpairedRequests` goes. "Names no scenario" becomes one method that `OrphanedCalls` uses too, a third copy of that rule | DRG:71-160, RD:40-71 and 125-138, `OrphanedCalls.cs:29` |
| S3 | The readers beside them: `IngestResult.InteractionCount`, and a diagram's test name, which is the test's id when a bar comes first (`PlantUmlForTest.TestName`, public) | `IngestPipeline.cs:663,705`, `PlantUmlCreator.cs:173`, `DefaultDiagramsFetcher.cs:180` |
| S4 | The 11 hand-written checks read `IsDiagramMarker`. No behaviour change, and the step to drop if it meets another release's edits | the component diagram's two files, `PlantUmlCreator`, `SequenceCollapser`, `ReportGenerator.cs:2744` |
| S5 | What `override.com` is, said truly in the option's documentation and the handler's comment. The default stays: changing one is a major bump, and it does no harm | `TestTrackingMessageHandlerOptions.cs:79-84`, `TestTrackingMessageHandler.cs:153` |
| S6 | Wiki, changelog, Kronikol4J's ledger, the issues | §8 |

The prototype's comments say "5.35.3" where the release's number goes. Other releases are in flight, so it is whatever is free on
the day.

## 7. Tests and proofs

### 7.1 The facts, red first

`tests/Kronikol.Tests/Reports/MarkersAreNotCallsTests.cs`, in the prototype:

| Fact | Holds |
|---|---|
| The page counts the calls and says how many markers it left out | §3.1 |
| The page's own numbers add up | the tables sum to the total; no test is both counted and listed as empty |
| A run that captured nothing says so, however many steps it drew | §3.2 |
| The page and the console give one answer | §3.3: five numbers, read off both |
| An id that only markers carry is an orphan, and is not named by itself | §5.2 |
| A call with an empty test id is told of, and is no empty cell | §12, F3: as planned, "no orphan", it lost a true warning |
| An ingest counts the lines it replayed and not the bars it drew | §3.4 |
| A diagram's test name is a call's, and not the id its first bar carries | S3 |
| **A run says the same of its calls with its markers and without them** | §3.6: every file a run writes, byte for byte, but for five listed with their reasons. A file added later is held to it without anyone remembering to |
| A run without markers reads as it did | the control: green before and after |

Added when building: a Playwright fact, `DiagnosticPageMarkersTests`, that a real run's page paints no service without a name and does
paint the markers' line; a fact in `DocCommentPlacementTests`, that `ExcludedHosts` does not name TestServer; and those of §12.

### 7.2 Results

The table is the prototype's, on 5.35.2. What was run for the release is in §12.

| | 5.35.2's source | The prototype |
|---|---|---|
| The ten facts, with the 53 the page and the console already had | 9 of 63 fail: each of the ten but the control | 0 of 63 fail |
| The comparison fact names | `DiagnosticReport.html`, `console` | nothing |
| One log, two answers (3.3): unpaired and orphaned, console against page | 1 and 1 against 2 and 2 | 1 and 1 on both, and 44 entries, 6 tests and 55 markers on both |
| The ingest of 4 lines (3.4) | 16 | 4 |
| The same 63 with 15 more classes that already test the code the change touches (`results/neighbours-on-the-prototype.txt`) | | 0 of 733 fail |

**Not run on the prototype: the whole core suite** (12,753 tests), the end-to-end suite and a Release build. The machine had 0.4 GB of
memory left when the core suite's build was tried, so it was stopped. They come before the release (7.3).

**Would the facts notice?** Each of 22 faults was put into the prototype on its own (`results/mutations.txt`). 21 are caught. The other
changes nothing: `PartyResolver.cs:57` drops a call with a blank name by itself.

Four of the 22 put an old bug back into a reader this plan does not touch: markers drawn in the component diagram, listed as calls in
the data file (as before 3.0.45), listed in `Failures.md`, and counted in the history line. Among these 63 facts only the comparison
fails for them, and each time it names the file. That is what it is for.

**The example's page on the prototype** (`results/reqnroll-example-page-after.txt`), the same 22 tests as in 3.1, and it adds up: the
services and the tests each sum to 46, and 4 tests with calls and 18 without make 22.

```
46 total log entries across 4 distinct test ID(s).
Not counted: 85 diagram markers (69 step bars, 16 Setup/Action boundaries). They are drawn on the diagrams and are not calls.

Entries per Service          Entries per Test (top 50)
  Dessert Provider    32       Calling Create Cake Endpoint Successfully      12
  Cow Service          8       The baked cake contains the requested milk     12
  Event broker         6       The baked cake contains the requested flour    12
                               Calling Create Cake Endpoint Without Eggs      10
⚠ 18 Scenario(s) with No Log Entries
```

### 7.3 Before the release

The whole core suite, the end-to-end suite, `release.slnf` built in Release, and the Reqnroll example's page read again.

## 8. The release

Done as written here, but for what §12 says.

1. **Wiki**. `Diagnostics-and-Debugging.md`: what the counts leave out, the new line, and that a
   test id is orphaned whether calls or only markers carry it. `HTTP-Tracking-Setup.md` and `Tracking-Dependencies.md`: what
   `override.com` is, and no advice to upgrade for it. `Ingesting-From-Jest.md`'s `Replayed 32 interaction record(s)` was run again and is
   16. `Capture-Time-Redaction.md`: that a hook is handed the markers too (§10).
2. **Changelog.** It says that the numbers fall and why, that `InteractionCount` now counts what its
   documentation says, and that #24's explanation was wrong.
3. **Kronikol4J.** A ledger entry. The port has both files, and its console still counts markers and clicks as unpaired
   (`ReportDiagnostics.java:88`), which .NET fixed at 3.0.45. The page's bytes change for a run with markers, a click or an
   unattributed call.
4. **Issues:** #137 closed with what was fixed when, and the real cause put on #24.
5. **Beside it: #198**, whose plan is being written in `C:/Code/Kronikol-198`, about the same page's component table. Its prototype had
   met the same drift and shared the unpaired and orphan rules too. Settled between the two sessions on 2026-12-27: this plan owns
   those two rules, #198 has taken them out, and neither depends on which is released first. Both plans change
   `DiagnosticReportGenerator.cs`, `ReportDiagnostics.cs`, `TestTrackingMessageHandler.cs` and the wiki's
   `Diagnostics-and-Debugging.md`, on different lines (compared hunk by hunk).

## 9. Questions for the owner

Answered 2027-01-02, each as recommended.

| | Question | Recommendation |
|---|---|---|
| Q1 | The console's line gains `, and N diagram markers` on every run that draws steps. Say it there, or only on the page? | **Say it.** Without it the number drops on upgrade unexplained, and "0 log entries" beside a report full of step bars is a puzzle |
| Q2 | One release with everything, or only the two tables #137 names? | **Everything.** It is one cause, one patch, and the console's line is the one people see |
| Q3 | Should v6 keep markers out of `RequestAndResponseLogs`, or give them a type of their own? | **Write it into `V6_PLAN.md` as an open question**, with dropping `override.com` from `ExcludedHosts`' default beside it, which is safe to do then. Decide nothing now |

## 10. Found on the way, and left out

- **The page's four 50-row lists give the full number in the heading and do not say they were cut.** #161 settled that for `kronikol
  query` and the failures digest, not for this page.
- **`CaptureRedaction.Custom` is handed markers too (READ, `RequestResponseLogger.cs:66`).** A hook written as "keep only these
  services" would drop every step bar. Nobody has reported it. Its documentation and the wiki's `Capture-Time-Redaction.md` say so from
  5.46.2; the behaviour stays, since a hook may have to rewrite a bar's text.
- **Calls a test marks with `test-tracking-ignore` stay in the page's counts, as now.** They are in no report, but they were captured,
  and what was captured is what the page is about.
- **A warning when a run captured no call at all.** "0 log entries" now says it. A sentence of its own would be a new feature.
- **The page walks the log again for each scenario to find its first call** (DRG:151). On 5,000 scenarios and the issue's 72,885
  records that is 182 million records looked at, about 7 s of CPU in a Debug build, where one pass takes 16 ms (RUN,
  `results/probe-cost.txt`). S1 reads the log a fixed number of times, however many scenarios there are, so this goes as a side effect.

## 11. Risks

- **Somebody reads the console's line with a script.** `Report diagnostics: N log entries across M test(s)` keeps its words up to
  there; the full stop moves when there are markers.
- **A host shows `InteractionCount`.** Its number falls for a run with a tests file. The documentation already said what it now does.
- **The comparison fact could fail for something other than a marker.** It gives both runs one time per record, a ledger each and a
  fixed run id, and reads only the page's log sections, since the rest of that page is the process's. It passed in all
  12 fault runs it should pass in, three at a time on a machine at 100%.

## 12. Executed: what building it found

Built on 5.45.4 (`f1a38a31`), 57 commits after the prototype's base, to which the prototype applied with three conflicts.

### 12.1 Found on the way

Each has a fact that failed first.

| | Found | Done |
|---|---|---|
| F1 | **A reader newer than this plan takes a marker for a call.** `RecordedCalls` (5.42.2, #198) asks whether the log holds a record of a request that a stub answered. A marker is a request to `/` of its own address, so one drawn while a request to a service's root was in the client passed for its record, and the warning that the call is in no diagram was not said. | It leaves markers out. |
| F2 | **§3.6 compared the files of a run, and `FeatureSynthesizer.Build` is public and writes none.** Handed a store's log it named a scenario by the first record, a step's bar, which carries the test's id. | Named by a call, and by a marker where nothing else has a name. |
| F3 | **"A record with no test id is no orphan" was wrong for a run.** An ingest reports those of its capture, but a suite's own test-info fetcher can answer with an empty id too, and then the console's and the page's orphans were all that told of the calls. The prototype took them away. | Both tell of them as they did. The run's own diagnostics do now too, where `OrphanedCalls` had left it to an ingest that is not there. |
| F4 | **Runs on xUnit v2 never printed what a run prints itself.** The adapter scoped a diagnostics collector (4.11.1), which the generator takes for that of a host that prints them (4.27.2), and nothing printed them: an attachment that was lost went unsaid on the console. | The adapter hands over what it found and scopes nothing. |
| F5 | "They are drawn on the diagrams" is not so of a boundary without `SeparateSetup`. | "They are logged to draw the diagrams". |

### 12.2 Found by an independent review

An agent that was given the code, this plan and the changelog's draft, and told to break them, ran both versions beside each other on 4,000 random logs, 160 whole
runs and 18 captures. What it found, and what was done:

| | Found | Done |
|---|---|---|
| R1 | F4's fix called an internal method that had gained a parameter in four releases. A package can move ahead of another: on a newer core the adapter wrote **no report at all**, the tests passed, and only `kronikol-error.log` said why. | `CreateAdaptersReports`, whose signature stays, and a fact that holds it. |
| R2 | The prototype counted the capture's calls. A capture a .NET suite wrote has its markers among its lines, so `Replayed 4` and `8 ... dropped` no longer added up to its 16. | The count is of the capture's lines, as §7.1 says and as the ingest's other figures are. |
| R3 | The comparison fact left the two report pages out, on the ground that the data file says the same. It does not: two faults put back into the page alone were not seen. | The pages' text is compared too, beside the diagrams and the switches for what the markers draw. |
| R4 | In an ingest that keeps the process's own log, the process's calls with an empty id were left out with the capture's. | Only the capture's are. |
| R5 | The page had lost the name of a call with an empty id, and the `?` for an orphan with none. | Both are there. |
| R6 | F1's warning was silenced by a user's click as well, and by any call with a label of its own to the root of another service. | A click is no record of a call. The second was tried and taken back (R10). |
| R7 | A marker of which only the end was logged was neither an entry nor a marker. | It is one marker. |
| R8 | No fact held §5.2's second finding, that markers alone say that no test reached the report. | One does. |
| R9 | The comparison ran beside other tests. | It is in the collection that runs alone. |

It was then given the fixes, and told to break those:

| | Found | Done |
|---|---|---|
| R10 | R6's rule, that a label at a root counts only for the same host, was the review's own advice, and wrong: a stub that writes down what it answered under another name for the service, or another port, was warned of falsely in every run. What the old rule misses needs two calls at once. | 5.42.2's rule stands. |
| R11 | The comparison still let three faults through: a flame chart with a line for each marker (its run had no spans), a mergeable data file that lists markers (the option was off), and the specifications page (a failed run writes none). | Two runs, one failed and one passed, with spans and with the mergeable file, and the flows and flame charts compared. |
| R12 | An orphan whose first call had no name read `?` though a later one had it; an end and then an unrelated start were counted as one marker. | The first name there is; halves are paired in the log's order. |
| R13 | Four sentences of the changelog said more than was so. | Reworded. |

Looked at and left:

- The ingest's figures for what it could not attribute, dropped or left to another run hold a capture's markers, and a bar without a test id is reported as an
  interaction that could not be attributed. The run window's was decided (`RUN_WINDOW_PLAN.md` §3.3) and has a fact; #181, whose plan changes the others' lines,
  took them for its second release. No producer in this repository writes such a bar.
- A scenario whose only record is an override with no fragment gets an empty diagram, as before.

### 12.3 Checks

| What | Result |
|---|---|
| CI on pull request 309, three times as the change grew | 35 of 35 lanes each time: the core suite, the browser suites in Chromium, Firefox and WebKit, Windows, the Release build of every package, the template scaffolds |
| The facts with the classes round them, in the harness | 212 pass, and 27 of them fail on 5.45.4's source (`results/facts-red-on-5.45.4.txt`) |
| The browser fact on 5.45.4's source | Fails at the first painted row: a service with no name and 16 entries, where it has `Orders` and 4 |
| Deliberate breaks (`results/mutations.txt`) | 38 of 39 caught. Seven of those put an old fault back into a reader this plan does not touch, and the comparison names the file each time. The other changes nothing: `PartyResolver` drops a call with a blank name by itself |
| The Reqnroll example's page, read again (`results/reqnroll-example-page-after.txt`) | 46 entries of 4 tests and three named services, 85 markers not counted, and the other 18 tests listed once, by name |
| The wiki's Jest recipe, run again (`results/jest-recipe.txt`) | 32 replayed by the published 5.45.4 and 16 by the release, of a capture of 24 lines with 8 left out |
