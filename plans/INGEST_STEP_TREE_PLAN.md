# Ingest step tree plan: #240

**Written:** 2026-11-07, at 5.31.2 (`v5.31.2`, main at `55999241`). Every line number is at that commit unless a line says
otherwise. Checked again the same day against main at `601c1dad` (5.32.0) and `5c6b6f39` (5.32.1): no source file the plan cites changed, and
CHANGELOG.md's lines moved by 32 (its :223 is :255 there). The wiki lines it cites read the same at the wiki's `93c4ee5`. At `9df0c4b3` (5.34.1), of the cited
sources only ReportGenerator.cs changed, above every line cited, which reads the same 6 lines lower. At `5fc9b99c`
(5.34.4), #232's release changed RequestResponseLogger.cs in `LogPair` alone, below the lines R1 edits (87-93, the same
text), and ReportGenerator.cs above every line cited, now 11 lines lower. At `16559d9f` (5.35.2, main's tip on 2026-12-27) a
script read every code citation again (`round-4/cites.py`): each reads the same text there. No file under
`src/Kronikol/Ingestion` has changed since 5.31.2. ReportGenerator.cs's lines are 14 lower (but its :8296, 18 lower at :8314) and
FailuresDigestGenerator.cs's 2 to 5 lower. The wiki's hold at its `4f39b4c`, but `Generated-Reports.md`:426 is :427. Written in the worktree
`C:/Code/Kronikol-240` (branch `plan/240-ingest-step-tree`), not pushed. It names no release number: the numbers are taken at push.

**Status: ✅ Complete.** Green-lit in full by the owner on 2026-11-08, and again on 2026-12-27 ("implement the plan in full (go with all your
recommendations)"). R1 shipped as 5.37.0 on 2026-12-28, with the corrections of rounds 3 and 4 and what the build and its reviews added (round 5, §12);
#240 is closed. Q1 to Q17 were taken as recommended, so R2 is an issue of its own (#260). §13 has what was run on the released code and what is left.

The owner asked for "a detailed, well researched plan to solve the root cause of issue 240 (which may be different from
the proposed solution)". This is that plan.

The harness is `plans/INGEST_STEP_TREE_PLAN.harness/`:

- `notes/code-map.md`: every site the plan cites, with line numbers.
- `notes/producers.md`: what each producer of ingest input knows about steps.
- `probes/` and `results/`: inputs, commands and outputs of each measurement on the published tool.
- `round-3/`: the browser probe, the Jest gate and the adversarial inputs (2026-11-08 and 2026-12-27).
- `round-4/`: R1 graded against a known truth, a Playwright run whose steps do not end as steps should, the clocks, the limits,
  and `round4.py`, the corrections as measured (2026-12-27).
- `round-5/`: the released code graded again: the simulation, the real runs, the mutations and the reviews (2026-12-27 and 28).
- `release-drafts/`: the changelog, wiki, roadmap and issue drafts, and the mutation script.

## 0. Summary

- **The issue, measured.** On a `kronikol ingest` lane a call made in a sub-step reads its top-level step, and every
  depth below the first is flattened into it. On published 5.31.2, no ingested call ever gets a sub-step path (F1).
- **The root cause.** Nothing on an ingest lane decides which step a call was made in. In-process, the step is recorded
  on the call when it is made (#225). The ingest contract has no identity for a step and no link from a call to its
  step, and the pipeline computes neither. So the report falls back to its walk over drawn bars, which sees top-level
  steps only, and the tree is built with one pointer that reads `level` as a flag. It is the cause #223 named for
  in-process suites: things joined by position.
- **The issue's suggestion as written** fixes the tree but not the calls. A stamp alone is ignored, as the resolver
  reads stamps only where every row carries an id. `BuildStepWindows` gives no window to any step below the top, nor to any step of a test whose steps carry no
  Given/When/Then word, as plain Playwright `test.step`s do. Raw windows overlap in the repo's own fixtures, and
  the replay moves untimed times (§5).
- **The fix, R1, with no new surface** (a minor, Q1):
  - one tree from `level` as a depth, in start order with level ties, and untimed records in their place in the file;
  - an id on each row;
  - each call stamped before the replay with the step that started last among those whose windows hold its time, or
    with their parent where two siblings ran at once. The resolver and every reader built for #225 then apply unchanged;
  - bars stamped, and a bar drawn before a call of the same instant;
  - the replay kept off the live `StepCollector`.

  It applies where the tests file draws the bars, which is every producer of nested steps. A capture that draws its own
  bars keeps its top-level rows and its calls' answers; only its rows below level 1 nest.
- **It also fixes**, all measured: untimed steps jumping to the front (F5), steps written as they end (F6), a call at
  its step's first instant (F7), Background calls (F8), an assertion in a child (F9), a negative level (F10), a call
  timed by its response alone (F11), `Failures.md`'s flattened addresses (F12), an untimed call's made-up duration (F18), and the default order's reading of calls around UI actions (F25), and a host's step on a replayed call
  (F14).
- **It leaves:**
  - the exact step of a call made while Playwright steps overlap. R1 reads it as their parent's, and only an exact
    link in the contract could name the step (R2, Q5);
  - a call within a millisecond of where a step begins or ends, which can read the step beside it (F37);
  - a call a page sends after the step that caused it has ended: it reads the step running then (F30, Q17);
  - the faults of a capture that draws its own bars (F16) and the run-wide mismatch banner (F17), each its own issue;
  - the Cucumber lane's dropped sub-steps (F21);
    - a Background guessed from shared steps (F20, #222's R3);
  - the digest's list of calls, which takes in a failing step's failing ancestors (Q13);
  - two `start` records per test from the reference reporter (F26).
- **Evidence.**
  - 30 probe runs on the published tool, cases A to L, and a real Playwright run through the reference reporter (probe
    M, three runs).
  - A Python model of the rule (`spec/r1e_rule.py`, and `spec/r1f_rule.py` with rounds 3 and 4) over all 174 step-walk fixtures and every probe case. Of 193 fixture
    lines, 178 read as today, 7 move for reasons §8.2 names, and 4 move because their made-up durations overlap (Q12). The other 4 have no
    pin: #240's two shapes, which read as the issue asks, and `fresh/N4-K1-durations-apart` and
    `peer/W-file-per-scenario-on-a-shared-step`.
    Of the probe calls, 117 read as the probe table expected. Of the 31 others, 28 are kept as published by design
    (capture-drawn bars, the guessed Background), and 3 are choices the plan names (Q9, Q3, Q16).
  - On probe M, 5.31.2 reads 26 of 46 calls exact and 2 wrong. R1 reads 37 exact and the rest at an ancestor, or at none
    where top-level `Promise.all` steps ran at once, none wrong, and lists Playwright's own tree for 8 of 8 tests.
  - A prototype of R1 (`prototype/r1.patch`, not committed) gives the model's answer for every probe call, fails exactly
    12 facts (§8.2: the 11 fixtures that move, and `IngestPipelineTests.cs:403-412`, which F34 now keeps), and found five claims of the plan's first form wrong. A second review found twelve more points (§12).
- **Round 3 (2026-12-27), on the build and published 5.35.2.**
  - The issue stands unchanged on 5.35.2: its `nested` shape reads `0, 0, 0, 1`, and probe B's calls four levels deep all read `0`.
  - **A fault in the rule, F29.** Where a step's rounded duration runs up to 1 ms past the next step's start, R1 took the two
    as running at once: a call 5.35.2 places correctly read none, and ingest printed that steps ran at once. 6.3 now trims it.
  - **It is wider than nesting.** A real Jest suite, with no sub-steps at all, has 15 of 24 calls on the wrong step on 5.35.0,
    and none on the build (F7). So R1 matters to flat suites too, which the issue does not say.
  - Browser calls no step awaits are measured now (F30), and #147 is named as what R1 leaves (F31).
- **Round 4 (2026-12-27): R1 graded against a known truth.** A simulator knows the step each call was made in, writes steps as
  five kinds of producer write them and calls as two kinds of capture stamp them, and grades each build (`round-4/sim/`, §8.4).
  - On the shapes Playwright and Jest write, one step after another, R1 reads 98 to 100% of calls exactly. 5.35.2 reads 16 to
    35% exactly on nested suites, and up to 27% wrong on flat ones.
  - **It found where R1 as built is wrong.** A nested step with no `durationMs` takes what its parent did later: 14 to 19% of
    calls on a wrong step, and the wiki's only example of a nested step has none (F34). A capture coarser than the steps: 15 to
    16% (F35). A step of 0 ms (F33). And a `level` that only ever goes up ends the ingest with no report at all (F36).
  - **An independent check of the plan found what the simulation could not**, as it graded calls alone: R1 lists what a step does in its
    last millisecond, an `expect` above all, under the next step. On real Playwright files that is 30 of 96 assertions that end a step, where
    5.35.2 has none wrong (F43). Corrected, all are right.
  - **With round 4's corrections**, every call the simulation reads worse than 5.35.2 does lies within a millisecond of a step's
    written start or end (12 of 13,249), or is made while steps really overlap (Q12).
  - A real Playwright run of tests that time out, retry, loop and leave steps running (`round-4/stuck/`): of 30 calls R1 reads 23
    exactly, 5.35.2 13. A step the test timed out in reads right at every depth (F40).
  - An upgrade flags nothing in `query history` or `query diff`, which §10 had feared.
- **Round 5 (2026-12-27 and 28): the build finished and released.** These changed on the way, each red first:
  - **The file's order names a step's parent both ways** (F42): the nearest step before it, or where a file writes steps as they end the nearest
    after it. It replaces a rule of a millisecond, and leaves no row of that shape misplaced, where 14 of 666 were.
  - **The code review found that the build still read an assertion against the file's order** (F47), with eight narrower faults. Round 4's simulation
    wrote no assertion. It writes and grades them now, and the bar each one's note is drawn below.
  - **The last code review wrote files the plan's simulation did not** (F49), and one choice of a step's parent, with the file's order put to a vote,
    replaced the rules that had been added one by one.
  - **A `durationMs` that measures nothing is none** (F48), found by feeding the build thousands of broken records.
  - **A step can be its sub-step's parent up to a millisecond past its written end** (F46), as a duration rounded down ends it early.
  - **Three independent checks** (8.5), two of the code and one of the texts against it, found what the tests and the simulation had missed.
- **Seventeen questions**, each with a recommendation. Q1 to Q13 were taken as recommended on 2026-11-08, with round 4's narrowing of Q8, and Q14 to
  Q17 on 2026-12-27. Q1 (a minor) and Q5 (exact links later, as their own issue) shape the releases.

## 1. How far each claim was checked

| Kind | What | Where |
|---|---|---|
| **RUN** on the published tool | 30 probe runs (one `cmd.txt` each) on Kronikol.Tool 5.31.2 from nuget.org, cases A to L, each read back through `kronikol query` alone. Cases A to K were run on 5.31.1 too, with the same answers, and L on 5.31.2 alone | `probes/`, `results/probe-5.31.x.txt` |
| **RUN**, a model | A Python model of R1's rule over all 174 step-walk fixtures, against what `StepWalkTests` pins. Its answers are a specification, not the product's. `spec-r1f*.txt` are its answers with rounds 3 and 4's corrections, which move no fixture and one probe call (E's `child-own`) | `spec/`, `results/spec-r1.txt` (a first form), `spec-r1b.txt` and `spec-r1c.txt` (before the review), `spec-r1d*.txt` (after it), `spec-r1e*.txt` (the rule before rounds 3 and 4), and `spec-r1f*.txt` (the rule as written) |
| **READ** | Every site in §2 and §6, at `55999241`, re-read by hand where the plan leans on it. The wiki at `7f72c19` | `notes/code-map.md` |
| **READ**, outside the repo | The reference Playwright reporter (`C:/Code/sidekick-wt-routeload/tests/kronikol-reporter.ts`), the Jest harness, Playwright's and cucumber-js's own sources and docs, Kronikol4J | `notes/producers.md` |
| **RUN**, a real producer | Playwright 1.62.1 through the reference reporter (its files copied unchanged, the fixture without a browser): 8 tests with nested, `Promise.all`, hook, `expect`, `box` and failing steps, 46 calls a run to a local tap, three runs. Each call's true step is Playwright's own tree. Ingested by published 5.31.2 and run through the model | `probes/M-playwright/` (`RESULT.md`, `NOTES.md`) |
| **RUN**, a prototype | R1 built on 5.31.2 and thrown away: the ingest and step test classes before and after (45 classes, 792 facts), every probe case through the built tool, F14's fact, scale and a ±50 ms skew. The source tree was restored | `prototype/` (`NOTES.md`, `r1.patch`, `r1d.patch`) |
| **RUN**, the build | R1 as built in `Kronikol-240r`, on 5.35.0: every probe case and probe M's three runs against the model, scale, skew, and the step and ingest test classes again on 2026-12-27 | §8.4, §13 |
| **RUN**, a real producer without levels | The Jest harness, three runs of two tests, through 5.35.0 and the build, each call paired | `round-3/jest/RESULT.md` |
| **RUN**, a real browser | Playwright with its bundled Chromium: 7 tests, 27 calls, 10 of them sent by the page after the step that caused them. Two runs read back, on 5.35.0 and on 5.35.2, with the same totals | `round-3/late-calls/trial.txt`, `round-4/late-calls/` |
| **RUN**, adversarial | 29 written inputs on published 5.35.2, on the build, and on the build with its corrections. Round 3 ran the first 16 with their responses dropped (a `statusCode` written as a number makes the line malformed), so round 4 ran them again with them: the same answers, and the one call that had been dropped whole (`untagged`, given its test by time) reads its nested step | `round-3/adversarial/`, `round-4/adversarial/` |
| **RUN**, against a known truth | Simulated tests whose every call's step is known: eleven pairs of producer and capture, six seeds, on published 5.35.2, the build and the corrected build | `round-4/sim/` |
| **RUN**, a real producer whose steps end badly | Playwright 1.61.0 through the reference reporter: 10 tests that time out, retry, loop, skip a step or leave one running, 30 calls | `round-4/stuck/` |
| **RUN**, the model against the code | The model with the corrections (`spec/r1f_rule.py`) and the corrected build, on simulated calls neither was written for: no answer and no tree differs (17,300 calls and 880 trees in the last form, 36,014 calls in the three before it) | `round-4/sim/model_vs_build.py` |
| **RUN**, what a step does in its last millisecond | Playwright 1.62.1 through the unchanged reporter, seven runs of quick steps, checks and branches, each sub-step and `expect` against Playwright's own tree. Made by the independent check | `round-4/edges/` |
| **RUN**, clocks, limits and an upgrade | How far apart six processes' clocks read on one Windows machine; trees up to 2,000 levels; 1,000 steps at once; seven runs in one history ledger, the last on R1 | `round-4/clock/`, `round-4/limits/` |
| **Not run** | F26's tags and F28 were read, not run. No correction of rounds 3 and 4 is in the build's own tree: each ran in a scratch copy, whose step and ingest classes pass but for the three facts §8.2 names (419 facts). 26 of 29 mutations ran, but their verdicts were lost (§13) | |

One rule was broken while measuring, and put right. The probe's first ingest ran in the shared checkout
`C:/Code/Kronikol`, and the tool added three lines to its git-ignored `.kronikol/history.jsonl`. They were cut off at
once. The file was checked afterwards at its original 18,391 bytes and 29 lines, with `git status` there as it was at
the start. Every later ingest ran from a scratch folder with `KRONIKOL_HISTORY=off`. The producers' research ran `git fetch` in
the shared wiki checkout `C:/Code/Kronikol.wiki`, which moves only its remote-tracking refs, the way the wiki's lines
are read for a citation. Its working tree was not touched.

## 2. How an ingested call gets its step today

`kronikol ingest` reads two kinds of input:

- **A tests file** (`--tests`), whose `step` records carry `text`, `keyword`, `timestamp`, `durationMs`, `status` and `level`
  (TestRunRecord.cs:34-196). Nothing on a step record says which step it is: there is no id, parent, path or end time.
  `level`'s XML doc reads "0 / absent = top level (draws a delimiter); > 0 = sub-step of the preceding top-level
  step" (TestRunRecord.cs:85), and the class doc and the wiki call it a depth (TestRunRecord.cs:17-18,
  `Integration-Playwright.md:97`).
- **Captured calls** (interactions NDJSON). An `InteractionRecord` carries no reference to a step of any kind. Its
  `phase` (InteractionRecord.cs:102) is the only field that comes from a step, and unknown properties are ignored
  (InteractionRecord.cs:23).

The pipeline (`IngestPipeline.RunCore`) gives each call its test by the test id it carries, or by time where it
carries none (IngestPipeline.cs:121, 573), draws a bar for
each top-level step (IngestPipeline.cs:579, `IsDiagramMarker` at TestRunRecord.cs:237-241: a timestamp and `level` 0),
replays the calls into the request log (IngestPipeline.cs:595) and then builds the scenarios' step lists
(`FeatureSynthesizer.Build`, IngestPipeline.cs:598-599).

The step list comes from `FeatureSynthesizer.BuildStepTree` (FeatureSynthesizer.cs:421-461). It keeps one pointer, the
last top-level step (`currentTop`), and puts every record with `level > 0` (and every assertion) under it
(FeatureSynthesizer.cs:438-444). A grandchild is therefore listed as a child: `0.1` where it should be `0.0.0`. The
method is public, and its XML doc describes exactly this (FeatureSynthesizer.cs:409-415).

A call's step is decided when the report is written, by `AttributeInteractionsToSteps` (ReportGenerator.cs:5397-5488),
which reads a scenario one of two ways:

1. **By identity**, the path built for in-process suites by #223 and #225. Each row carries the id of the step that ran
   (`ScenarioStep.CollectedId`), each call carries the id of the step that was open when it was made
   (`RequestResponseLog.OpenStep`), and `CollectedStepPaths` maps one to the other with the step's whole path, sub-steps
   included (ReportGenerator.cs:5577-5598).
2. **By position**, a walk over the drawn bars: the n-th step bar is matched with the n-th top-level row, and a call reads
   the row of the last bar before it (ReportGenerator.cs:5463-5474). Its own doc says "A walk reads no deeper. Only a
   record's stamp names a sub-step" (ReportGenerator.cs:5551).

The first is taken only when every top-level row that ran carries an id: `CollectedStepPaths` returns null when
`rows.Any(step => step.CollectedId is null && !step.DidNotRun)` (ReportGenerator.cs:5580). Nothing under
`src/Kronikol/Ingestion` sets `CollectedId` or `OpenStep`. So every ingested scenario is read by position, against bars
that only top-level steps draw, and a call made in a child step reads its top-level step.

The one place a call is stamped is the request log itself: `RequestResponseLogger.Log` asks `StepCollector.OpenStepOf` for
the step open in the caller's flow when a record arrives without a stamp (RequestResponseLogger.cs:91-92). During ingest
that call is the replay, and the live `StepCollector` knows nothing about the ingested tests.

## 3. Findings the issue does not state

Probe letters are the cases of `results/probe-5.31.x.txt`, run on the published 5.31.2 tool. 5.31.1 gave the same
answers, and so did 5.28.2 where the #225 plan measured the same shapes. Fixture names are folders of
`tests/Kronikol.Tests/TestData/StepWalk/`.

| # | Finding | Evidence | Where it goes |
|---|---|---|---|
| F1 | The issue, measured: a call in a child or deeper step reads its top-level step, and every depth below 1 is flattened into the first, numbered by start time (a child, grandchild and great-grandchild at `0.0`, `0.1` and `0.2` under their parent `0`) | RUN: probes A, B | R1 |
| F2 | A stamp alone would change nothing: the resolver reads a stamp only when every row of the scenario carries an id, and no ingested row does | READ: ReportGenerator.cs:5436, 5580 | R1 (6.2) |
| F3 | `BuildStepWindows` cannot serve. It reads level 0 only and gives zero width with no `durationMs`. A step whose keyword says no phase takes the previous step's, so a test none of whose steps says Given, When or Then, as with plain Playwright `test.step`s, gets no window at all | READ: IngestAttribution.cs:445-490 | R1 builds its own; Q8 |
| F4 | Raw windows overlap in the repo's own fixtures, where a step's duration runs past the next step's start | RUN (model): N, J8, S10 | R1 (6.3, clipped ends) |
| F5 | An untimed step is sorted first: an untimed child becomes a top-level row and every later index moves | RUN: probe E | R1 (6.1) |
| F6 | A producer that writes steps as they end, with a child starting in its parent's millisecond, gets the child as a row of its own and the next child under the wrong parent | RUN: probe K | R1 (6.1) |
| F7 | A call made in the millisecond its step starts is drawn above the step's bar and reads the step before. **Common in a real Jest suite**, which has no sub-steps: 9 of 12 test executions made their first call in its step's first millisecond, and the calls nested in it follow it, so 5.35.0 puts 15 of 24 calls on the step before and the build none. Playwright's probe M never did it (each call at least 1 ms after its step began) | RUN: probes D, M; `round-3/jest/RESULT.md` | R1 (6.3, item 5) |
| F8 | A call made during a Background step reads no step | RUN: probe G | R1 |
| F9 | An assertion made in a child step is listed as the child's sibling, where the wiki says it is a sub-step of the enclosing step | RUN: probe G; wiki `Integration-Playwright.md:98`, `Ingesting-External-Captures.md:114` | R1, Q4 |
| F10 | A negative `level` is read three ways: a row in the tree, no bar, no window | RUN: probe F; READ: FeatureSynthesizer.cs:438, TestRunRecord.cs:241, IngestAttribution.cs:476 | R1, Q3 |
| F11 | A call whose request has no timestamp and whose response has one reads no step | RUN: probe E | R1 (6.3, item 2) |
| F12 | `Failures.md` names a failing grandchild's ancestors at flattened addresses (`s0/0`, `s0/0.0`, `s0/0.1`) and lists the top-level step's four calls as the failing step's. R1 gives the addresses (`s0/0.0.0`), and `query failures` puts each call under its own step. The digest's table still lists all four, as it lists the calls of every failing step and a producer marks a failing step's ancestors failed too (FailuresDigestGenerator.cs:362-368, 412-413) | RUN: probe J, on 5.31.2 and the prototype | R1; the table, Q13 |
| F13 | The docs disagree. The skill (`SKILL.md:173`, `references/commands.md:21`), the data file's schema text (ReportGenerator.cs:8296), 5.30.0's changelog entry and the wiki (`Step-Tracking.md:778`) promise deep paths on ingest. The wiki's `Ingesting-External-Captures.md:113` and `Step-Tracking.md:399`, and the changelog (CHANGELOG.md:255 at `5c6b6f39`), say an ingested call reads its top-level step | READ | R1 makes the first true and corrects the second; Q1, Q7 |
| F14 | When an ingest runs inside a host's test of the same id, the replay asks the live `StepCollector` for the host's open step and notes each record under it (`OpenStepOf` and `NoteCall`), so a replayed call carries a step no ingested row has, and an unanswered one sits among the host step's calls in flight. No step path shows it: untimed records lead their test's list, and a host's id is lower than every later stamp | RUN: prototype, a fact on the replayed record's step, red on 5.31.2 and green on R1. READ: the calls in flight (StepCollector.cs:552-555, 557), RequestResponseLogger.cs:91-93, StepCollector.cs:117-120 | R1 (6.3) |
| F15 | Kronikol's own writer drops a call's stamp on purpose (a per-process counter), so an in-process store written to NDJSON beside a tests file loses its sub-step paths when ingested | READ: `StepIdentityIsNeverWrittenTests`; fixture S10 pins `/seed=0` | Q5 (R2) |
| F16 | Step records in the capture (`kind: step`, or `marker` of kind Step) break attribution for the rest of the scenario, later top-level steps included, and either draw the tests file's bars twice or drop them | RUN: probe H | Q10, its own issue |
| F17 | One `StepAttributionMismatch` heads every scenario's `query steps` and `query summary` as a run-wide banner, clean scenarios included | RUN: probe H | Q10, its own issue |
| F18 | A call with no timestamp at all is given the replay's clock on both halves, so it gets a made-up duration (16 ms on one run, 23 ms on the next) and is listed first. R1 reads one clock for the whole replay, so the pair has no duration, and that clock stays its time | RUN: probe E, prototype | Q10, in R1 (the same lines) |
| F19 | `--phase-from-steps` gives no phase to the calls of a step with no `durationMs`, while `--separate-setup` draws them inside Setup | RUN: probe E | Q8 |
| F20 | Two scenarios in one feature that share their top-level steps are read as having a Background, their nested steps never compared | RUN: probe Bs | #222's R3 (ingest's guess, v6) |
| F21 | The Cucumber lane drops every tests-file `step` record of a scenario it owns, at any level, so a playwright-bdd suite's nested `test.step`s vanish | READ: CucumberFeatureMerger.cs:14-19, 109-116; IngestPipeline.cs:548 | Q6, its own issue |
| F22 | The wiki calls the NDJSON schema the contract for the Kronikol4J and Node ports. Kronikol4J has no ingest, and the Node port is not built | READ: wiki `Ingesting-External-Captures.md:837`; `notes/producers.md` | Q7 |
| F23 | `level` and start order cannot carry a tree whose steps overlap, which Playwright allows (`Promise.all` over `test.step`): sorted by start time, a child of one branch goes under the other, which lists it worse than 5.31.2's flattening. The reference reporter writes each step after its parent and before its parent's later children, so its file order does carry it: 8 of 8 real tests, two of them with `Promise.all`, whose branches overlapped by 58 to 92 ms. Jest's and cucumber-js's steps never overlap. A rule that cut each window at the next sibling's start would read such calls deep and wrong (`notes/review-1.md`, item 7) | RUN: probe M (`RESULT.md`) | R1: the parent among steps that ran at once (6.1); their calls read the parent (6.3, item 2); Q5 (R2) would make the calls exact |
| F24 | The repo already holds #240's two shapes as fixtures (`labels/all`, scenarios `nested` and `deep`) and pins neither | READ: StepWalkTests.cs:36-61 | R1's first red facts |
| F25 | In the default call-tree order, a step bar is drawn under the user action in flight, so the walk reads calls by where the tree puts them, not when they were made: 4 of probe L's 15 calls read a step whose window does not hold them, three the step after and one the step before. `--chronological` reads all 15 by their time. **A real browser suite shows it without any nesting**: an API call a test makes after a page action in the same step reads the next step on 5.35.0 and on 5.35.2 (`l7-own-0`), and its own on the build | RUN: probe L; `round-3/late-calls/`, `round-4/late-calls/` | R1 |
| F26 | The reference Playwright fixture and reporter each write a `start` record for one test, the reporter's at the test's end expecting ingest to merge the two (`kronikol-reporter.ts:169`). Since 4.2.0 a second `start` without `attempt` is the next attempt (wiki `Ingesting-External-Captures.md:185-186`), so every test reads as run twice and one of the two records is dropped, the reporter's, which carries the Gherkin tags, Rule, outline and example row | RUN: probe M, every test `attempt: 2` (the tags part read, not run) | Q10, its own issue: the reference reporter, not ingest |
| F27 | The reference reporter writes a `test.step` nested in a playwright-bdd Background step at level 1 with no `background` flag (kronikol-reporter.ts:119-122, 160, 238). Ingest lists it as a row of the scenario's own, and on 5.31.2 every Background call reads none. Under R1 as first written its calls read none too, as if two top-level steps ran at once | RUN: review 2's case (`probes/N-bdd-background-child`) on 5.31.2, the prototype and the model | R1 (6.1) |
| F28 | The reference reporter counts Background steps in an attachment's `step` index, where ingest counts the scenario's own top-level rows (TestRunRecord.cs:169-170), so in a scenario with a Background a step's attachment lands a row late | READ (review 2) | Q10, its own issue |
| F29 | **A fault in R1 as first written and built.** A step's time and duration are rounded apart, so a step can seem to run up to 1 ms past the next one's start. R1 read that as running at once: the next step's call in that millisecond read none (its parent, in a sub-step) where 5.35.2 reads the step, and ingest printed the overlap line for a suite whose steps never overlap. Where a producer writes steps as they end, a child starting in that millisecond also went under the wrong parent | RUN: `round-3/adversarial/` (`round-*`). No producer probed writes it: of 215 tests files the least overlap is 4.7 ms | R1 (6.3, the window), Q14 |
| F30 | A call no step awaits (a debounced search, a poll, a beacon) reads the step running when it was sent, not the one that caused it: 8 of 10, and the 2 sent after the last step had ended read that last step. On 5.35.0 one of the 10 reads its cause, 3 an ancestor of it and 6 another step; on the build 2 read the cause and 8 another step. The 17 awaited calls of the same run read exactly on the build, 13 on 5.35.0. A second run on 5.35.2 gave the same totals. Read at the step of the last user action before it, 9 of the 10 would name their cause | RUN: `round-3/late-calls/trial.txt`, `round-4/late-calls/` | §10, Q17; the changelog names it |
| F31 | #147, open, is this lane's: calls the page makes while Playwright tears the test down are listed as the last step's. R1 keeps that reading on purpose (6.3, item 3) | READ: #147; RUN: `round-3/adversarial/`, `after-last` | Q15 |
| F32 | The Jest recipe writes a `start` for a test Jest skips and never an `end`, so a skipped test reads as passed. Ingest does warn that a scenario recorded no result | READ: the recipe's `environment.js`; RUN: a `start` with no `end` on 5.35.2 | Its own issue, with Q10's |
| F33 | **A fault in R1 as built.** A step of `durationMs` 0 takes a call of its instant however much later the call was answered. A step awaits its calls, so the call was made by the step around it. In one simulated set, 5 of 1,063 calls, 2 of them read right today. The build's own fact pins it: fixture `zero-duration-child` gives a 0 ms step a call answered 50 ms later | RUN: `round-4/sim/` | R1 (6.3, the window), Q14 |
| F34 | **A fault in R1 as built.** A nested step with no `durationMs` has no known end, and R1 ran it to its parent's, so it took what the parent did after it: 14 to 19% of simulated calls on a wrong step, every one of them read right or at an ancestor today. No reporter probed writes one, but the wiki's only example of a nested step does (`Ingesting-External-Captures.md:107-110`), and `IngestPipelineTests.cs:403-412` holds the same shape. R1 lists that example's two assertions under "the button is clicked", and the build changed the test to say so | RUN: `round-4/sim/` (`no-duration`), the test; READ: the wiki | R1 (6.3, the window), Q16 |
| F35 | **A fault in R1 as built.** Where the capture is written in whole milliseconds and the steps more finely, a call written down to its millisecond falls before the step it was made in: 15 to 16% on a wrong step, more than half of them read right or at an ancestor today. No producer probed pairs the two. A .NET, Java or Python runner beside a JavaScript tap would | RUN: `round-4/sim/` (`net-steps+js-tap`) | R1 (6.3), Q14 |
| F36 | **A fault in R1 as built.** A producer that counts `level` up and never down ends the ingest with a stack overflow and no report, somewhere between 400 and 600 levels. 5.35.2, which flattens every tree, ingests the same file at 2,000. The November review had asked about it and was cut off | RUN: `round-4/limits/` | R1 (6.1), Q14 |
| F37 | **No rule places every call within a millisecond of a step's edge.** Steps written in whole milliseconds share the one the first ended and the second began in. In simulated suites of steps a few milliseconds long, 0.4 to 2.2% of calls read the step beside their own. A rule that also asked when the call was answered moved the errors to the other side (`round-4/answered-rejected.py`). And six processes' clocks on one Windows machine read up to 1.8 ms apart, 1.2 in the median | RUN: `round-4/sim/`, `round-4/clock/` | §10; the changelog names it |
| F38 | Where very many steps of one test overlap, as durations measured from the test's start would have them, R1 as built compares every pair for every call: 1,000 steps and 1,000 calls take 4.4 s of processor time, where 5.35.2 takes 1.7 s (best of five). One pass over the steps that hold the call's time gives the same answers in 1.9 s | RUN: `round-4/limits/` | R1 (6.3, item 2), Q14 |
| F39 | A `test.step` nobody awaits runs on under the steps after it. Of 5 calls, 5.35.2 reads 3 right and 2 wrong; R1 reads 2 right and 3 none, among them 2 that 5.35.2 reads right by taking the later step | RUN: `round-4/stuck/`, `t5` | Q12, §10 |
| F40 | A test that times out while it awaits anything but a Playwright action leaves its steps running, and Playwright leaves `duration` at -1. The reference reporter writes each as `durationMs: -1`, `status: "passed"`. R1 reads such a step's calls exactly, three levels deep, where 5.35.2 stops at the top level. But no step has failed, so `Failures.md` names no failing step, on either build | RUN: `round-4/stuck/`, `t2` and `t10` | R1 (6.3, stated now); the reporter's part is its own issue, with F26 |
| F41 | **A fault in Q8 as built.** Where the capture draws the bars and the tests file's times are placeholders, as in 26 of the repo's fixtures, the last step with no `durationMs` runs to the end of time, so `--phase-from-steps` gives every call that step's phase. A call made under the `Given` bar reads `Action`, where it had no phase | RUN: `round-4/limits/phase.txt` | R1, Q8 |
| F42 | A step of 0 ms can become the parent of the next step, where a producer writes steps as they end and both began in one millisecond (9 of 408 simulated rows). It is F6's rare producer again. With round 4's rule 14 of 666 rows of that shape were still misplaced, where 5.35.2 misplaces half; with the released one none. Every other shape has none | RUN: `round-4/sim/` (`as-they-end`) | R1 (6.1), Q14 |
| F43 | **A fault in R1 as built, and the one a Playwright suite is likeliest to meet.** R1's windows leave out their end. That suits a call, which a step awaits, but the last thing a step does, an `expect` or a sub-step that only checks, often begins in the millisecond the step ends in and the next one begins in. R1 lists it under the next step. On real Playwright files: 30 of 96 assertions that end a step, 23 of 80 in nested steps, 22 of 120 quick sub-steps, and 33 of 120 sub-steps of a quick `Promise.all` branch, under the other branch. 5.35.2 lists none of them under a wrong step. The assertion's note was drawn below the next bar too. With the correction, none | RUN: `round-4/edges/` | R1 (6.1, Q4), Q14 |
| F44 | **A fault in F29's trim.** It empties a step of a millisecond or less that the next one follows, and the step's sub-steps then went to the next step: 16 to 52 of 80 in the check's simulated quick steps, 10 to 12 without the trim, none on 5.35.2 | RUN: the independent check; `round-4/edges/` | R1 (6.1), Q14 |
| F45 | Two narrow faults. With F35's rule a call could read one step and, under `--phase-from-steps`, take the phase of the step before. And a `durationMs` that runs past the calendar's last day threw, and no report was written | RUN: the independent check | R1, Q8, Q14 |
| F46 | The other side of F29: a duration rounded down writes a step as over up to a millisecond before it was, so a sub-step begun at its end was after it, and went under the next step, though the file writes it before that one. One row of 19,485 in the simulation | RUN: `round-5/gates.txt`'s first run | R1 (6.1) |
| F47 | **Found by the code review.** An assertion that shares a written instant with a step's start was placed by time alone, against the file's order. In a file that writes its assertions among its steps, one written after the next step began went to the step that had ended, where 5.35.2 reads it right: 25 of 218 in the review's simulation. With `Promise.all` it also went there when several branches began in that instant, which put 499 of 3,164 notes under a wrong bar where 5.35.2 puts 412. Eight narrower faults came with it: a call after an own step that an untimed row follows read none; `--chronological` drew a reply under the next step's bar; one odd test turned the file's order for every test; a level that jumps looked one level up alone; a call's endless `durationMs` still stopped the warm-up pass; a user action's `durationMs` was not taken as its answer; a Background step with no duration took an untimed step's sub-step; the command's line counted titles and not scenarios | RUN: the review's cases and `round-5/gates.txt` | R1 (6.1, 6.3, 7) |
| F48 | A `durationMs` that measures nothing. Playwright's -1 (F40) was shown as its opposite, so a step that hung until its test timed out said it took 1 ms, on 5.35.2 too; far below zero it stopped the ingest or left the page unwritten; and a pair whose request has a `durationMs` and no timestamp stopped the build that first took one as an answer. It is no duration now | RUN: a fact that ingests 600 tests of broken records with fixed seeds, and 24,800 more by hand | R1 (7) |
| F49 | **Found by the last code review, with a simulation of its own over 147 kinds of tests file.** In files the plan's own simulation did not write, the build put steps and assertions where 5.35.2 does not. A step whose level jumps went under the previous top-level step as the next began. A step with no time moved after assertions written first, and its sub-steps left it. One test's records turned the order of the whole file, as did a file sorted newest first. A failing assertion went under a skipped step after its own, or under the next step where its step's duration is written in parts of a millisecond. One written beside a branch went into another. A fault as old as the call tree came up too: a step's bar was drawn as a part of the user action that ended as it began, above the calls the test had made by then. Steps under a wrong one, of 106,777: 7,489 on 5.35.2, 1,040 on the build before and 382 now, in no kind more than on 5.35.2. Assertions under a wrong one, of 72,472: 13,966, 11,789 and 9,183. Three things are left as they are: steps at once in a file sorted by time, whose sub-steps nothing tells apart (the wiki asks for depth first); a sub-step alone flagged `background`; and an assertion within a millisecond of an edge that rounding moved | RUN: `round-5/kinds.py`, `round-5/gates.txt` | R1 (6.1, 6.3, 7) |
The wiki's lines are at `Kronikol.wiki` `origin/master` `7f72c19`.

## 4. The underlying problem

**On an ingest lane nothing ever decides which step a call was made in.** In-process, the decision is made at the moment
of the call, from the flow of execution, and recorded as an id (#225's R1). Ingest has no flow, and the pipeline never
computes a substitute. The report therefore falls back to the walk over drawn bars, a positional reader that by design
sees only top-level rows. The issue's first symptom (a call in a child step reads its top-level step) is that fallback
doing what it says.

**The step tree is built from position too.** `level` is read as a flag (zero or not), because the contract was written as
"sub-step of the preceding top-level step" and the synthesizer keeps a single pointer. The issue's second symptom (a
grandchild listed one level up) is that pointer.

Both halves share the cause #223 named for in-process suites: a step has no identity, so steps, rows, bars and calls are
joined by position. #223 gave an in-process step an id, and #225 recorded on each call the id of the step it was made
in. Neither reached ingest, whose contract has no field for either. Everything downstream of the contract can only infer.

In one line: **the ingest contract has no identity for a step and no link from a call to its step, and the pipeline
infers neither; the walk over bars and the one-pointer tree are what inference by position looks like.** The fix therefore
has to:

1. decide each call's step once, at ingest, before the replay moves its time;
2. record that decision the way an in-process suite does (an id on each row, a stamp on each call), so the resolver and
   every reader already built for #225 work on ingest unchanged;
3. take it from the best evidence available: the call's time against a real tree for every producer, and (Q5) an explicit
   link from a producer that knows.

## 5. Why not the issue's suggestion as written

The issue suggests stamping each record from each step's time window, reusing `IngestAttribution.BuildStepWindows`, and
building a real tree from `level`. The tree half is right and is part of the fix. The stamp half does not work as stated:

1. **A stamp alone changes nothing.** The resolver reads a record's stamp only when the scenario's rows all carry ids
   (`if (collected is not null && log.OpenStep is { } open)`, ReportGenerator.cs:5436, with `collected` null whenever a row
   has no `CollectedId`, ReportGenerator.cs:5580). Ingested rows carry none, so stamped calls would still be walked. The
   rows need ids from the same source as the stamps.
2. **`BuildStepWindows` cannot be reused** (IngestAttribution.cs:468-490). It reads level 0 only, skips background and
   untimed steps, and gives no window to a step whose phase resolves to `Unknown` (IngestAttribution.cs:482-483). A step whose keyword
   says no phase takes the previous step's (IngestAttribution.cs:445-455), so a test none of whose steps says Given, When
   or Then, as with plain Playwright `test.step`s, gets no window at all. A step with no `durationMs` gets a zero-width window (IngestAttribution.cs:485). Its only output is a
   Setup/Action phase.
3. **Raw windows overlap.** A window of `[timestamp, timestamp + durationMs]` with the deepest window winning gives wrong
   answers wherever a step's duration runs past the next step's start, which three of the repo's own fixtures already do
   (N, J8, S10 in `tests/Kronikol.Tests/TestData/StepWalk/`; `notes/code-map.md`). A window has to end at the next step
   that starts at its own level or above, and inside its parent.
4. **Replay moves the times.** A record with no timestamp is given `UtcNow` when it is replayed
   (RequestResponseLogger.cs:87-88), so anything decided by time has to be decided before the replay
   (IngestPipeline.cs:595), not when the report is written.

5. **`level` and start order cannot carry a tree whose steps overlap.** Playwright runs `test.step`s under `Promise.all`,
   so a child of the first branch starts after the second branch has begun, and "the nearest earlier step one level up"
   picks the wrong parent: measured on a real run, it lists the child under the other branch (probe M). The file can
   carry it, as the reference reporter writes each step after its parent and before its parent's later children. Jest's
   and cucumber-js's steps do not overlap (`notes/producers.md`).
6. **Windows guess where some producers know.** A capture point that runs inside the test process knows the step exactly:
   Kronikol's own in-process log stamps it (RequestResponseLogger.cs:91-92), the Jest harness already carries the test id
   to every capture point through an `AsyncLocalStorage` scope, and cucumber-js's `BeforeStep` hook is given the
   `testStepId`. None of them can say so on the wire. Kronikol's own writer drops its stamp on purpose, because the id is
   a per-process counter (`StepIdentityIsNeverWrittenTests.Nor_does_a_record_on_the_ingest_feed`), so a suite written to
   NDJSON and ingested again loses every sub-step path it had (fixture S10 pins `/seed=0`).

So windows are the right tool where time is all there is, which is every call a tap captures out of process. They are not
the whole fix: they need ids on the rows, a real tree, clipped ends and a decision made before the replay, and they
cannot stand in for a producer that knows.

## 6. The fix

The rule, in one sentence: **ingest decides each call's step once, before the replay, from the best evidence it has, and
records it the way an in-process suite does, so the report reads an ingested scenario by identity and never by its
bars.** The resolver, `CollectedStepPaths` and every reader of `stepPath` stay as they are: #225's R3 already reads whole
paths for any scenario whose rows carry ids.

### 6.1 One tree, built once, from `level` as a depth

`BuildStepTree` keeps every step instead of one pointer. In start order, each step at level L > 0 goes under the step above its level that it ran in, or
becomes a row where there is none. So a grandchild is `0.0.0`, and a step after a child goes back to the right depth.

**Start order** is the timestamp, then the level, then the place in the file. The level breaks a tie because a producer
that writes each step as it ends writes a child before its parent, and a child that starts in its parent's millisecond
then became a row of its own and pulled the next child under the wrong parent (probe K, `k-tie`). **An untimed record
keeps its place in the file**, a step right after the step of its test before it and an assertion after either, where today it is sorted first: an untimed child became
a top-level row and every later index moved (probe E, `e-step-l1`, `e-step-l0`). Its place in the file is the only
evidence of where it ran.

**A step's parent.** Of the steps above its level that began no later, time says which may have run when it began: those whose own window (6.3, before any
cut at a parent's end) holds its start, their end as written, not trimmed, **and a millisecond past it** (F43, F44, F46). Several can, as the branches of a
`Promise.all` do, or a step that ends and the one that begins in one millisecond. Time cannot tell those apart, and the file's order can: the parent is
the nearest before the step in the file, or in a file that writes steps as they end the nearest after it (F42). The level has a word in three cases (F49):

- The nearest can be further up than another. One deeper that surely ran is the parent then, and so is one no surer than the nearest, unless the file has
  the nearest begin after that one had ended. So a level that jumps (0, then 2) goes one level down from the step that was running (Q2).
- Where all that may have run is further up than the nearest, the nearest is the parent though it was over: the level says that its duration is short.
- With none on that side of the file it is the last that may have run, wherever it is written, or else the last that began.

An untimed step goes under the step before it in the file, or the nearest around that one above its level.

**What the file's order is, its tests vote on** (F42, F47, F49), a test's own votes first: so one odd test turns no other, and two producers' files can be put
together. A sub-step votes that steps are written as they end where it began inside a step one level up and all that may have run there are written
after it, or where no step above its level is written before it at all; and the mirror of each votes that a step is written after the one it ran in. An
assertion votes that assertions are written as they are made where it stands after one step and before another that had begun by then, and that they
are written after the steps where the last step before it began later than it did. A file more of whose top-level steps are written after one that
began once they had ended than before it has them newest first, as a log store can return them, and is read as sorted by time.

The reference reporter writes each
step after its parent and before its parent's later children, so a branch's child is listed under its own branch: 8 of
8 real tests (probe M, `results/spec-r1e-playwright.txt`), where start order alone listed it under the later-started
branch in the two with `Promise.all`. Background rows and the scenario's own rows are one list for this choice, and a
step under a Background row is a Background row: the reference reporter writes a step nested in a playwright-bdd
Background step at level 1 with no `background` flag (F27), which otherwise became a row of the scenario's own whose
calls read none (review 2, `probes/N-bdd-background-child`).

- **A step with `level > 0` and nothing open** stays a row that draws no bar, as today (FeatureSynthesizer.cs:445-448).
- **A negative level** is read three ways today: a row in the tree, no bar, no window (`notes/code-map.md`). It is read as 0 where the tests file draws the bars (Q3).
- **A level above 25** is read as 25 (F36). The report is written and drawn by recursion, so a level that only goes up took the
  whole ingest down. At 25 the data file also stays inside the 64 levels at which `System.Text.Json` stops reading by default.
- **An untimed step** has no window. A call is never read into it by time.
- **An assertion** goes under the step whose window holds its time, by 6.3's items 1 and 2, where today it goes under
  the last top-level step before it. Where no window holds it, or top-level steps ran at once, it keeps today's place
  (Q4). **In the instant a step ended in** (F43) an assertion is most often the last thing that step did, but it can be the next step's first.
  It is the next step's where the file writes assertions as they are made and has it after that step (in a file that writes steps as they end: before that
  step, with none that began earlier written after it), and then no step written after it holds it, a branch that ran at the time included. Where that
  step began beside another, as branches do, the assertion goes as a call would, under the step they ran in or none, and never under the step that had
  ended. Where the file writes its assertions before its steps, as the reference reporter does, or after them, or nothing shows which, its order says
  nothing of a sub-step, and the assertion goes where both would put it, under the step around them, or at the top level under the step that ended;
  where steps of several branches ended then, under the step around them all (F47). A step ends in an instant that another begins in also where it is
  written as over less than a millisecond before, and one of less than a millisecond is over in the instant it began in (F49). With no step running, or
  several at once, the assertion goes under the last top-level step before it, and never under one that was skipped. An in-process assertion goes under the deepest open step (StepCollector.cs:630-631), and one with nothing open
  is not listed (StepCollector.cs:756-758).

Each scenario's tree is built once, and both the stamp pass (6.3) and the scenario's step list read it, so the steps the
calls are matched against are the steps the report lists. The rule it is built by is its regime's (6.3): the rule above
where the tests file draws the bars, today's top level where the capture does, and today's builder for a scenario the
Cucumber lane owns. Two builders of one regime would drift.

### 6.2 Each row gets an id

Each row is given an id when its test's tree is built. The ids come from the process-wide counter that in-process steps use (StepCollector.cs:192), through a new
internal accessor, so an id is never 0, which means no step. An ingest run inside a host process also never
shares an id with one of the host's own steps in the log store. Background rows, the scenario's own rows and its assertions take ids from one
sequence, in start order. Every row gets one, rows that draw no bar and assertion rows included: a top-level row that ran without one sends the
whole scenario back to the walk (ReportGenerator.cs:5580), and a sub-step without one cannot be named by a stamp. The ids are never written to any file, which
`StepIdentityIsNeverWrittenTests` already holds.

### 6.3 Each call is stamped before the replay

**The order of the passes.**

- Each test's tree (6.1) is built with its ids right after earlier attempts are dropped (IngestPipeline.cs:574).
- Then the bars are drawn (`AddDiagramMarkers`, IngestPipeline.cs:579), and each bar is stamped with its row's id.
- The calls are stamped after `AddSetupBoundaries` (IngestPipeline.cs:580-587) and before `Order` and `Replay`
  (594-595).
- A stamp travels on an internal field of `InteractionRecord` that is never serialized, and `Replay` copies it to the
  logged call's `OpenStep`.
- `FeatureSynthesizer.Build` takes the trees already built, so the rows the report lists are the rows the calls were
  matched against.
- The sort at FeatureSynthesizer.cs:98 decides a scenario's name, end and status, not its rows, and is left as it is.

**Which scenarios the pass reads.**

- **Where the tests file draws the bars**, windows decide at every depth. This is the case for the reference Playwright
  reporter, the one producer that writes nested steps. The Jest harness writes a tests file too, with no `level`, and
  Kronikol itself writes none: its in-process projection writes the capture alone (`ConfiguredLightBddScope.ProjectNdjson`).
  Each bar stands at its step's own timestamp, so the walk's answer at the top level is already a comparison of times.
  A window makes it exact and takes it deeper.
- **Where the capture draws its own step bars** (`kind: step` records, or `marker` records of kind Step, by the
  condition `AddDiagramMarkers` uses, IngestPipeline.cs:1309-1322), the top-level rows are exactly today's. The builder keeps today's order (untimed records first), today's reading of a negative level, today's handling of a tie and
  today's top level, in which a level-1 step with nothing open becomes the current top (FeatureSynthesizer.cs:450-451).
  Only below that does it nest by level: a step at level 2 or deeper goes under its level-1 step. A plain stack would
  change a top-level row where two such level-1 steps follow each other (prototype). Nothing is stamped, so the walk pairs the same bars with the same rows. Those bars are records on the
  capture's clock and the better evidence for the top level, and the tests file's times there can be placeholders: 26 of
  the repo's fixtures of that shape put every row in the first 4 ms while the capture's bars and calls start at 90 ms
  (`results/spec-r1.txt`). The model assumes these scenarios read as published. The fact over all of them, run through
  the built tool, is the proof (§8.2): fixture S11 is the case that would move if the order changed there.
- **Scenarios the Cucumber lane owns** are left as published. Its merger rebuilds their rows (CucumberFeatureMerger.cs:62-75), and Cucumber steps do not nest.
  They keep today's builder, in whose order the merger carries their attachments over (CucumberFeatureMerger.cs:304-310).

**The window of a step** opens at its timestamp. Where it ends:

- `timestamp + durationMs`;
- the instant itself, when `durationMs` is 0. Such a step holds a call of that instant only when the call was answered in it too,
  or never (F33): a step awaits its calls, so one answered later was made by the step around it;
- with a negative `durationMs`, the start of the next step at the same depth or shallower, or no end. Playwright leaves -1 in a step
  that never ended, as when the test timed out inside it (F40), and its calls are the ones a reader of that failure wants;
- with no `durationMs` at all, for a top-level step, the start of the next top-level step. The Jest harness and the reference
  reporter's actions assume this, and the Cucumber lane does it for assertions (CucumberFeatureSynthesizer.cs:699-707). A Background row's next row may be
  the scenario's own first row.

**A nested step with no `durationMs` has no known end** (F34, Q16). It may have ended before anything that follows, so a call or an
assertion that its window would hold until the next step at its depth or above reads the step above it. It is still a row, still closes
the step before it, and a child of its own that has a duration still holds its calls. The first form of this plan ran it to its parent's end.
That named a deep step it could not be sure of, which is what item 2 below refuses to do.

**A call written in whole milliseconds is compared in whole milliseconds** (F35): the steps' edges are cut to the millisecond for
it. Where that puts a call before its own top-level step's bar, the replay draws it below the bar.

**An end up to 1 ms past the start of a later step at its level or above is that start** (F29). Times written in whole
milliseconds make that much overlap out of steps that ran one after the other, and no more: with a start cut down to the
millisecond and a duration rounded to the nearest or up, the end passes the next start by 1 ms at most. The trim is made
where the windows that calls are read by are built, so the reading of a call and the overlap line use the trimmed end. The parent choice (6.1) does
not: trimmed, a step of a millisecond or less held nothing and lost its sub-steps (F44). The price is that two branches that truly overlapped by a millisecond or
less read as one after the other. Real `Promise.all` branches overlapped by 58 to 92 ms (probe M).

Every window is then cut at its parent's end, as a step cannot outlive the step it ran in. A step with its own
`durationMs` is not cut at its next sibling's start, as that is the one sign that two steps ran at once. A window holds its start and not its end, except a step of `durationMs` 0, which holds its one
instant as said above. A step awaits its own calls, so their requests reach the capture before it ends, and a call in the millisecond
a step ended is the next thing's. Held at both ends, a `Promise.all` branch's last call, made in the millisecond the
other branch ended, read as their parent (probe M, runs 1 and 2). A test's window keeps both ends (IngestAttribution.cs:399, 422): this rule is the steps'.

**A call is judged at the earlier of its pair's timestamps.** The pair is taken as the resolver takes it: a response goes with the latest earlier request of the same id (ReportGenerator.cs:5499-5524;
an empty id is read as test, URI and time, InteractionRecord.cs:304-306). Then:

1. **Of the steps whose windows hold that time, the one that started last wins**, and of two that started at the same
   instant, the deeper one. Ingest's phase windows pick the latest-started too (IngestAttribution.cs:578);
   depth breaks a tie only here, as only here are steps nested. It gives a call
   at a step's first instant to that step, not to the step before or to its last child (F7).
2. **Two siblings whose windows both hold the time ran at once**, as Playwright's `Promise.all` over `test.step`
   does. The call reads their parent, the nearest step they share, or none at the top level. That is how an in-process
   call made outside its flow reads several steps running (`StepCollector.OrdinalOfOpenStep`), with one difference. In process,
   once a framework's next step starts, a step an earlier one left running is passed over (StepCollector.cs:181-183, 654).
   Ingest cannot tell such a step from a branch of a `Promise.all`, so a call made while it runs on reads none at the top level (F39).
   Two siblings that both hold a time ran at once, so one pass over the steps that hold it finds them (F38). A deeper step that starts while both run is listed under its own branch (6.1), but no call is read into it.
   R1 never names a deep step it cannot be sure of (F23). Ingest prints one
   line naming the scenarios where steps overlap (Q12; §7 has its cap).
3. **A call no window holds** reads the last top-level row that started before it, Background rows included. That is
   what an in-process call made with nothing open reads (`StepCollector.OrdinalOfOpenStep`, its `LastTopLevel`) and,
   for a call between two steps, what the walk gives it today. Before any step it reads none (Q9). The exception is a
   Background row that an untimed step of the scenario's own follows. The call may then be the untimed row's, nothing says which, and it reads none, as
   it does today (fixture Z8). After an own row it reads that row, as today (F47).
4. **A call with no timestamp at all** gets no stamp. The resolver reads it after the record before it, as today.
5. **A bar sorts before a call of the same instant.** This happens in `Order`'s sort alone, not in the comparer that
   other passes share. Today a call made in the millisecond its step starts is drawn above the step's bar and reads the
   step before (probe D, `first-instant` and `at-l0-boundary`). In-process the bar is logged first. And at one instant what belongs to an
   earlier step comes first, a reply that lands as the next step begins and the note of its last assertion included (F47). With the stamp
   alone, the data would name the step and the diagram would draw the call above it. Everything else at that instant keeps its order. So a Setup boundary placed from the steps
   follows its bar, as in-process, where the bar is drawn first and closes the Setup partition (StepCollector.cs:278-280),
   and one placed from the calls' phases keeps its place before the first Action call (IngestPipeline.cs:1405-1409). The
   two boundaries are the same record, so a rule that ranked a boundary would move both: the prototype ranks every
   boundary first, and draws a Setup call of the first Action call's instant after it.

**An ingest stamp takes no part in the trace join.** The resolver moves a request stamped with what was open to the step
of the request it ran inside, on the same Kronikol trace (ReportGenerator.cs:5489-5523). Its own doc says two calls
cannot be told apart when their whole test shares one trace (ReportGenerator.cs:5495). The reference Playwright fixture
puts one trace on every call of a test, so the join would move the test's own calls between steps. A window is the whole evidence here, and the stamp is marked as its flow's own step (`OpenStepIsItsFlows`), which the
join leaves alone. The mark carries weight: on a case of two callers on one trace, R1 reads the test's call at `0.0`,
and without the mark at `0` under `--chronological` (prototype). In probe L, the onward call made at 10.0 inside a
request from 9.0 reads When by its window. The in-process rule gives the same answer, as its caller's step had ended.

**The bars ingest draws are stamped with their rows' ids**, so a bar is matched by id and never by its text. For ingest,
that removes two faults the #225 plan found in the walk: labels the bar rewrites, and rows that draw no bar putting the
count out.

**The replay must neither ask the live `StepCollector` nor note its calls there** (F14). Today it asks for the open step
whenever a record has no stamp, and notes every record under the caller's step (`OpenStepOf` and `NoteCall`,
RequestResponseLogger.cs:91-93). Run inside a host's test of the same id, a replayed call takes the host's step, and the
host step lists it among its calls in flight. Under R1 the ingest stamp's mark is what `NoteCall` reads
(StepCollector.cs:557), so it would file every ingested request there. The replay logs with neither.

### 6.4 What a reader sees

- A call made in a child step reads the child (`0.0`), a grandchild's reads `0.0.0`, and a parent's own call made after its children ended reads the parent (`0`). A call made in a nested
  step with no `durationMs` stops at the step above it, as it does today, so a producer that wants it deeper writes the duration.
- `steps`, `failures`, `flow`, `interactions --step`, `--group-by step` and `Failures.md` follow, as they already read whole
  paths (`notes/code-map.md` §6).
- The report page lists a grandchild under its child. The diagram draws the same bars as before, and one for a negative-level step (Q3):
  only top-level steps draw one, as #225's Q2 left them.

### 6.5 Where a producer knows: an exact link (R2, a question)

Two optional fields would let a producer say what it knows instead of leaving ingest to infer it:

- **`id` and `parentId` on a `step` record** give the exact tree, overlapping steps included. The reference Playwright
  reporter has every step's `parent` when it writes the file (`notes/producers.md`).
- **`stepId` on a captured call** names the step the call was made in. Only a capture point inside the test process can
  fill it: Kronikol's own writer, the Jest harness, a cucumber-js hook. A tap cannot.
- **The reference reporter knows more than it writes.** Playwright lists each API call a test makes itself as a `pw:api` step inside
  the `test.step` that made it, which is how the probes here establish the truth. A reporter that paired those steps with the tap's
  records, by method, URL and time, could name the step of a test's own calls even while steps overlap. Not measured.

With them, a link beats a window and a window beats the walk. The writer side would write an id of the producer's own,
never Kronikol's per-process counter. This is new contract surface, so a minor release, and it pays off only when
producers write it. It is a question for the owner (Q5), not part of the fix for #240.

## 7. Releases

| Release | Kind | What | Closes |
|---|---|---|---|
| **R1** | Minor (Q1) | 6.1 to 6.4: the tree from `level` as a depth, an id on each row, each call stamped before the replay, the bars stamped, the replay kept off the live `StepCollector`. The wiki and XML doc corrections ride with it | **#240** |
| R2 | Minor, only on Q5 | 6.5: optional `id` and `parentId` on `step` records and `stepId` on captured calls, a link beating a window | Its own issue, if Q5 says so |

R1 adds no option, type or member and no field to the contract. It changes what ingest writes for calls made in
sub-steps, which the issue reports as a bug and two wiki pages document as the rule. 5.30.0 shipped the same reading in
process as a minor, as a reader got something it could not before, so the plan recommends a minor (Q1). CLAUDE.md's
rule for a fix that changes observable behaviour would make it a patch, which is why Q1 asks.

### R1 edit sites (at `55999241`)

- `src/Kronikol/Ingestion/FeatureSynthesizer.cs`: `BuildStepTree` (421-461) and its XML doc (409-415); `Build` (192-193)
  takes the trees the stamp pass built, and its public overload, which gets none, builds them from the records in file
  order, as the sort at :98 cannot keep an untimed record in place.
  `BuildStep` and `BuildAssertionStep` (private) become internal for the pass.
- `src/Kronikol/Ingestion/TestRunRecord.cs`: `Level`'s XML doc (85); `IsDiagramMarker` (237-241) on Q3, with an internal
  reading as published for the capture regime and the Cucumber builder.
- A new internal pass beside `IngestAttribution`. The trees with their ids are built after `DropEarlierAttempts` (574)
  and before `AddDiagramMarkers` (579), in `src/Kronikol/Ingestion/IngestPipeline.cs`. The calls are stamped between
  `AddSetupBoundaries` (580-587) and `Order` (594), on an internal field of `InteractionRecord` that `Replay` copies to
  `OpenStep`. It reads a scenario
  only where the tests file draws the bars, by the condition `AddDiagramMarkers` uses to choose the capture's bars (1309-1322), moved into a
  method both call before the trees are built. A bar finds its row by reference, as `TestRunRecord` compares by value and
  two rows can be equal (fixture K1). `AddDiagramMarkers` (1309-1338) stamps the bars it draws. `Order` (1445-1466) puts a bar before every other record of its instant, in its own sort and
  not in the timestamp comparer other passes share; the rest keep their order. `Replay` (around 1497) logs without asking or noting the `StepCollector`, and sets the trace-join mark (6.3).
  Assertion notes are not stamped, as nothing reads a note's stamp. One of a step that ended in the instant the next one began goes above that bar
  (F43), and every other keeps its place at its instant, after the bar. (This plan said they were stamped and ordered as bars are, until round 4. Review 2 had misread the prototype.)
- `src/Kronikol/Tracking/RequestResponseLogger.cs`: an internal way to log a replayed record that neither asks for nor
  notes the live flow's step (91-93), and an untimed record keeps no made-up duration (87-88, F18, Q10).
- `src/Kronikol/Tracking/StepCollector.cs`: an internal accessor for the id counter (192).
- `src/Kronikol/Ingestion/InteractionRecord.cs`: the internal stamp field, never serialized, and the pair key the pass
  shares with the resolver. Two more internal fields serve the replay's order alone: the time of a call's own bar where F35 has to draw the call
  below it, and an assertion's note, and which top-level step a record belongs to, by which what shares an instant is drawn step by step (F43, F47). A
  marker of the capture's own stays above the bar of its instant.
- `src/Kronikol/Ingestion/IngestPipeline.cs`, the call tree: a marker at the end of a user action, or up to a millisecond before it, is not nested in it (F49).
- `src/Kronikol/Ingestion/IngestTime.cs`, new and internal: the comparison in whole milliseconds (F35), which the tree and the phase
  windows share, and a `durationMs` past the calendar's end or any time span (F45), which every place that adds one now takes.
- #232, released as 5.34.3, sends requests through a new internal `OpenCall` and `LogPair` and leaves
  `RequestResponseLogger.Log` as it is, so R1's replay change keeps its place (87-93).
- `IngestAttribution.BuildStepWindows` (468-490) keeps its choice of steps, the top-level ones that say a phase (#224's
  ground). On Q8 a step with no `durationMs`, or a negative one, runs to its test's next top-level step. The rule is written there again,
  as phases are given before any tree is built. `FindPhase` compares a whole-millisecond call in whole milliseconds too (F45). It applies only where the tests file draws the bars (F41): the pipeline passes the
  tests whose capture draws its own to an internal overload, and those keep today's instant.
- Docs:
  - `CHANGELOG.md`.
  - The wiki: `Ingesting-External-Captures.md` (113-114, the window rule and its limits; 108, whose example nested step should
    carry a `durationMs`, F34; 637-638 and 656, which say a step with no `durationMs` is an instant, Q8), `Integration-Playwright.md`
    (97, depth is kept) and `Step-Tracking.md` (399, which says an ingested call reads the top-level step, and 778).
    - The skill's sentences (`SKILL.md:173`, `references/commands.md:21`), in both copies, which `SkillDriftTests` keeps
    identical, and the wiki's `Generated-Reports.md:426` (`stepPath`).

  Each place states the three limits: a capture that draws its own bars keeps the top level, the Cucumber lane keeps
  its own steps, and a call made while steps overlap reads their parent.
- `src/Kronikol.Tool/IngestCommand.cs`: one line for the run, naming the scenarios whose steps overlap, beside the
  blank-specifications line (`ExplainBlankSpecifications`), on Q12, read from an internal member of `IngestResult`, so the
  public result gains nothing. It names ten and counts the rest. `ListCapSourceTests` read only the query's files, so it now reads the tool's
  folder too, and this cap and the three it found there are in `ListCapRegistry`.
- Left as they are: `FeatureSynthesizer.cs:98`, the sort that decides a scenario's name, end and status; the Cucumber
  merger (CucumberFeatureMerger.cs:62-75), whose scenarios the pass skips.
- Kronikol4J: nothing to mirror, as it has no ingest (`notes/producers.md`). Its `docs/REMAINING_PARITY.md` still takes a line that
  says so, as it has for every .NET release.

## 8. Tests

### 8.1 What the suite pins today

`StepWalkTests` reads 174 ingest fixtures. Seven carry a `level` above 0, and they pin today's answers: N
`/inner=0`, K1 `/x=1`, J8 `/n=1`, Z4 `/inner=-`, S10 `/seed=0` (StepWalkTests.cs:200-420). The two fixtures with #240's
own shapes, `labels/all`'s `nested` and `deep`, are not pinned at all (F24). `IngestPipelineTests.cs:342-418` pins that a
level-1 step draws no bar and is listed as a sub-step. Nothing pins a depth of 2 or more.

### 8.2 Facts, red first

Each is written first and run red on 5.31.2, then made green. The failure message is read every time, so a fact never
fails for the wrong reason.

- **#240's shapes**, in `StepWalkTests`: `nested` reads `parent-own=0 first-child=0.0 second-child=0.1 next=1`, and `deep`
  reads `child=0.0 grandchild=0.0.0` with the grandchild listed at `0.0.0`.
- **The probe cases as fixtures:** the inputs of `probes/B` to `probes/L` move into `TestData/StepWalk/levels/`, each
  with its answer under R1: depth 3 and siblings with children (B); boundaries, a gap (Q9) and a straddling pair (D);
  no `durationMs`, a half-timed pair and untimed steps in file order (E); a jump (Q2), an orphan and a negative level
  (Q3) (F); a Background with a child and an assertion in a child (Q4) (G); steps written as they end, with and without a
  tie (K); overlapping windows (C): under 6.3's item 2, the call made while
  two level-1 siblings both run reads their parent (`0`), and the one made while two top-level steps both run reads none. Probe M's three runs join them, with Playwright's
  own trees and the answers of `results/spec-r1e-playwright.txt`. Probe L's calls around UI actions read by
  their time in both orders (F25), and probe N's unflagged Background child is listed and read at `b0.0` (F27).
- **The fixtures that move**, by the model (`results/spec-r1e.txt`: of 193 lines, 178 read as today, 7 move, 4 are
  marked suspect and 4 have no pin), and by the prototype, which fails exactly these 11 fixtures' facts and `IngestPipelineTests.cs:403-412`. Each move is read, and its reason goes into the commit and the plan's log:
  - **N and K1**: #240's own. A call in a child reads the child (`/inner` `0` to `0.0`, `/x` `1` to `1.0`).
  - **X1**: a call made during a Background row reads it (`b0`), where it read none (F8).
  - **X4, L2 and L1**: an untimed row keeps its place in the file (F5), so the same row has a new number. In L1 the three
    scenarios then share their first two rows, and the guessed Background takes them (Q11).
  - **K5**: three rows stamped at one instant, each lasting 100 ms, ran at once by their times, so their call reads none.
  - **J8, Z4, J6 and O** (the 4 suspect lines): their made-up durations overlap. They are rows of 100 ms or more, started
    20 to 50 ms apart. R1 reads such rows as running at once, and their calls in the overlaps read none, as all of
    them are top-level rows (Q12). The reference reporter's durations are measured, and the Jest harness's run to the next step,
    so neither writes this shape.
  - X2 reads as its pin again, since its two overlapping Background rows give its call none.

  None of the 109 scenarios whose capture draws its own bars moves: the model assumes it, the prototype passes every one
  of their facts (S11 included), and the next fact keeps it.
- **Rounded ends (F29)**, each red on the build as it stood: the inputs `round-top`, `round-child`, `round-frac`,
  `round-three` and `round-past-a-third` of `round-3/adversarial/`, with the answers
  under `R1+trim` in `adversarial.txt`. `kronikol ingest` prints no overlap line for the first four. `promise-all-real`
  reads as before the trim, so the fact fails if the trim takes a real overlap. `round-written-at-end` fits a file that writes each step after its
  parent just as well, and there reads the other way; the fact has one that shows its order, and one that takes it from another test of the file.
- **The regime holds:** every fixture whose capture draws its own step bars reads exactly as on 5.31.2. This is one fact
  over all of them, which fails if none is found.
- **`BuildStepTree`**, through its public overload: the stack, start order with level ties, untimed records in file
  order.
- **The diagram:** a bar sorts before a call of the same instant (probe D's source, through `query diagram --out`), and a sub-step still draws no bar. A boundary placed from the steps follows its bar, and one placed
  from the calls' phases keeps its place before the first Action call, with a Setup call of the same instant drawn
  before it.
- **`Failures.md` and the query verbs:** probe J's failing steps are named at `0`, `0.0` and `0.0.0`, where 5.31.2 wrote
  `0.1` for the grandchild; `query failures` puts each call under its own step; `query steps` lists `0.0.0`;
  `interactions --step 0.0.0` and `--group-by step` find its one call. The digest's table still lists the four calls of the
  failing steps (Q13). Probe M's failing test is the real shape: Playwright marks each ancestor failed with the same
  error, and adds a failed assertion.
- **F14, the host's step:** `IngestPipeline.Run` is called inside a test whose step is open under the same test id as an
  ingested test with an untimed call and a request never answered (a `kind: ui` record), as an answered call clears its
  entry (StepCollector.cs:552-555). The replayed records carry no host step, and the host step holds none of them in
  flight. The first half ran on the prototype (`IngestHostStepTests`): red on 5.31.2 and on R1 with the replay still
  asking, green on R1. The second half is read, not run. A fact on step paths cannot catch either, as no path changes.
- **`IngestPipelineTests.cs:403-412`** stays as it is. It lists two assertions beside a nested step that has no `durationMs`,
  which is where Q4 and Q16 put them. The build changed this fact to list them under the nested step (F34), so it goes back.
- **`IngestCommandTests.Ingest_prints_a_phase_count_of_zero`** moves with Q8: its step now needs a `durationMs` of 0 to hold no call.
- **Round 4's corrections**, each but the last red on the build as it stands:
  - F33: `zero-duration-child` gives its 0 ms step a call answered in its instant, which reads it, and one answered 50 ms later, which
    reads the parent. `A_step_of_no_duration_holds_its_one_instant` pins the second under the 0 ms step today.
  - F34: the wiki's example as a fixture, its assertions beside the nested step. Fixture `levels/E-untimed`'s `/child-own` reads `0`, where
    the build pins `0.0`. `no-keyword-child-only` of `round-3/adversarial/` reads `0` for every call its children hold.
  - F35: `round-4/sim/`'s `net-steps+js-tap` at seed 23, every call exact, and the diagram draws each such call below its step's bar.
  - F36: a test whose level climbs to 2,000 ingests, and lists its steps 25 deep.
  - F41: `round-4/limits/phase.py`'s four cases.
  - F43: runs `q1` to `q7` of `round-4/edges/`, no sub-step or assertion under a wrong step but the 3 of 40 in a `Then` that holds nothing but
    expects, and a note of the step before drawn above the next bar.
  - F44 and F45: the three cases of `round-4/edges/short.py`.
  - F42: a 0 ms step and the next, written as they end in one millisecond.
  - F40: the timed-out tests `t2` and `t10` of `round-4/stuck/` read exactly. These are green on the build, and pin the negative duration.

  Two of the build's own facts change for these rules, the ones named under F33 and F34. With all of round 4's corrections in, the
  other 416 of the 419 facts in the step and ingest classes pass unchanged.

  As built, these are `IngestStepTreeTests`, whose cases are one line each, and eight fixtures under `TestData/StepWalk/known/` with a `truth.txt`: six
  cut from the simulation (`round-4/sim/cut_truth.py`), one from runs `q1` to `q7` (`round-4/edges/cut_fixture.py`, 29 tests) and one with `t2` and `t10`
  (`round-4/stuck/cut_fixture.py`). 186 of the 594 facts in the changed classes fail on 5.36.5's code, and 35 of 379 on R1 as first built, where a test 2,000 levels deep
  overflows the stack (`round-5/red.txt`).
- **F18:** an untimed call has no duration in the data file.
- **Q8:** with `--phase-from-steps`, a step with no `durationMs` gives its calls its phase, where the tests file draws the bars.
- **Ids are never written:** `StepIdentityIsNeverWrittenTests` gains an ingested run, and two ingests of one input with no untimed call write the same data file, the
  fields that record when it was written left out. An untimed call takes the replay's clock as its time (F18), on 5.31.2 too.

### 8.3 Playwright

The report page of an ingested run lists a grandchild under its child, three levels deep. A failing grandchild is marked
at its own depth. The page is a real ingest's local HTML, as the E2E rules require.

### 8.4 Measured gates

- **The model is the executable spec.** `spec/r1f_rule.py`'s answers on every fixture (`results/spec-r1f.txt`), every
  probe case (`results/spec-r1f-probes.txt`) and probe M (`results/spec-r1f-playwright.txt`) are the answers the built tool
  must give. The prototype gave them all but probe N's, which came after it. A control run of the same comparison on 5.31.2 shows the differences, each of a
  shape §3 names.
- **A real producer, unchanged where it has no levels.** The Jest harness of `INGEST_FIDELITY_PLAN.harness/otel-jest/`
  writes a tests file with times and no `level`. Every call keeps its step, except calls of F7's shape and the calls made
  inside one. **Run 2026-11-08** (`round-3/jest/RESULT.md`): of 24 calls, 9 the same and 15 moved, 5 of them F7's and
  10 nested in those. The build is right on all 24. The gate first named F8 and F11 as exceptions, and neither occurs here.
- **A real producer with levels** (run: probe M, `probes/M-playwright/RESULT.md`). Playwright 1.62.1 through the
  reference reporter, 8 tests and 46 calls a run, three runs, each call's true step taken from Playwright's own tree.
  On 5.31.2: 26 calls exact, 18 stop at an ancestor, 2 name a wrong step (a top-level `Promise.all` branch's calls
  read the other branch). By the model of R1 (`results/spec-r1e-playwright.txt`): 37 exact, 5 stop at an ancestor
  (calls inside a nested `Promise.all`, read as its parent), 4 read no step (made while two top-level steps ran at
  once) and none wrong, in all three runs, with every test's tree Playwright's own. R1's execution runs probe M's
  case folders through the built tool, which must give these answers.
- **Scale** (run on the prototype): 1,000 calls under 300 steps in one test, best of 5: 1.191 s on published 5.31.2 and
  1.146 s on R1. The pass itself took 24 ms, and 1.1 s at ten times the size in Debug, as it scans each of a test's
  windows for each call. An index by top-level window would make it logarithmic, if a suite needs it. R1's execution
  runs the bench again.
  **Run on the build:** best of 7, 0.955 s against published 5.35.0's 0.934 s, so 2% slower; at ten times the size 4.72 s against 4.56 s.
  Measured again in round 4 as processor time, best of five, on a suite of the same size: 2.09 s on 5.35.2, 2.20 s as built, 2.30 s with the
  corrections, so 5 and 10% slower. The corrected code looks a step up by its id with a scan for every call, which a table would save.
- **Skew** (run on the prototype, and the same on the build): probes B, D, G and L with every call shifted by +50 ms and by -50 ms. R1 moves 6 of
  126 call readings, 3 each way, and 5.31.2 moves 3, all at +50 ms. Every move is a call within 50 ms of a boundary:
  5.31.2 compares the clocks at top-level starts alone, R1 at starts and ends at every depth.
- **Against a known truth** (`round-4/sim/`). `sim.py` runs simulated tests to the microsecond, writes their steps and calls as real producers
  and captures do, and grades every call: exact, an ancestor, none, or wrong. Ranges over two to nine runs of 390 to 3,100 calls:

  | Steps, and capture | 5.35.2 exact / wrong | R1 as built | with the corrections |
  |---|---|---|---|
  | Playwright's, a millisecond tap | 16 to 22% / 10 to 15% | 99.5 to 99.9% / 0 to 0.5% | 99.9 to 100% / 0 |
  | Playwright's, a .NET tap | 27 to 35% / 0 to 0.1% | 99.6 to 100% / 0 to 0.3% | 99.6 to 100% / 0 to 0.3% |
  | Flat and very fast, a millisecond tap | 62 to 69% / 21 to 27% | 98 to 99.6% / 0.4 to 1.9% | 98.5 to 99.6% / 0.4 to 1.5% |
  | Flat and very fast, a .NET tap | 98 to 99.7% / 0.3 to 1.7% | 98 to 99% / 0.9 to 2.1% | 98 to 99% / 1 to 2.1% |
  | Playwright's with `Promise.all` | 10 to 13% / 10 to 20% | 20 to 26% / 0 to 0.1% | 20 to 29% / 0 to 0.1% |
  | Rounded durations (F29) | 28 to 32% / 0 | 93 to 98% / 0 to 0.3% | 99 to 99.9% / 0 to 0.3% |
  | Finer than the capture (F35) | 17 to 22% / 9 to 14% | 71 to 73% / 15 to 16% | 99.6 to 100% / 0 to 0.1% |
  | No `durationMs` (F34) | 26 to 31% / 0 to 0.1% | 82 to 86% / 14 to 19% | 26 to 31% / 0 to 0.1% |

  Under `Promise.all` most other calls read an ancestor, or none at the top level, as item 2 of 6.3 says they must. The release runs these
  again, on the built tool. No call may read worse than on 5.35.2 but within 1 ms of a step's written edge or while steps overlap
  (`round-4/sim/worse.py`), no row may sit under a wrong parent where 5.35.2 has it right, and the model must agree on every call and tree.
  **Run again on the released code** (`round-5/`): 42,518 calls on five seeds, beside 5.35.2. No row of 19,485 is under a wrong parent, where 5.35.2 has 8,304. Where steps run one
  after another and write `durationMs`, 97.2 to 100% of calls read exactly their own step. With `Promise.all` 0.1% at most read a wrong one and 19 to 30%
  none, where 5.35.2 reads 15 to 23% wrong: 3,051 calls of 9,839 read better there and 1,205 worse, as none is worse than the step above. Elsewhere 43 calls
  read worse, each within a millisecond of a step's edge. The model gives the build's answer on 76,996 calls and 4,000 random trees. Assertions are graded
  too, 13,804 in nine shapes of file: 487 under a wrong step where 5.35.2 has 1,231, and no shape has more than it had. And the last review's 147 kinds of file (F49).
- **What a step does last** (`round-4/edges/`): seven real Playwright runs, each sub-step and `expect` against Playwright's own tree. The simulation grades
  calls and rows but writes no assertion, and the model shares the build's rule, so neither can stand in for this one.

  | Listed under a wrong step | 5.35.2 | R1 as built | with the corrections |
  |---|---|---|---|
  | An `expect` that ends a step | 0 of 96 | 30 | 0 |
  | The same in nested steps | 0 of 80, 60 at an ancestor | 23, 25 at an ancestor | 0, 48 at an ancestor |
  | A quick sub-step that ends a step | 0 of 120 | 22 | 0 |
  | Sub-steps of a quick `Promise.all` branch | 0 of 120, 40 at an ancestor | 33 | 0 |
  | A sub-step nobody awaits, begun as its step ends | 0 of 16 | 7 | 0 |
  | An `expect` that is all its step holds | 13 of 40 | 10 | 3 |
- **A real producer whose steps end badly** (`round-4/stuck/`): 30 calls, of which R1 reads 23 exactly, 3 at an ancestor, 3 at none (F39) and 1
  at the step running when the page sent it. 5.35.2 reads 13 exactly, 14 at an ancestor and 3 at another step.
- **Many steps at once** (F38): 1,000 overlapping steps and 1,000 calls in one test, processor time, best of five: 1.92 s with the
  corrections, 4.41 s as built, 1.67 s on 5.35.2.
- **Mutations**, each killed by a named fact: one pointer instead of the stack; no level tie; untimed records first
  again; no id on a barless row; raw window ends; open ends where the window should be closed; the earliest-timestamp
  rule dropped; no fallback, and a fallback that skips Background rows; the regime check removed; the bar tie removed; the replay asking the `StepCollector` again; the deepest window
  winning instead of the latest-started; a sibling's window cut at the next sibling's start; ingest stamps joined by the trace join (two callers on one trace, `prototype/NOTES.md` §2,
  item 7); capture-bars rows put in the new order, or under a plain stack; the replay noting its calls under the host's
  step; the parent chosen by start order alone (probe M); windows that hold their end; no trim, and a trim on "ran at once" alone (F29);
  each of round 4's corrections taken out in turn. **Run on the released code** (`round-5/mutations.txt`): 147 breaks, one at a time, each caught by
  a fact, and a control that changes nothing and passes.

### 8.5 Reviews

An independent review of the code, before the prose, against 5.31.2's tag, after the last fix. Then a fresh check of
every changelog sentence against a fact. Every sibling plan of the last two weeks found real faults this way after its
suites were green.

**Done on 2026-12-27 and 28.** Three, each by a reader who was given the plan and the code, and not the reasoning.

- **The code, on 2026-12-27.** It found three results that 5.35.2 reads right and the build did not, and six narrower faults (F47). Its first finding was one
  no gate could see, as the simulation wrote no assertion.
- **The texts against the built tool, on 2026-12-28**: the changelog, the wiki, the XML docs and the skill, sentence by sentence, each claim run where it could be. 23
  were wrong or said more than is so. Each is corrected, two of them in the code: a negative `level` had no phase window, and the command counted titles, not scenarios.
- **What was rewritten since the first, on 2026-12-28.** This one wrote a simulation of its own, 147 kinds of tests file, and found ten groups of faults (F49). All are fixed
  but the three F49 names. Its simulation is one of the gates now (`round-5/kinds.py`).

## 9. Questions for the owner

All were taken as recommended: Q1 to Q13 on 2026-11-08, Q14 to Q17 on 2026-12-27.

| # | Question | Recommendation |
|---|---|---|
| Q1 | R1 changes what ingest writes for a call in a sub-step, and the behaviour of public members whose XML docs describe today's: `FeatureSynthesizer.BuildStepTree` and the public `Build` overload, `TestRunRecord.Level`, `TestRunRecord.IsDiagramMarker` (Q3), and `IngestAttribution.BuildStepWindows` and `ApplyPhaseFromSteps` (Q8). Patch or minor? | **Minor.** 5.30.0 moved the minor part for the same thing in process, "a call names its sub-step, which a reader could not get before" (CHANGELOG.md:224-225 at `5c6b6f39`), and two wiki pages document ingest's top-level reading (F13), so a reader of an ingest lane gets something new. The case for a patch: the issue is a bug against `level`'s documented meaning, "nesting depth" (`Integration-Playwright.md:97`), and R1 adds no option, type, member or field. Either way the changelog names each change, and the XML docs are corrected |
| Q2 | A step whose `level` jumps (0, then 2). Where does it go? | **One level under the step open above it** (`0.0`, not a placeholder at `0.0.0`). Nothing can be listed for a level that never ran |
| Q3 | A negative `level` is a row today, draws no bar and gets no window, so a call made in it reads the step before (probe F, `f-negative`). Read it as 0? | **Yes**, where the tests file draws the bars: a row, a bar and a window, as a depth below the top means nothing else and three readings of one field are the fault. Fixture J8's `/n` then reads none: its negative-level row is written inside an earlier top-level step's time, so the two ran at once (Q12). Where the capture draws the bars, today's reading stays (6.3). `BuildStepWindows` keeps skipping it: it serves phases, which Q8 leaves alone, and it knows no regime |
| Q4 | An assertion goes under the last top-level step today. Put it under the step whose window holds its time (6.1), as the wiki's "sub-step of the enclosing step" says (`Integration-Playwright.md:98`), keeping today's place where no window holds it or top-level steps ran at once? | **Yes**, in R1: it is the same tree, and the docs already promise it. In those two cases a call reads none or the last top-level row, Background included, so an assertion and a call of one instant can be listed apart; that is today's place, and nothing better is known |
| Q5 | Add an exact link to the contract (6.5)? R1 reads a call made while sibling steps overlap as their parent's (6.3, item 2), which is never wrong but stops short of the step | **Not as part of #240.** File it as its own issue. Take it when the reference Playwright reporter is to write `parentId` (overlapping steps then read exactly) or an in-process capture point is to write `stepId` |
| Q6 | The Cucumber lane drops every tests-file `step` record of a scenario it owns, at any level, so a playwright-bdd suite's nested `test.step`s vanish (CucumberFeatureMerger.cs:14-19, 109-116). File it? | **Yes, as its own issue**, after a look by the owner. It is not #240's mechanism |
| Q7 | Fix the four wiki sentences that contradict the code (§3) with R1? | **Yes.** Three become true or need one clause, and the Kronikol4J sentence (`Ingesting-External-Captures.md:837`) is a plain correction |
| Q8 | `--phase-from-steps` reads its own windows, which end at `timestamp + durationMs`, so a step with no `durationMs` gives its calls no phase while `--separate-setup` draws them inside Setup (probe E, `e-nodur`). Give phases R1's window ends too? | **Yes, the ends only.** A step's window is one fact, and two builders of it disagree today. Which step decides a phase stays as it is: the top-level step that says one (#224). **Narrowed in round 4 (F41):** only where the tests file draws the bars. Where the capture does, the file's times can be placeholders, and its last step would give its phase to every call |
| Q9 | A call made after one step ended and before the next began: the step before, or none? | **The step before**, as an in-process call made with nothing open reads it and as the walk reads it today. The probe's own table expected none (probe D, `gap`); that reading would move calls the walk places today |
| Q10 | Five faults found on the way are not #240's mechanism: F16 (step records in the capture), F17 (a run-wide mismatch banner on every scenario), F18 (a made-up duration on an untimed call), F26 (two `start` records per test from the reference reporter) and F28 (the reporter's attachment index counts Background steps). Fix them where? | **F18 in R1**, as it is in the replay lines R1 changes and an untimed pair's duration should stay unknown. **F16, F17, F26 and F28 as their own issues**, filed after a look by the owner (F26's and F28's fixes are in the reference reporter) |
| Q11 | Keeping untimed rows in their place (F5) lets the guessed Background (F20) take rows that scenarios now share (fixture L1: addresses move from `0`, `1` to `b0`, `b1`, on the same rows). Accept until #222's R3, or keep the guess off scenarios with untimed rows? | **Accept.** The calls stay on the same rows. The guess is already wrong on timed files (probe Bs), and a special case for untimed rows would be one more rule for v6 to remove |
| Q12 | Two sibling steps whose own durations overlap: read them as running at once (a call in the overlap reads their parent, or none at the top level), or as one after the other (the later one takes the overlap)? | **As running at once.** That is what an overlap means from a producer that measures its steps, Playwright's `Promise.all` included, and reading them one after the other names a deep step that may be wrong (`notes/review-1.md`, item 7). It costs inputs with made-up durations: four of the repo's fixtures (J8, Z4, J6, O) lose calls to none, as every overlap there is at the top level (J8 three, O
  two). Ingest prints one line naming the scenarios where steps overlap, so a file with such durations says why. Round 4 puts a figure on it: in simulated `Promise.all` suites 5.35.2 names a wrong step for 10 to 20% of calls and R1 for 0.1% at most, while 18 to 30% read none, among them 7 to 13% that 5.35.2 reads right or at an ancestor. A step nobody awaits costs the same (F39) |
| Q13 | `Failures.md` lists the calls of every failing step of a scenario, and a producer marks a failing step's ancestors failed too, so probe J's digest lists four calls where the failing grandchild made one (FailuresDigestGenerator.cs:362-368, 412-413). List each failing step's own calls, or the deepest failing step's? | **Its own issue.** It is the digest's rule for every lane, not ingest's. R1 fixes the addresses, and `query failures` already puts each call under its own step |
| Q14 | Take the corrections of rounds 3 and 4 into R1: F29 (the 1 ms trim), F33 (a 0 ms step and the call's answer), F35 (whole milliseconds), F36 (25 levels), F38 (one pass), F42 (files written as steps end), F43 and F44 (a step's last millisecond) and F45? | **Yes, all of them, before it ships.** Without them R1 makes worse some calls 5.35.2 reads correctly, and F36 loses the report. 1 ms is the most whole-millisecond rounding can add, so a larger overlap still means steps ran at once, as Q12 says. All are written and measured (`round-4/round4.py`, 134 lines added and 35 removed, with Q16's and F41's) |
| Q15 | #147 asks that a call sent after the last step ended belong to no step. Take it with R1? | **No, its own release, after R1.** It asks for a new heading in `steps`, `flow`, `Failures.md` and the diagram, on every lane, and a call moved to none without that heading only disappears from view. R1 makes ingest's half small: the fallback is one method (`IngestStepTree.StampAt`). R1's changelog says #147 stays open |
| Q16 | A nested step with no `durationMs` (F34): give it what follows until the next step, as built, or leave that to the step above it? | **The step above it.** As built, R1 names a wrong step for 14 to 19% of simulated calls, and lists the wiki's own example wrong. In the simulation the other rule names no more than 5.35.2 does, 0.1% at most. It costs depth: such a step's own calls stop at the step above, where they are today, while the tree and every step with a duration still nest. No producer probed is affected, as each writes durations, and the wiki tells the others to |
| Q17 | A call a page sends after the step that caused it has ended (F30): the step running then, or the step of the user action that caused it? The reference lane writes each action as a `kind: "ui"` record, so ingest could tell: by the last action before the call, 9 of the probe's 10 late calls read their cause, against 2 | **The step running then.** It is what an in-process call reads (#225's Q1, which the owner took with the rest of that plan): a loop started in a `Given` would otherwise give every later call to the `Given`, as a poll would here. It keeps a failure's evidence with it: in `round-4/stuck/`'s `t8` a search answers 500 while the failing `Then` waits, and `Failures.md` lists it as that step's call, where the other rule would file it under a `When` that passed. And the diagram draws bars by time, so the data and the picture agree. If the cause is wanted, it belongs beside the step, not in place of it: its own issue |

## 10. Risks and traps

- **Two clocks.** Steps come from the test runner's clock and calls from the capturer's, which for a tap is another
  process or container. On one machine too: six processes on one Windows machine (Node and .NET) read the same moment up to 1.8 ms apart, 1.2 in the
  median (F37), so no rule is right to the millisecond there. A call near a boundary can land on the wrong side. Today's walk compares the two clocks only at a top-level step's start, where its bar stands. R1 adds
  boundaries the walk never used (a step's end, a sub-step's start), so a skew can now move a call across them. Measured with ±50 ms on four probes (§8.4), R1 moved 6 of 126 call readings and 5.31.2 moved
  3, each a call within 50 ms of a boundary.
- **Call-tree ordering is not time order.** A bar nests under the user action in flight (IngestPipeline.cs:1610-1630),
  so where a step starts during a `kind: "ui"` action, the walk's answer and the window's can differ for the action's
  backend calls. Measured (probe L, steps Given [1, 9.5), When [9.5, 20), Then [20, 22), UI actions [2, 12) and
  [12, 21)): in the default order the walk gives three calls a step whose window does not hold them (a call from 8.5
  and the test's own call at 9.1 read When, and one at 19.0 reads Then) and misses one (an onward call at 10.0 reads
  Given). Under `--chronological` all 15 read the step their own time falls in, as R1's stamp would in both orders. So
  in the default order R1 corrects the data, and the diagram keeps drawing a backend call under the action that caused
  it, sometimes after a bar its stamp precedes. That is the call tree's view of cause, and it does not change. What does is a bar at an action's end: the
  next step begins as an action of the one before ends, so that bar is no part of the action, and the test's own calls of that step come before it (F49).
- **Calls no step awaits.** A step awaits its own calls, which is why a window holds its start and not its end (6.3). A
  page's call that its step does not wait for (a debounced search, a poll, a beacon) reads the step running when it is
  sent. Measured with a real browser (F30): 8 of 10 did, and the 2 sent after the last step had ended read that step. A second run gave the same totals. In all, 8 of the 10 were caused by another step than the one they read. 5.35.0 was no
  better a guide, as 6 of the 10 read another step there. The difference a reader meets is that two calls which stopped short at
  their cause's parent now name its sibling. Time cannot do better, nor can R2's link, as a tap does not know the cause. The lane's user actions could, and Q17 says why not.
  How often a real suite sends such calls is not known. The changelog names the limit.
  A call in an `afterEach` reads the last top-level row, as today.
- **Rows kept in place can wake the Background guess.** With untimed rows in their place in the file (F5), the three
  scenarios of fixture L1 share their first two rows, and the report's guess at a Background (F20) lists them as `b0` and
  `b1` (`results/spec-r1b.txt`). The rows and the calls on them are the same, but their addresses move. R1 does not make
  this class of fault, as the guess is already wrong for any timed file whose scenarios share their leading steps
  (probe Bs). It adds one more input that reaches it (Q11).
- **An attachment's `step` index** counts top-level rows (TestRunRecord.cs:169-170). Where untimed rows now keep their
  place, the index reads the row the producer counted in its file. Today it counts in a list that puts untimed rows
  first. This is a fix, and the changelog names it.
- **History.** A lane's calls change step paths once, at the release that ships R1, and nothing in Kronikol reads that as a change:
  neither `query history` nor `query diff` compares a call's step. Seven runs of a nested suite in one ledger, the last on R1, read
  "nothing changed" and "no change in results, timings or tracked calls" (`round-4/limits/upgrade.txt`). A script of a user's own that
  reads `stepPath`, or addresses a step by its number, sees the move once. The changelog says so.
- **Whoever filters by a step** loses nothing: `--step 0` and `s0/0` cover the steps under them (probe B: the same 7 calls on 5.35.2 and on the
  build), and `Failures.md` lists a failing step's
  calls with those of the steps under it (`Address.PathCoveredBy`). `--group-by step` counts each step's own calls, so a parent's
  count falls.
- **Scale.** The pass runs per call over its test's windows, so its cost grows as steps times calls in one test. At 300
  steps and 1,000 calls it adds 2 to 10% (§8.4). Where very many steps overlap, the build compares every pair of them for every call, which
  F38's one pass ends. The pairs are still listed once per test, which grows as the square of its steps: a quarter of a second at 1,000.
- **The tests file and the stamp pass must agree on which records are steps.** Two readers of one rule drift, so each scenario's tree is built once, by its
  regime's rule (6.1).

## 11. Not in this plan

- A bar for a sub-step (#225's Q2): bars stay top-level.
- The Cucumber lane's dropped sub-steps (Q6), and the bar order with `--include-hooks` and a Background, which the code
  reading flagged and nothing has run (`notes/code-map.md` §5).
- An attachment's `step`, a top-level index only (TestRunRecord.cs:169-170).
- Which step decides a phase. Q8 changes only where a window ends.
- Scenarios whose capture draws its own step bars (6.3): their top-level rows and calls as published, with their faults
  (F16); only rows below level 1 nest.
- A Background guessed from two scenarios' shared steps (F20): #222's R3, for v6.
- Which calls the digest lists under a failing step's failing ancestors (Q13), and the reference reporter's two `start`
  records (F26): each its own issue.
- A call sent after the last step ended (F31, #147): Q15.
- What set off a call a page sends late (Q17), and the reference reporter's unfinished steps written as passed (F40): each its own
  issue, the second with F26's.

## 12. Log

- 2026-11-07: written, at 5.31.2, on the owner's request for a researched plan for the root cause of #240.
- 2026-11-07: an independent review (`notes/review-1.md`, 15 items) found six claims wrong (the boundary rule, the
  trace join, the claim about capture-drawn bars, the pairing, steps with no duration, probe C) and eight things
  missing. All were taken. A window's call now goes to the latest-started step, and overlapping siblings read their
  parent. Ingest stamps take no part in the trace join, and capture-drawn bars keep today's top-level rows. The plan
  now states the order of the passes, the Cucumber lane, the id counter, skew and the docs' limits. The model was
  re-run on the fixtures and on every probe case (`spec/r1d_rule.py`), which added Q12. Checked against main at
  `601c1dad` (5.32.0): no cited file changed.
- 2026-11-07, round 2, on the owner's ask to make the plan complete and accurate. Checked against main at `5c6b6f39`
  (5.32.1) and the wiki at `93c4ee5`: no change. A real Playwright run through the reference reporter (probe M)
  measured what the plan had inferred (F23) and changed two rules: a step's parent among steps that ran at once is
  chosen by the file (6.1), and a window holds its start and not its end (6.3). The model became `spec/r1e_rule.py`,
  which also places assertions as Q4 says. A prototype of R1 (`prototype/`) gave the model's answer for every probe
  call and failed exactly §8.2's facts, and it found five claims wrong: F14's fact could not go red and missed
  `NoteCall`; the digest still lists failing ancestors' calls (Q13); two ingests differ where a call is untimed; "one
  builder" is one per regime, with today's top level kept where the capture draws the bars; and the bar tie moved a
  Setup boundary placed from the calls' phases. Each is corrected above. Scale and skew are measured (§8.4), and F26
  was found on the way.
- 2026-11-07, round 2: a second independent review (`notes/review-2.md`, 12 points, its cases run on the prototype)
  found a real producer's shape R1 missed (F27: a Background step's child written without the flag, now one list for
  the parent choice), a contradiction between 6.3 and 7 on the Setup boundary (now: a bar first, the rest in order, as
  in-process), Q3's J8 answer, the assertion rule as built, an F14 fact that cannot fail first, F13 and Q1's evidence
  (Q1 now recommends a minor, after 5.30.0), F25 without a fact, calls no step awaits (a risk, unmeasured without a
  browser), a wrong citation, and wording. All were taken; the model gained the Background rule (probe N) and gives
  the same answers on every other case. F28 was found on the way.
- 2026-11-08: green-lit ("implement the plan in full") and R1 built on 5.35.0 in `C:/Code/Kronikol-240r`. Every probe call
  read as the model says. The Jest gate finished; the page probe was read back once. The code review and the mutation run were cut off by a usage limit.
- 2026-12-27, round 3, on the owner's ask to analyse #240 critically and plan its underlying problem. The issue was run on
  published 5.35.2 and stands. The build's code was read against 6.1 to 6.4 and run on 16 adversarial inputs, which found
  F29. A first fix, a tolerance on "ran at once", does not reach the parent choice, so the trim in 6.3 replaced it.
  Evidence lost with the old scratch folder was recovered from the session's transcript. F7 was corrected (common, not
  unseen), F30 to F32 and Q14 and Q15 added, and §13 written.
- 2026-12-27, round 4, on the owner's ask to make sure the plan is accurate and to dig where it might change. Every code and wiki
  citation was read again by script, and the model run again: its saved answers came back the same. The November build session's own
  notes were read, which held five corrections that had never reached this plan: assertion notes are not stamped, the overlap line is one
  line for the run, the phase windows have a rule of their own, a 13th fact moves, and Kronikol4J's ledger takes a line. R1 was graded
  against a known truth, which found F33 to F35, F37 and F42. The cut-off code review's notes named two inputs nobody had run, which are
  F36 and F38. A real Playwright run of tests that end badly gave F39 and F40, and the phase rule's one untested lane F41. Six corrections were
  written, built in a scratch copy, graded and matched to a new model (`spec/r1f_rule.py`). The History risk was wrong and is
  corrected. Two things were measured and rejected: a rule for a shared millisecond by the call's answer (F37), and reading a page's call by
  its user action (Q17). Q16 and Q17 were added, Q14 widened and Q8 narrowed. Then an independent
  check, given the plan and not the reasoning, ran real Playwright files of its own and found F43 to F45 and six smaller errors. All were verified and
  taken: F43 was in R1 as built, and no gate could see it, as each graded calls alone.
- 2026-12-27 and 28, round 5: "implement the plan in full (go with all your recommendations)". The build was committed and moved to main's `895980fe`. The
  corrections went in red first: 186 of 594 facts fail on 5.36.5's code. The edge facts found that `round-written-at-end` reads the other way round under round 4's rule for
  files written as steps end, as its own records fit either order, and the file's order took that rule's place (F42). The simulation's one misplaced row
  of 19,485 gave F46. The list of every overlapping pair, which grew as the square of a test's steps, and the scan for a step by its id went. The first code review found F47, which no gate could see, as the simulation wrote no assertion; it writes them now, in nine shapes of file, and grades the step each is
  listed under and the bar its note is drawn below. A first rule for assertions beside branches raised the wrong rows from 119 to 206 and was dropped. Feeding the
  build records broken at random found F48. The last review graded the build on files nobody had thought of (F49). The rules for a step's parent, added one at a time since
  round 2, were by then five, and each new fault wanted a sixth. One choice replaced them, and the file's order became a vote. Main moved to 5.36.5 (`cf26351f`)
  meanwhile, and the branch with it.

## 13. State of the build, and what is left

**Released** as 5.37.0. What was run on the released code:

- **Every CI job of the repository**, on the release's own tree, before it was pushed: the core suite, as a user and as root, the browser
  suites, the adapters and extensions, the template actions on Linux, macOS and Windows, and the Release build.
- **The gates** (`round-5/gates.txt`): 42,518 simulated calls and 13,804 assertions beside 5.35.2; the model against the build on 76,996 calls and 4,000 trees, none of which
  differs; the last review's 147 kinds of file, where the model agrees on 50,260 calls and 11,850 trees more; the real Playwright runs; the 29 written inputs; very deep trees and many
  steps at once; and the cost, 3 to 8% more processor time.
- **The mutations** (`round-5/mutations.txt`): 147 breaks, each caught.
- **The facts on code without the change** (`round-5/red.txt`): 186 of 594 fail.
- **Broken records**: 600 tests of them in the suite, from fixed seeds, and 12,000 more by hand on the final build, with no crash and no row lost.

**Left**, each its own issue: an exact link from a producer that knows (#260, R2), the Cucumber lane's dropped `test.step`s (#261), step records in a capture (#262), the run-wide mismatch banner (#263), the digest's calls of failing ancestors (#264), the reference Playwright reporter's three faults (#265) and the Jest recipe's skipped tests (#266). #147 stays open (Q15).
