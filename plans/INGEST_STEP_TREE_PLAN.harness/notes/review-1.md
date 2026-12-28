# Review 1: INGEST_STEP_TREE_PLAN.md (adversarial)

Read on 2026-11-07 against the worktree `C:/Code/Kronikol-240` at `55999241` (5.31.2). Nothing was built, run or
installed. Method:

- Every cited line re-read at `55999241` (sed/grep, read-only).
- The plan's own model (`spec/r1_rule.py`, whose `holding`/`pick` `spec/r1b_rule.py` reuses) driven **in memory**
  with `python -I` on hand-made step lists; no file written but this one.
- Python scans of `tests/Kronikol.Tests/TestData/StepWalk/` and `probes/*/interactions.ndjson`.
- Read-only: `git -C C:/Code/Kronikol.wiki show 7f72c19:<page>` for the wiki lines, and three files of the reference
  reporter under `C:/Code/sidekick-wt-routeload/tests/` (`kronikol.ts`, `fixtures.ts`, `kronikol-reporter.ts`).
- The placeholders `@@R1B@@` and `@@R1B_SUMMARY@@` were ignored.

Severity: **wrong** (the plan says something false, or its rule gives a wrong answer it claims is right),
**unsupported** (claimed without evidence that bears on it), **missing** (something the plan must say or do and does
not), **minor**.

---

## Wrong

### 1. Inclusive ends with "deepest first" hand a step's first instant to the previous step's child (§6.3 items 1-2)

The rule: windows "include both ends", a window ends at "the start of the next step at the same depth or shallower",
and a call "reads the deepest step whose window holds that time, and on a tie the one that started last". Where a
child's clipped window ends exactly where the next shallower step starts, both hold that instant and the child wins
on depth.

That happens for **every child with no `durationMs`** (§6.3 makes it "run until the next step starts", then clips it
to its parent's end, which is the next step's start), and for a child that ends in the millisecond its parent does.
The plan's own model gives it (in-memory run of `r1_rule.build_rows`/`compute_windows`/`holding`/`pick`):

| steps | call | model reads | should read |
|---|---|---|---|
| P 0 s (10 s), C level 1 at 5 s, no `durationMs`, N at 10 s | at 10 s | `0.0` (C) | `1` (N) |
| the same with C `durationMs` 5000 | at 10 s | `0.0` | `1` |
| P 0 s (10 s), C1 L1 at 2 s, G L2 at 4 s (no durations), C2 L1 at 6 s | at 6 s | `0.0.0` (G) | `0.1` (C2) |

So F7 ("a call made in the millisecond its step starts ... reads the step before") comes back one level down, and an
assertion at that instant (Q4) goes under the ended child. Probe D cannot show it: `d-bound`'s children end before
their parent does (`results/probe-5.31.x.txt:48-56`). The precedents the plan leans on resolve a shared instant to the
**later** step, not the deeper one: `CucumberFeatureMerger.FindHost` (CucumberFeatureMerger.cs:396-410, "the later
step wins"), the run window "closed ... exclusively" at the next run's start (IngestPipeline.cs:230-234), and phase
windows' latest-start rule (IngestAttribution.cs:576-578). "Windows include both ends, as every other window on ingest
does" is therefore also not accurate.

Correction: once windows are clipped they nest or touch, so "latest-started wins, equal starts by start order" already
gives the deepest step inside a window and the new step at a boundary. Or half-open ends. Add the three rows above as
facts and a mutant for "deepest first".

### 2. Every ingest stamp marked `OpenStepIsItsFlows = false` turns on the onward-call rule for the test's own calls (§6.3, §0 "onward calls included")

`ThroughTheirCalls` moves a request to the path of "the call it ran inside" when the request's stamp is not its flow's
(ReportGenerator.cs:5508-5512): any request waiting on the **same Kronikol trace** from **another caller**, preferring
one made to this caller, else the innermost (`CallItRanInside`, ReportGenerator.cs:5530-5544), whenever one path covers
the other in **either** direction (5511; `Address.PathCoveredBy`, Query/Address.cs:138-141). In-process the test's own
calls never take this rule: a flow inside its step is stamped as its flow's (StepCollector.cs:117-120 via
RequestResponseLogger.cs:91-92). The resolver's own doc names the limit: calls are told apart "unless their whole test
shares a trace" (ReportGenerator.cs:5495).

The reference Playwright lane is exactly that case. `trackingHeaders` puts one Kronikol trace per test on the browser
context (`kronikol.ts:56-61`, `traceId: identity.traceIdGuid`, caller `web`), and the `request` fixture spreads the same
headers with caller `playwright` (`fixtures.ts:145`). ProxyTap keeps an inbound trace header (ProxyTap.cs:600-601).

Under `--chronological` (records in time order, IngestPipeline.cs:1465; IngestCommand.cs:208, 573) R1 then reads:

- P 0 s to 10 s with child 0.0 2 s to 6 s; a browser call from P at 1 s answered at 7 s; a test call at 3 s inside
  0.0. The test call finds the browser call waiting, `"0.0"` is covered by `"0"`, and it reads **`0`**.
- Child 0.0 2 s to 4 s; a browser call at 3.5 s answered at 8 s; the parent's own test call at 5 s. `"0.0"` is covered
  by `"0"`, so it is **pushed down** into the ended child: **`0.0`**.

That also makes §6.3's "A call made after its caller's step ended keeps the step its window gives" false wherever the
paths nest. None of it was measured. No StepWalk fixture and no probe capture has a trace shared by two callers (scan:
0 of 174 fixtures, 0 of 13 probe captures). Probe L gives every call its own `traceId` (w3 `2032b080…`, d3
`d03c0361…`, `probes/L-ui-actions/interactions.ndjson`), so "In probe L, an onward call ... reads When by its window
and by the in-process rule alike" is reasoning, not a reading. `spec/r1b_rule.py` has no trace or onward-call logic at
all, so "the model is the executable spec" (§8.4) does not cover the rule the plan relies on for onward calls. With
shared traces, probe L's `l-sub` d3 would read `0`, not the `0.0` §10 promises.

Correction: stamp ingest calls as their flow's (the window is the evidence), or limit the ingest onward rule to
`CallItRanInside`'s service-name match (ReportGenerator.cs:5538-5539). Measure on a one-trace-per-test capture in both
orders before choosing.

### 3. "A capture that draws its own bars stays as published" (§0, §6.3) contradicts §6.1's single builder: fixture S11 moves

§6.1 changes the one tree builder for every scenario: untimed records keep their file place. A capture-bars scenario
is still read by the positional walk, which pairs the n-th bar with the n-th row (ReportGenerator.cs:5463-5474 over
`OrderedStepPaths`, 5553-5568, with `BarlessRows` null for such a test, FeatureSynthesizer.cs:212-214). Reordering its
rows changes its answers.

`store/S11-store-row-not-run` (capture bars, pinned `s0 /shop=- /check=-`, StepWalkTests.cs:421) lists "a shop" (timed),
"a step that did not run" (untimed) and "it is empty" (timed).

- Today: the untimed row sorts first, the bar "Given a shop" mismatches it, and /shop reads `-`.
- With file order: row 0 is "a shop", the bar matches, and /shop reads `0`.

So the planned fact "every fixture whose capture draws its own step bars reads exactly as on 5.31.2" (§8.2) goes red. The
model cannot see it: `spec/r1b_rule.py` gives capture-bars scenarios their pin by fiat ("the runner uses the pin";
`results/spec-r1b.txt:4, 197`), so its 109 "SAME" capture-bars lines are an assumption, not a reading.

Correction: say whether capture-bars trees keep today's order (then the builder has two orders) or move (then drop
"as published" and re-pin S11).

### 4. "Judged at the earliest timestamp of its pair, as `--phase-from-steps` judges it" breaks two pinned fixtures (§6.3 item 2)

`ApplyPhaseFromSteps` pairs by id across **all** records: the earliest timestamp of every record that carries the id
(IngestAttribution.cs:516-530). `review/F4-reused-id` and `review/H1-reused-id-chronological` reuse one
`requestResponseId` for two calls, at 110 ms in step 0 [100, 200] and at 210 ms in step 1. Judged that way both read
step 0, against the pins `/retry=0 /retry=1` (StepWalkTests.cs:307-309).

The model passes only because it pairs in listing order (`r1b_rule.pairs_of` over `r1_rule.listing_order`, which
mirrors `ByTimestamp`, r1_rule.py:478-480). No listing order exists where the plan puts the pass, before `Order`. The text
must name the rule the model uses (the latest earlier request with that id, in time order) and drop the
`--phase-from-steps` reference.

### 5. A child with no `durationMs` takes its parent's later calls and assertions; an existing pinned test moves (§6.3 item 1, §6.4, Q4)

Rule 1 runs a durationless child "until the next step starts", clipped to its parent's end. So every call the parent
makes after its last such child reads the child. §6.4's "a parent's own call after its children reads the parent (`0`)"
holds only for children with durations. Probe E's `e-nodur` has no parent call after the child, so nothing measured
this.

With Q4 it moves a test the plan does not list. `IngestPipelineTests.cs:361-364` has a level-1 child at 5.9 s with no
`durationMs` under a parent of 5.5 s plus 4.5 s, and assertions at 8 s and 9 s. Lines 403-412 pin the sub-steps as
`["The button is clicked", "✓ …", "✗ …"]`. Under R1 and Q4 both assertions go under the child (0.0.0, 0.0.1). §8.1
describes this test only as pinning "a level-1 step draws no bar and is listed as a sub-step". The model's "assertions:
(a) and (b) differ in 0" (`results/spec-r1.txt:219`, `spec-r1b.txt:201`) covers StepWalk fixtures only.

Also, `durationMs: 0` is undefined. The model treats 0 as "no duration" (`compute_windows`, `duration_ms > 0`) and runs
the step to the next one. The text says own end = `timestamp + durationMs`. Playwright writes 0 for a sub-millisecond
step, which under the model then swallows the rest of its parent.

### 6. §8.2's answer for probe C contradicts the rule, and the model never ran on the probe cases

§8.2 says probe C reads "the later step at the top level and the parent's own window when only a child overlaps".
Clipping ends `c-l1`'s sibling one at sibling two's start (4 s), so the overlap call at 5 s reads **`0.1`**, not `0`
(in-memory model run: 3 s gives 0.0, 5 s gives 0.1, 7 s gives 0.1, 10.5 s gives 1).

§8.4 says the model's "answers on every fixture and every probe case are the answers the built tool must give", but
no script in `spec/` reads a probe input (only `run_all.py:38, 62` mention probes, in comments) and `results/` holds
fixture answers only. The probe facts of §8.2 have no executable spec.

---

## Missing

### 7. Overlapping steps are not "left": R1 makes them wrong, silently (§0 "It leaves", §5.5, Q5)

For `Promise.all` over `test.step` (F23), 5.31.2 reads every call as the top-level step, which is coarse but true. R1
builds the wrong parent and confident wrong paths. In-memory model run with grand 0-100 s, parent1 (L1) 1-61 s, parent2
(L1) 2-52 s, child1 (L2, really parent1's) 10-50 s and child2 (L2) 20-40 s:

- child1 is listed under parent2.
- Calls at 15 s, 30 s and 45 s read `0.1.0`, `0.1.1` and `0.1`.
- parent1's window is clipped to 1-2 s.

There is no diagnostic. The one signal that tells concurrency from sequence (a sibling's own end running past the next
sibling's start) is exactly what clipping throws away. §5.3 reads such overlap as fixture noise; S10's is (fixed 5 ms
durations, `results/spec-r1.txt:179`), but Playwright's durations are measured. R1 needs a rule for real overlap (stop
at the parent, or warn), or §0, §5.5 and §10 should say R1 is worse than 5.31.2 for such suites.

### 8. The edit sites cannot be built in the order the plan gives (§7 "R1 edit sites", §6.1 "built by one method")

- **Bars before the pass.** The pass goes "between AddSetupBoundaries (580-587) and Order (594)", yet
  "AddDiagramMarkers (1309-1338) stamps the bars it draws", and AddDiagramMarkers runs earlier, at
  IngestPipeline.cs:579. The tree and its ids must exist before 579. A `StepMarker` record (1333-1334) keeps no link
  back to its `TestRunRecord`.
- **Rows after the replay.** Rows are made in `FeatureSynthesizer.Build` after `Replay` (IngestPipeline.cs:595 vs
  598). "Build takes the tree the stamp pass built" means Build's own selection must be shared too, not just
  `BuildStepTree`: `IsKnownEvent`, `attempts.IsEarlier`, empty test ids, and the background/own split
  (FeatureSynthesizer.cs:98-153).
- **FS:98 is missing from the edit list.** Build sorts every record by timestamp with untimed records first before
  `acc.Steps` exists (FeatureSynthesizer.cs:98). Fed from there, BuildStepTree cannot keep an untimed record "in its
  place in the file". Changing line 98 also changes which name, feature, end and status win, since each is last-wins
  (111-113, 145-151). The code map flags FS:98; the plan does not.
- **No carrier for the stamp.** Nothing names how a stamp gets from `InteractionRecord` to `RequestResponseLog`.
  `InteractionRecord` has no such member and `ToLog` sets no `OpenStep` (InteractionRecord.cs:298-363). It must
  survive `Order`'s fold `with` (IngestPipeline.cs:1458-1461), sit on a bar's opening half only (the resolver skips the
  other, ReportGenerator.cs:5452), and never be serialised. InteractionRecord.cs is not an edit site.
- **Q4 couples tree and windows.** Q4 places assertions by window, so the tree builder needs the window rule. The
  public `BuildStepTree(IEnumerable<TestRunRecord>)` then changes assertion placement too.

### 9. The Cucumber lane is inside the pass by the plan's own condition, and its ids are thrown away

The messages' markers are added to `testRecords` as timed level-0 steps (IngestPipeline.cs:548-549). AddDiagramMarkers
draws them, so `barsInCapture` (1320-1322) puts every Cucumber-owned scenario in the "tests file draws the bars" regime,
and the pass would stamp its calls. `CucumberFeatureMerger.Merge` then replaces each owned scenario with the
Cucumber-built one (CucumberFeatureMerger.cs:58-75), whose `ScenarioStep`s are a second build with no ids
(CucumberFeatureSynthesizer.cs:569-584, 630-665). Its markers also carry no `Background` flag
(`StepMarkerRecord`, 793-810), so the pass's tree is not even that scenario's shape.

The gate ignores the orphaned stamps. `ThroughTheirCalls` does not (ReportGenerator.cs:5508), so the playwright-bdd lane's
onward-call readings change unannounced. The plan must exclude Cucumber-owned scenarios, or give the Cucumber build the
same ids. "Two builders of one tree would drift" (§6.1) is exactly this lane.

### 10. F14's fact cannot be red-first on 5.31.2 and does not kill its mutant (§3 F14, §8.2, §8.4)

When `IngestPipeline.Run` runs inside the host's step on that test's own flow, `OpenStepOf` marks the host stamp as the
flow's own (StepCollector.cs:117-120). The gate drops it (no ingest ids on 5.31.2) and `ThroughTheirCalls` skips it
(5508). So F14 has no observable effect in the setup §8.2 describes, and "the onward-call rule still reads it" holds only
for a host step open on another flow.

Under R1 every timed call is stamped, and RequestResponseLogger.cs:91 consults the StepCollector only for unstamped logs.
So the fact "the ingested call reads its window's step" passes with or without the bypass, and the mutant "the replay
asking the StepCollector again" (§8.4) survives. The fact needs an unstamped record (an untimed call, or one before the
first step).

§0 lists F14 under "It also fixes, all measured", while §1 and §3 say "Not run".

### 11. Id minting: say where the counter lives and where it starts (§6.2)

- **Start at 1.** `0` is "no step's id" (StepCollector.cs:637-638, 661; rows with ordinal 0 get no id, 1051).
- **One counter.** Background and own rows need one counter, since Build builds two trees (FeatureSynthesizer.cs:192-193).
- **Collision with in-process ordinals.** With `ClearExistingLogs = false` (IngestPipeline.cs:42, 591-592), or a host
  logging while it ingests, the store holds host logs stamped from the process-wide counter (StepCollector.cs:192). Under
  an ingested test id those read against ingest ids starting at 1 and can name an ingested row. Minting from the same
  process-wide counter removes the risk and changes nothing written.
- **`latestOpen` is not load-bearing.** Every bar and every timed call is stamped, and untimed calls are listed first
  (IngestPipeline.cs:1439; `OrderAsCallTree` skips them, 1608-1609). So no ingest answer depends on `current`, and
  §6.2's "start order matters" is not why order matters.
- **The never-written fact needs a sentinel.** `StepIdentityIsNeverWrittenTests` finds a leak by a sentinel value
  (`TheId = 7654321`, StepIdentityIsNeverWrittenTests.cs:13). Ids from 1 cannot be searched for, so the ingested-run
  case needs a seeded counter.

### 12. "R1 adds no new dependence on [the two clocks]" (§10) is unsupported

Today only top-level step **starts** are compared with call times. R1 also compares every step's end (`durationMs`,
clipping) and every sub-step start, and sub-step windows of tens of milliseconds move between child, sibling and parent
under a skew that today moves nothing. Taps run in other processes or containers (producers.md §3.2). No probe has a
skew.

### 13. Other readers and side effects the plan does not name

- **Attachments.** An attachment's `step` is a top-level index (FeatureSynthesizer.cs:355-356). The F5 and F6 fixes
  re-index top-level rows, so attachments land on different rows. §11 puts attachments out of scope without saying they
  move.
- **The Background guess.** File order changes `BackgroundStepsDetector`'s input. `review/L1` gains a guessed
  Background across three scenarios (`results/spec-r1b.txt:127`). The body (§6.1, §10) says nothing of it.
- **Z8's fallback.** `position/Z8` moves `-` to `b0` by the fallback, which the model itself marks SUSPECT
  (`spec-r1b.txt:87`). File position is evidence for the tree (§6.1) but is ignored by rule 3, though an untimed own
  row sits after the ended Background row.
- **Q3 against §7.** Q3 reads a negative level as 0 "everywhere", but §7 says `BuildStepWindows` "keeps its choice of
  steps", and that choice skips `level != 0` (IngestAttribution.cs:476).
- **Scope of the bar-before-call tie.** It must not go into `ByTimestamp`, which the duplicate merger also sorts with
  (IngestPipeline.cs:1433-1442, 1142). It must not apply to capture-drawn bars (else §3 again). The order of the
  Setup/Action boundary against the bar at one instant is unstated. Ingest puts the boundary ahead (1379-1394);
  in-process draws the bar first (StepCollector.cs:278-280).
- **Text against model.** The text never says that "the record before it" for an untimed row is within the same test
  and attempt (the model does, `r1b_rule.start_order`). Nor does it say a Background row's window ends at the next row
  of either list (`r1_rule.Choices.background_windows`). Parallel workers interleave tests in one file.

### 14. Docs and version

- **Step-Tracking.md:399** (wiki `7f72c19`): "A call from `kronikol ingest` reads the top-level step, as a capture has
  no flow to read". R1 makes it false, and it is not in §7's list.
- **The skill and schema sentences** (`SKILL.md:173`, `references/commands.md:21`, ReportGenerator.cs:8296) stay false
  for capture-bars lanes, the Cucumber lane and overlapping steps, so "already what R1 makes true" needs those limits.
- **Q1** names `BuildStepTree` and `Level`'s doc. R1 also changes the public `IngestAttribution.BuildStepWindows` and
  `ApplyPhaseFromSteps` (Q8; `StepWindow.End`'s doc, IngestAttribution.cs:460) and `TestRunRecord.IsDiagramMarker`
  (Q3, TestRunRecord.cs:238-241). A patch is still right under CLAUDE.md's "bug fix that necessarily changes observable
  behaviour", but the changelog must list them.

---

## Minor

### 15. Citations and wording

- **§2 "attributes each call to a test by time (IngestPipeline.cs:573)".** By default a call carries its test id; window
  attribution is opt-in (`AttributeByTestWindow`, IngestPipeline.cs:121).
- **§2 "By position ... (ReportGenerator.cs:5458-5470)".** Lines 5458-5461 are the stamped-bar (identity) case; the walk
  is 5463-5474.
- **§5.2 / F3 "every step with no Given/When/Then keyword" gets phase `Unknown`.** `PhaseForStep` gives an unknown word
  the previous phase (IngestAttribution.cs:452-453). Only keyword-less steps with no keyworded step before them are
  `Unknown`.
- **§1 / §3 "Every case was run on 5.31.1 too".** L ran on 5.31.2 only (`results/probe-5.31.x.txt:9`).
- **§8.1 "Seven carry a level above 0, and each pins the flattened answer".** N4's calls and `labels/all` are unpinned
  (the plan says so a line later). J8 `/n=1` is the negative-level reading and Z4 `/inner=-` the orphan's, not
  flattening; J8's flattened pin is `/sb=1`.
- **§2 "level is described only in its XML doc (TestRunRecord.cs:85)".** The class doc describes it too
  (TestRunRecord.cs:17-18).
- **§6.3 "every producer that writes nested steps: the reference Playwright reporter and the Jest harness".** The Jest
  harness writes no `level` (producers.md §1).
- **§6.3 "the reference Playwright reporter already assume[s]" a step with no duration runs to the next.** It writes
  `step.duration`; the "until the next" rule is its `ui` records'.
- **§6.3 "(F-host in §3)".** The finding is F14.
- **Process.** `notes/producers.md:9` says the wiki checkout was read "after `git fetch -q`", a write to a shared
  checkout's refs. §1 discloses only the history-ledger incident.

---

## Checked and holds

- Lines: ReportGenerator.cs 5397-5488, 5436, 5439-5443, 5499-5524, 5551, 5577-5598, 5580 and 8296.
- Lines: FeatureSynthesizer.cs 409-415, 421-461, 438-448 and 192-193; TestRunRecord.cs 85, 169-170 and 237-241.
- Lines: IngestAttribution.cs 468-490, 476, 482-485 and 516-530; InteractionRecord.cs 23 and 102;
  RequestResponseLogger.cs 87-88 and 91-92.
- Lines: StepCollector.cs 105-124, 630-631 and 640-665; IngestPipeline.cs 573-599, 1309-1338, 1445-1466, 1497 and
  1610-1630; CucumberFeatureMerger.cs 14-19 and 109-116.
- Lines: StepWalkTests.cs 36-61, 200, 203, 357, 372 and 420; CHANGELOG.md:223, SKILL.md:173 and commands.md:21.
- Wiki at `7f72c19`: Step-Tracking.md:778, Ingesting-External-Captures.md:113, 114 and 837, Integration-Playwright.md:97.
- Nothing under `src/Kronikol/Ingestion` sets `CollectedId` or `OpenStep`.
- `BackgroundAttribution.Expire` is a no-op for ingested records, which carry no attribution source.
- `BackgroundStepsDetector` keeps each scenario's own rows (BackgroundStepsDetector.cs:49-53), so a guessed Background
  keeps its ids.
- Counts: 174 `tests.ndjson` fixtures; 30 `cmd.txt` probe runs; 26 capture-bars fixtures with every row ending by
  1-4 ms (first bars at 90-128 ms, first calls at 100-109 ms; "start at 90 ms" is the lowest).
- Probe answers for F1, F5-F12 and F16-F20 match `results/probe-5.31.x.txt`. F25's "3 + 1" are the four WRONG lines of
  `l-top`.
- #240's two shapes read right in `spec-r1b.txt:6-7`.
