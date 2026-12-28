## [{{V240}}] - {{DATE}}

A minor ({{PREV}} to {{V240}}): on a `kronikol ingest` lane a call now names the sub-step it was made in, at any depth,
which a reader could not get before, as 5.30.0 was a minor for the same reading in process. Fixes #240
(`plans/INGEST_STEP_TREE_PLAN.md` R1). It adds no option, type, member or field. What changes in the files an ingest
writes is under Fixed and Changed.

### Added

- **An ingested call names the step it was made in, at any depth.** Until now an ingested call read a top-level step at most,
  as the report found a call's step by the bars drawn before it, and only top-level steps draw bars. `kronikol ingest` now
  decides each call's step from the step times in the tests file, before it replays the calls, and records it as an
  in-process run does. `stepPath`, `kronikol query steps`, `failures`, `flow`, `interactions --step`, `--group-by step` and
  `Failures.md` follow. The wiki's
  [Which step a call was made in](https://github.com/lemonlion/Kronikol/wiki/Ingesting-External-Captures#which-step-a-call-was-made-in)
  has the rule. A producer should write `durationMs` on nested steps: one without it takes no call, as nothing says when it
  ended, and its calls read the nearest step above it that has one, or the top-level step.
- **Steps that ran at once.** Playwright runs `test.step`s under `Promise.all`, and time cannot say which of two steps
  running at once made a call. Such a call reads the step they ran under, or none where they are top-level steps, and
  `kronikol ingest` prints one line that names up to ten scenarios where it happened and counts the rest.

Measured where every call's step is known. In simulated suites whose steps run one after another and write `durationMs`, 97 to
100% of calls read exactly their own step, and no step is listed under a wrong one. 5.35.2 reads 17 to 36% of the calls in
nested suites exactly, and names a wrong step for up to 27% in very fast flat ones captured in whole milliseconds. In suites
full of `Promise.all` steps it names a wrong one for 15 to 23% of the calls. Now 0.1% at most read a wrong one there, and 19
to 30% read none, as top-level steps ran at once. On a real Playwright 1.62.1 run through the reference reporter (8 tests, 46
calls, three runs), 37 calls read right (33 their own step, 4 made in no step), 5 the step a nested `Promise.all` ran under, 4
made under a top-level one none, and none a wrong one. 5.35.2 reads 26 right, 18 at their top-level step and 2 wrong. Every
test's step tree is Playwright's own.

### Fixed

- **The step tree follows `level` as a depth.** A grandchild was listed beside its parent (`0.1`), as the tree kept one
  pointer, the last top-level step. It is `0.0.0`, and so in `Failures.md`. A child written before its parent and begun in the
  same instant, as a producer that writes steps as they end can write, goes under it. A level that jumps (0, then 2) goes one
  level down, and a level above 25 reads as 25.
- **A call made in the millisecond its step began** was drawn above the step's bar and read the step before, and so did every
  call made while it ran. This is common in a flat suite: in three runs of the wiki's Jest recipe, 5 of 24 calls were made in
  that millisecond, and with the 10 made inside them 15 read the step before their own.
- **A step with no timestamp** was sorted before every other step, so an untimed sub-step became a row and every later row's
  number moved. It keeps its place in the file.
- **A call made during a step written with `background: true`** read no step, and so did a call whose request has no timestamp
  and whose response has one. A sub-step the reference reporter writes inside a playwright-bdd Background step, without its
  `background` flag, was listed as the scenario's own.
- **An assertion made in a sub-step** was listed beside it. It goes under the step it was made in. One step can end and the next
  begin in its millisecond, and then the file's order says whose it is, where the file writes assertions as they are made. Where
  it writes them before the steps, as the reference Playwright reporter does, or after them, the assertion goes under the step
  around both, or at the top level under the one that ended. One written after all the steps went to the next step until now.
- **The bar of a step that began as a user action ended** was drawn as a part of that action, so above the calls the test had made
  while the action ran, which then stood under the next step's bar. It is drawn after them.
- **A negative `level`** was a row with no bar, whose calls read the step before. It reads as 0.
- **`--phase-from-steps`** gave no phase to the calls of a step with no `durationMs`, while `--separate-setup` drew the same
  calls inside Setup. Such a step runs to the test's next top-level step, as it does for a call's step. Where the capture
  draws its own step bars it stays an instant, as the tests file's times can be placeholders there.
- **A capture in whole milliseconds beside steps written more finely** put a call before the step it was made in, for its
  step, its phase, its place in the diagram and the Setup box. The two are compared in whole milliseconds.
- **A call with no timestamps** was given the replay's clock twice, so it had a made-up duration (16 ms on one run, 23 ms on
  the next). It has none, and reads no step.
- **A `durationMs` that measures nothing.** One too long for a time span, a producer's way to say no limit, stopped the ingest
  with no report, on a step or on a call, and so did one past the calendar's end with `--phase-from-steps`. A negative one,
  which Playwright leaves in a step the test timed out in, was shown as its opposite, so a step that hung said it took 1 ms.
  Either is read as none: such a step runs to the next one and shows no duration, and such a call has the time between its two
  records.
- **An ingest run inside a test of the same id** gave an untimed call the host test's open step, and left unanswered requests
  among the host step's calls in flight.

### Changed

- **Step addresses move once for an ingested suite with sub-steps**, or with steps that have no `timestamp`: their siblings can
  show a Background now. `query history` and `query diff` do not compare a call's step, so neither reports it; a script of
  your own that reads `stepPath` or addresses a step by number sees it.
- **Steps whose written durations overlap read as running at once.** A tests file whose `durationMs` runs more than a
  millisecond past the next step's start gives the calls in the overlap no step at the top level, where they read the later
  step. The new line names those scenarios.
- **Public members follow the rules above**: `FeatureSynthesizer.BuildStepTree` and the public `Build` (the tree),
  `TestRunRecord.Level` and `IsDiagramMarker` (a negative level), `IngestAttribution.BuildStepWindows` (a step with no
  `durationMs`) and `ApplyPhaseFromSteps` (a call written in whole milliseconds). An attachment's `step` index counts an
  untimed step in its place.
- Unchanged: a scenario whose capture draws its own step bars keeps its rows and its calls' steps, and only its steps below
  level 1 nest; and a scenario the Cucumber messages own keeps the messages' steps, where a nested step of the tests file is
  not listed and its calls read the Gherkin step.

Two limits stay. A call the page sends after its step has ended (a debounced search, a poll) reads the step running when it
is sent, and after the last step it reads that step, which #147 asks to change. And a call within a millisecond of where a
step begins or ends can read the step beside its own, as steps written in whole milliseconds share that millisecond: 0.5 to
2.8% of calls in suites of steps a few milliseconds long. That is with one clock for both files. Where two clocks differ, every
call is off by the difference, and nothing reports it.

An ingest of 1,000 calls under 300 steps of one test takes 3 to 5% more processor time than on 5.35.2, and one of 1,000
steps that all overlap 7 to 8% (medians of 15 runs each, measured twice).

### Compatibility

Only the ingest lane's reports change. Kronikol4J has no ingest, so there is nothing to mirror; its ledger has the line.

### Tests

{{TESTS}}
