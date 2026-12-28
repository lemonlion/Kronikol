# Review 2: INGEST_STEP_TREE_PLAN.md (second independent review)

Read on 2026-11-07 against the worktree `C:/Code/Kronikol-240` at `55999241` (5.31.2). Every `src/` file the plan cites is
unchanged at `5c6b6f39` (5.32.1); `CHANGELOG.md` is not (item 12). The wiki was read at `origin/master` `541cca4`, where the
three cited pages are byte-identical to `7f72c19`. The plan was not edited.

`<scratchpad>` below is `<scratch>`.

**Ran** (nothing built; every ingest from `<scratchpad>/review2/work` with `KRONIKOL_HISTORY=off`, read back with
`kronikol query` only, no `TestRunReport.*` opened):

- The prototype tool `proto/tool-r1` (r1.patch, Debug) and `proto/tool-baseline` (5.31.2 from source) on three cases of
  mine (`<scratchpad>/review2/cases/{bgc,assert-overlap,gap-bg}`, written by `review2/scripts/gen.py`, run by
  `review2/scripts/run.sh`) and on probe M's three runs (`review2/scripts/probe_m.py`, which compares every call with
  `expected.json`).
- The plan's model, `spec/r1e_rule.py` installed over r1d, on the same three cases, in memory (`review2/scripts/model.py`,
  `python -I -B`).
- `git apply --check prototype/r1.patch` (applies; nothing changed). Python scans of `TestData/StepWalk/`.

**Read**: every citation of §2, §5, §6 and §7, and about 30 more; `r1.patch`; `spec/r1*_rule.py`; `results/spec-r1e*.txt`,
`probe-5.31.x.txt`; `M-playwright/RESULT.md` and `NOTES.md`; `prototype/NOTES.md`; `review-1.md`; the reference reporter and
fixture (`C:/Code/sidekick-wt-routeload/tests/kronikol-reporter.ts`, `fixtures.ts`, read only).

Most severe first. Each: the plan's line, what it says, what is true, the evidence, the smallest fix.

---

## 1. The reference reporter's Background sub-steps: R1 lists them as the scenario's own first step and reads their calls as two top-level steps that ran at once (missing; real producer)

- **Plan.** §6.1 (l.236-268) builds "one tree" and never says how Background and own steps share it; §0 (l.60) "lists
  Playwright's own tree for 8 of 8 tests"; §6.3 (l.295-296) names the reference reporter as the producer of nested steps;
  Q12 (l.556) prints a line for each scenario whose steps overlap.
- **True.** Under playwright-bdd without Cucumber messages (a path the reporter is built for), a `test.step` nested in a
  Background Gherkin step is written at level 1 with no `background` flag. The walk readmits the Gherkin step by its line
  (`kronikol-reporter.ts:119-122`), walks its children with `insideHookOrFixture` false (`:160`), and `emitStep` writes
  `background: bdd?.isBg ? true : undefined` from the emitted step's own `bdd`, which is undefined for a step that is not a
  Gherkin step (`:238`). Ingest splits steps by that flag (FeatureSynthesizer.cs:133-137), and R1 stacks the two lists apart
  (r1.patch, `IngestStepTree.BuildOne`, patch l.566-567; the model's `run_case` the same), so (f) never offers the
  Background step as a parent: the child becomes an own orphan root. A Background root and an own root both have no parent,
  so `Choose` (patch l.850; model `siblings`) reads them as two top-level siblings that ran at once, and the child's call
  reads none. Q12's line would name every such scenario (inferred: the line is not built, but the pair is what
  `FindOverlaps` collects).
- **Evidence (ran).** `cases/bgc`: Background "the user is logged in" (L0, `background: true`, 0.1 s + 400 ms), its child
  "the login helper" (L1, no flag, 0.15 s + 200 ms), "When the user opens the page" (L0, 0.6 s + 300 ms); calls at 0.12, 0.2,
  0.4 and 0.7 s. True answers: `b0`, `b0.0`, `b0`, `0`.
  - tool-r1: rows `b0`, `0 The login helper`, `1 When the user opens the page`; `/bg-own=b0 /bg-child=- /bg-after=b0 /when-own=1`.
  - tool-baseline (5.31.2): the same rows; `/bg-own=- /bg-child=- /bg-after=- /when-own=1`.
  - Model: as tool-r1, `/bg-child` "two top-level rows that hold it ran at once".

  No call is worse than on 5.31.2, but the tree stays wrong (every own step numbered one too high) and R1 reports an overlap
  that is not there. Nothing measured this shape: probe G's Background child carries `background: true`
  (`probes/G-background-assertion/tests.ndjson:3`), and probe M has no Background.
- **Fix.** In §6.1: a level > 0 step goes under a Background step whose own window holds its start (when no own step does) and
  becomes a Background row; equivalently, one start-ordered pass over both lists in which a child takes its parent's
  `background`. Add the shape as a `levels/` fixture and to §8.4's real-producer gate. The reporter could also write
  `background` on a Background step's descendants (outside Kronikol, F26's kind).

## 2. The calls'-phase Setup boundary: §6.3 and §7 give opposite rules, and r1.patch builds the one §6.3 calls wrong (wrong; internal)

- **Plan.** §6.3 item 5 (l.348-350): "A boundary placed from the calls' phases keeps its place before the first Action
  call ... ranked first among its instant, it would draw a Setup call of that instant after it (prototype)". §7
  (l.419-420): `Order` puts a bar first "with a Setup boundary at the same instant first". §8.2 (l.482-483) adds a fact for
  §6.3's rule. The harness README calls r1.patch "R1 as the plan writes it".
- **True.** r1.patch's `Order` ranks every raw Phase marker of a stamped test 0 (patch l.238-239), both boundaries alike:
  §7's rule. The two boundaries are the same record (`SetupBoundary`, IngestPipeline.cs:1420-1430), inserted at index 0
  from the steps (:1394) or at the first Action request's index from the calls' phases (:1408), so `Order` cannot tell
  them apart without a mark that no edit site adds. `prototype/NOTES.md` §2 item 6: "No fact covers it". §8.2's fact would
  fail on r1.patch.
- **Fix.** §7: rank 0 only the boundary `AddSetupBoundaries` places from the steps, marked by an internal flag set at
  :1394 (add `AddSetupBoundaries`/`SetupBoundary` to the edit sites); the other keeps the calls' rank. Say in §0 or the
  README that r1.patch differs here.

## 3. Q3: J8's `/n` does not move to `2`, and Q3 still contradicts §7 on `BuildStepWindows` (wrong; internal)

- **Plan.** Q3 (l.547): "Fixture J8's `/n` moves from `1` to `2`, its own row", and "Read it as 0 everywhere,
  `BuildStepWindows` included? **Yes**". §7 (l.424-425): `BuildStepWindows` "keeps its choice of steps, the top-level
  ones".
- **True.** The spec and the prototype read J8's `/n` as none: `results/spec-r1e.txt:118`
  (`/o=0 /b=- /sb=1.0 /n=- /p=-`, and its change list "/n 2 -> - (two top-level rows that hold it ran at once)"),
  `prototype/NOTES.md:62`. `2` is R1c's answer. Q3's own last sentence and §8.2 (l.470-472) give the reason. On
  `BuildStepWindows`: its choice skips `level != 0` (IngestAttribution.cs:476), r1.patch leaves it so (NOTES §2 item 5), and
  review-1 item 13 raised the same conflict. The public `BuildStepWindows(IEnumerable<TestRunRecord>)` has no regime input,
  so "where the tests file draws the bars" needs an internal overload that takes one.
- **Fix.** Q3: "J8's `/n` moves from `1` to none: its level -1 row overlaps two top-level rows (Q12)". Then either drop
  "`BuildStepWindows` included" or list an internal overload in §7.

## 4. The assertion rule of §6.1 and Q4 is not what the model or the prototype does (wrong against the spec)

- **Plan.** §6.1 (l.262-263) and Q4 (l.548): an assertion "goes under the step a call made at its time would read (6.3), as
  an in-process assertion goes under the deepest open step".
- **True.** Model (`r1d_rule.place_assertions`) and prototype (`PlaceAssertions`, patch l.931-933) both place an assertion
  by the window rule alone and otherwise keep today's place (the last own top-level step started before it, else a
  top-level row). They skip item 3's fallback and item 2's "none at the top level":
  - **Ran,** `cases/assert-overlap` (Top A 0.1 s + 400 ms, Top B 0.2 s + 500 ms, an assertion and a call at 0.3 s): the call
    reads `-` while the assertion is listed `1.0`, under Top B, a step it may not have run in. That is against "R1 never
    names a deep step it cannot be sure of" (l.337). tool-r1 and the model agree.
  - **Ran,** `cases/gap-bg` (Background 0.1 s + 100 ms, an assertion and a call at 0.3 s, own step at 0.4 s): the call reads
    `b0` by the fallback, and the assertion becomes own row `0`, pushing the step to `1`. The text would put it at `b0.0`.

  The in-process analogy does not hold either: an in-process assertion with nothing open is not listed at all
  (`AddAssertionSubStep`, StepCollector.cs:756-758), while a call reads `LastTopLevel` (:663).
- **Fix.** Write the rule as built ("the step whose window holds its time by items 1 and 2, else today's place"), and decide
  the top-level overlap case. A top-level row would match the calls, and changing it changes the model and the prototype.

## 5. F14's fact: its in-flight half cannot go red as written, and the `NoteCall` mutant survives the `OpenStep` fact (unsupported)

- **Plan.** §8.2 (l.489-492): "The replayed record carries no host step, and the host step holds no ingested call in
  flight. Red on 5.31.2 and on R1 with the replay still asking, green on R1 (prototype, `IngestHostStepTests`)". §8.4
  (l.532-533) counts "the replay noting its calls under the host's step" as a mutation a named fact kills.
- **True.** The prototype's fact checks `OpenStep` alone (patch l.1113-1115); the in-flight half was never run. A response
  removes its request's entry (StepCollector.cs:552-555). The fact's input answers every call, and each call is its own
  trace (no `traceId`, so the trace is the pair id, InteractionRecord.cs:307). After the ingest nothing is left in flight on
  5.31.2 either. NOTES' "asking" column reverted asking and noting together. A mutant that calls `NoteCall` alone leaves
  `OpenStep` untouched, since R1's stamps are set before `Log`, so the `OpenStep` fact passes.
- **Fix.** Give the fact a request that is never answered, such as a `kind: ui` record (a Request with no Response). Then
  assert that the host state's `CallsInFlight` holds none of the ingest's request ids, and run the `NoteCall`-only mutant.

## 6. F13: "Only CHANGELOG.md:223 says ingest stays at the top level" is false, and Q1 leaves that evidence out (wrong)

- **Plan.** F13 (l.148). Q1 (l.545) recommends a patch because "the wiki calls `level` the nesting depth"; §7 (l.402-404)
  calls the XML docs "the one reason to read it as more".
- **True.** The wiki says so twice. `Ingesting-External-Captures.md:113`: "A call made in a nested step reads its top-level
  step ... as a capture has no flow to read (#240)". `Step-Tracking.md:399`: "A call from `kronikol ingest` reads the
  top-level step". The plan's own §7 (l.429) cites :399 for this, and so does `producers.md` §8 item 1. Q1 does not weigh
  that today's reading is documented as current behaviour (these two lines and CHANGELOG.md:223). Nor does it weigh
  5.30.0's precedent: "The minor part moves ... a call names its sub-step, which a reader could not get before"
  (CHANGELOG.md:192-193). A patch can still be the answer.
- **Fix.** F13: "Only CHANGELOG.md:223 and the wiki's IEC:113 and ST:399 say ingest stays at the top level". Q1: give the
  owner both sides.

## 7. F25 is claimed fixed and has no fact (missing)

- **Plan.** §0 (l.42) lists F25 among the measured fixes. §8.2 (l.456-462) moves probes B to K and probe M into fixtures.
- **True.** Probe L is the only evidence for F25, and nothing in §8.2 or §8.4 pins it. The default call-tree order around
  UI actions goes untested.
- **Fix.** Move probe L (`l-top`, `l-sub`, default and `--chronological`) into `levels/` with `spec-r1e-probes.txt`'s
  answers.

## 8. Probe M has no browser: the half-open rationale and "none wrong" miss the reference lane's main traffic (unsupported; real producer)

- **Plan.** §6.3 (l.322-323): "A step awaits its own calls, so their requests reach the capture before it ends". §0
  (l.59-60) and §8.4 (l.514-520): on probe M, none wrong.
- **True.** Probe M ran "its fixture minus the browser ... `request` fixture only" (`RESULT.md:10-11`), so every call was
  made and awaited by the test. In the reference lane the taps see browser calls (headers on the browser context,
  `fixtures.ts:172`). A step that clicks and ends does not await the XHR its click causes. R1 reads that XHR into whatever
  is open when it reaches the tap, a later sibling, where 5.31.2's walk read the right top-level ancestor. That follows
  §10's time-not-cause choice, but it is unmeasured and missing from the docs' three limits (l.432-433).
  - Probe M has no `afterEach` or teardown call. Q9's fallback reads one as the last top-level step, where Playwright's tree
    says none, which `RESULT.md`'s own classes count as WRONG.
  - The reporter stamps a step's start and its actions from the worker's clock at millisecond resolution
    (`kronikol-reporter.ts:153, 190, 240`), so a step and its first action often share a millisecond (inferred). The bar tie
    then moves the bar from under that action to under the previous one (OrderAsCallTree, IngestPipeline.cs:1616-1629).
    That diagram change is unmeasured.
- **Fix.** Run probe M with the browser, or add a probe of a sub-step's late XHR and an `afterEach` call. State the
  time-not-cause reading in §10 and in the docs' limits, and add the same-millisecond `ui` case to §8.2's diagram fact.

## 9. "A test's window keeps both ends (IngestAttribution.cs:576)" cites a step window (wrong citation)

- **Plan.** §6.3 (l.324-325); item 1 (l.332): "Every other window on ingest follows this rule (IngestAttribution.cs:578)".
- **True.** :576 and :578 are `FindPhase` over the step windows `BuildStepWindows` makes, which hold both ends. Test windows
  are `FindInnermost`/`FindExclusive` (:399, :422). So ingest's existing step windows are closed, and "this rule is the
  steps'" holds only for R1's new windows; `--phase-from-steps` keeps closed ones under Q8. This is harmless at the top
  level, since latest-start picks the next step at a shared instant. Also :578 and :401 keep the first of equal starts
  (strict `>`), with no depth, so they do not follow "of two that started at the same instant, the deeper one".
- **Fix.** Cite :399 and :422 for the test window, say phase windows stay closed, and drop the tie half of "every other
  window ... follows this rule".

## 10. "A capture that draws its own bars stays as published": its rows below level 1 move, and nothing tests them (inexact; missing fact)

- **Plan.** §0 (l.38-39) and §11 (l.595) say it stays as published. §6.3 (l.303) says it nests below level 1.
- **True.** r1.patch's `TodaysTop` (patch l.708-727) puts a level-2 or deeper step under its level-1 step, so those rows,
  their addresses and `Failures.md`'s move. No capture-bars fixture has a level above 1: of the 7 with `level > 0`, S10 is
  the one with capture bars, at level 1 (scan). §8.2's regime fact covers only calls and today's fixtures.
- **Fix.** Say "keeps today's top level and calls; rows below level 1 nest", and add a capture-bars fixture with level 2.

## 11. §7's edit sites against r1.patch and the docs (missing)

- **Not named in §7, changed by r1.patch:**
  - `InteractionRecord.cs`, which gains `IngestStep` and `PairKey` (patch l.283, 286).
  - `FeatureSynthesizer.BuildStep`/`BuildAssertionStep`, made internal (l.111, 120; NOTES §8 asked for it).
  - Assertion notes, stamped with their row's id and tied like bars (l.202, 234-240), where §6.3 and §7 speak of bars only.
  - The trace-join mark `OpenStepIsItsFlows = true` in `Replay` (l.265), named in §6.3 but not in §7's `Replay` bullet.
- **Q12's line has no carrier.** `IngestCommand` gets `Feature[]`, whose steps have no start times, so the pipeline must hand
  it the overlaps. An internal property on the public `IngestResult` keeps "no new surface" (Kronikol.Tool has
  `InternalsVisibleTo`); a positional or public one would not. Say which.
- **The skill's two copies.** The sentences live in `.claude/skills/...` and `templates/skills/...`, which
  `SkillDriftTests.The_two_copies_of_the_skill_are_the_same_files` pins equal (tests/Kronikol.Tests/Tool/SkillDriftTests.cs:414-431).
  Name both.
- **Generated-Reports.md:426** (wiki) puts "an ingest" among the steps "read against their bars". Under R1 a tests-file
  ingest reads by identity. Add it to the docs list.
- **Q1's list of public members** omits the public `FeatureSynthesizer.Build` overload, whose trees change (patch l.19-31,
  47-48).

## 12. Numbers and wording (minor)

- **Header (l.4):** "no file the plan cites changed" at `5c6b6f39` is false for `CHANGELOG.md`, which gained 32 lines.
  Line :223 is :255 there.
- **§0 (l.56) and §8.2 (l.463):** 193 lines = 178 + 7 + 4 + **4 unpinned** (`spec-r1e.txt:1`). Name the fourth group.
- **§8.2 (l.476):** "None of the 109 ... moves": one capture-bars fixture, `fresh/N3`, is unpinned and unmodelled. The
  planned regime fact will settle it.
- **F1 (l.136):** "0.0 to 0.3 for a parent, child, grandchild and great-grandchild". b-deep3 lists `0, 0.0, 0.1, 0.2`
  (`probe-5.31.x.txt:35`); `0.0`-`0.3` is b-sibs (:38).
- **F9 (l.144):** the wiki's assertion sentence is `Integration-Playwright.md:98`; :97 is `test.step`.
- **F25 (l.160) and §10:** all four WRONG readings of `l-top` read a step whose window does not hold them: three the step
  after, d3 the step before.
- **Q12 (l.556):** J8, Z4, J6 and O lose calls to none, never to a parent, since every overlap there is top-level. J8 loses
  three calls, O two.
- **§2 (l.91):** "`level` is described only in its XML doc". The class doc (TestRunRecord.cs:17-18) and the wiki (IP:97,
  IEC:113) describe it too, and Q1 cites the wiki's "nesting depth". Raised by review-1 item 15; still there.
- **§2 (l.119) and §6.2 (l.275):** "a single row without an id" sends the scenario to the walk. RG:5580 checks top-level
  rows only, and exempts a row that did not run.
- **§6.3 (l.327):** "the earlier of its pair's timestamps, its request's unless the request has none" states two rules. They
  differ when a response is stamped before its request. Model and prototype take the earliest (patch l.1017-1020).
- **§6.3 item 2 (l.334):** "whose own windows". §6.1 (l.249-250) defines a step's own window as uncut; model and prototype
  test the cut windows. They differ for a child that outlives its parent.
- **§6.3 item 3 (l.342):** "before the next timed one". The rule as built: before the next timed top-level row.
- **§6.1 (l.245):** the place of an untimed record is among its own test's step and assertion records. Raised by review-1
  item 13; still unsaid.
- **§6.3 item 5 (l.348):** "the boundary, then the bar". In-process draws the bar, then the boundary (StepCollector.cs:278-280,
  "After the step's bar, so the bar closes the Setup partition"). The plan keeps 5.31.2 ingest's order; say so, and why.
- **§6.4 (l.377):** "The diagram draws the same bars as before". Under Q3 a negative-level step now draws one.
- **§8.2 (l.497):** "byte-identical". The prototype's fact compares a canonical form with the generation-time fields left
  out (patch l.1166-1174).
- **§10 (l.583):** "cost grows as steps times calls" holds where steps nest, as in the bench. With many overlapping siblings,
  `FindOverlaps` is quadratic in steps, `MarkUnreadable` is steps × overlapping pairs, and `Choose` is quadratic in the
  windows that hold a time.

## Found on the way (not R1's)

The reference reporter counts Background steps in an attachment's `step` index (`kronikol-reporter.ts:173, 427-446`).
`ApplyAttachments` indexes the scenario's own rows only (FeatureSynthesizer.cs:355-356), so in a BDD scenario with a
Background every step attachment lands one row late per Background step, on 5.31.2 and on R1. §10's attachment bullet does
not hold for this producer.

## Checked and right

- **Citations.** Every citation in §2, §5, §6 and §7 holds at `55999241`, but for items 9 and 12. That covers
  TestRunRecord.cs 34-196, 85, 169-170, 237-241; InteractionRecord.cs 23, 102, 304-306; and IngestPipeline.cs 121, 548,
  573-599, 1309-1338, 1405-1409, 1445-1466, 1497, 1610-1630. Also FeatureSynthesizer.cs 98, 192-193, 409-461, 438-451;
  ReportGenerator.cs 5397-5488, 5436, 5463-5474, 5489-5524, 5551, 5575-5599, 8296; and IngestAttribution.cs 445-490.
  Also StepCollector.cs 117-120, 192, 557, 630-631, 663; RequestResponseLogger.cs 87-93; CucumberFeatureMerger.cs 14-19,
  62-75, 109-116, 304-310; CucumberFeatureSynthesizer.cs 699-707; FailuresDigestGenerator.cs 362-368, 412-413;
  StepWalkTests.cs 36-61, 200, 203, 357, 372, 420; IngestPipelineTests.cs 342-418, 403-412; SKILL.md:173,
  commands.md:21, CHANGELOG.md:223; and wiki IEC 113-114, 185-186, 837, IP:97, ST 399, 778.
- **Ingestion.** Nothing under `src/Kronikol/Ingestion` sets `CollectedId` or `OpenStep`. Only the resolver (RG:5436, 5458,
  5508) and `NoteCall` (StepCollector.cs:557) read `OpenStep`/`OpenStepIsItsFlows`, so stamping assertion notes changes no
  attribution. No Harmony or reflection hook targets `RequestResponseLogger.Log`.
- **Probe M, ran.** Through tool-r1: exact 37, short 5, none 4, WRONG 0 in each of run1, run2 and run3-fast. Through
  tool-baseline: 26/18/0/2 in each. Tests b and b2 list Playwright's own trees on tool-r1.
- **Model on probes.** `spec-r1e-probes.txt`: 118 agree, 30 differ (14 capture bars, 14 Bs, `gap` Q9, `in-minus` Q3).
  `spec-r1e.txt`: SAME 178 / MOVES 7 / SUSPECT 4 / unpinned 4; 106 tests-file and 109 capture-bars scenarios.
- **Counts.** 30 `cmd.txt` under A to L and 3 under M; 174 fixtures, 7 with `level > 0`, J8 the only negative.
- **NOTES' numbers** match as quoted: 45 classes and 792 facts, 12 failures, skew 6 of 126 (default flags), scale
  1.191 s / 1.146 s, pass 24 ms and 1.1 s at ten times.
- **RESULT.md.** F7 (≥ 1 ms, 126 times), F23's 58-92 ms overlaps and F26's banner and `attempt: 2` all match. The wiki's
  :185-186 and `kronikol-reporter.ts:169` say what F26 quotes.
- **Versioning.** r1.patch adds no public member. `IngestStep`, `PairKey`, `IsDiagramMarkerAsPublished`, `NextStepId`,
  `LogReplayed` and `IngestStepTree` are internal, and `BuildStep`/`BuildAssertionStep` go from private to internal. The
  public `RequestResponseLogger.Log(RequestResponseLog)` keeps its signature. Public behaviour changes: `BuildStepTree`,
  `TestRunRecord.IsDiagramMarker`, `Level`'s doc and the public `Build` overload (item 11). That is a patch under CLAUDE.md's
  rule, Q1 aside.
- **Applies.** r1.patch applies to the worktree (`git apply --check`), and the worktree's `src/` and `tests/` are clean.
- **Review-1, fixed.** Items 1-7, 9, 11, 12 and 14 are fixed in the text. Three are fixed in part: item 8
  (`InteractionRecord.cs` still unnamed, item 11 here), item 10 (item 5 here) and item 13 (its Q3/§7 conflict and "record
  before it" scope remain, items 3 and 12 here). Item 15's §2 sentence remains (item 12).
