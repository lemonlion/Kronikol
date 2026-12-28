=== Q5
TITLE: Ingest: let a producer that knows say which step a call was made in (id and parentId on a step, stepId on a call)
BODY:
Since {{V240}} (#240) `kronikol ingest` places each call by time: of the steps whose windows hold the call's time, the one that started last names it. Where two sibling steps ran at once, as Playwright's `Promise.all` over `test.step` runs them, time cannot say which of them made a call, so the call reads the step they ran under, or none at the top level. On a real Playwright run through the reference reporter (plans/INGEST_STEP_TREE_PLAN.harness/probes/M-playwright), 5 of 46 calls stop at an ancestor and 4 read none for that reason, every run.

Some producers know the answer and have no way to say it:

- the reference Playwright reporter has every step's parent when it writes the file, so an `id` and a `parentId` on each `step` record would give the exact tree, overlapping steps included;
- a capture point inside the test process (Kronikol's own NDJSON writer, the Jest harness, a cucumber-js `BeforeStep` hook) knows the step a call was made in, so a `stepId` on a captured call would name it. A tap outside the process cannot fill it.

Proposal (plans/INGEST_STEP_TREE_PLAN.md 6.5, R2): optional `id` and `parentId` on `step` records and an optional `stepId` on interaction records, the producer's own ids, never Kronikol's per-process counter. A link beats a window, and a window beats the walk. New contract surface, so a minor. It pays off only when a producer writes it, so it waits for the reference reporter (or another producer) to be ready to write `parentId` or `stepId`.

=== Q6
TITLE: Ingest: the Cucumber lane drops the tests file's step records of a scenario the messages own, so playwright-bdd's nested test.steps vanish
BODY:
When `kronikol ingest` reads Cucumber Messages beside a tests file, a scenario the messages own takes its rows from the messages, and every `step` record the tests file wrote for it is dropped, at any level (`CucumberFeatureMerger`, the merge of a scenario the messages own; `IngestPipeline` hands the merger the tests file's records). A playwright-bdd suite writes its Gherkin steps as messages and its `test.step`s inside them as tests-file `step` records with a `level`, so those nested steps never appear in the report, and the calls made in them read the Gherkin step.

#240 left this lane as it was on purpose (plans/INGEST_STEP_TREE_PLAN.md F21, Q6): it is not #240's mechanism, and Cucumber's own steps do not nest. A fix would list the tests file's nested steps under the Gherkin step the messages name, which needs the two files' steps matched (by text and time, or by an id the reporter writes, see the R2 issue).

=== F16
TITLE: Ingest: step records in the capture break attribution for the rest of the scenario
BODY:
A capture that holds step records (`kind: "step"` records, or `marker` records of kind `Step`) beside a tests file with steps either draws the tests file's bars as well or drops them, and the walk over the bars loses its place: calls in later top-level steps of the same scenario read no step (plans/INGEST_STEP_TREE_PLAN.md F16, probe H: plans/INGEST_STEP_TREE_PLAN.harness/probes/H-capture-steps, fixtures levels/H-capture-steps). Since #240 such a scenario keeps its published reading on purpose, as the capture's bars are records on the capture's clock and were the better evidence for the top level; so the fault is unchanged. A fix chooses one source of bars per scenario and says which it chose.

=== F17
TITLE: query steps and query summary head every scenario with the run's StepAttributionMismatch
BODY:
One `StepAttributionMismatch` diagnostic, raised for one scenario whose bars do not match its rows, heads `kronikol query steps` and `kronikol query summary` for every scenario of the run, the clean ones included, as a run-wide banner (plans/INGEST_STEP_TREE_PLAN.md F17, probe H). A reader of a clean scenario is told its attribution cannot be trusted. The diagnostic carries the scenario it is about; the banner should be shown for that scenario alone, or name it.

=== Q13
TITLE: Failures.md lists the calls of a failing step's failing ancestors as the failing step's
BODY:
A producer marks a failing step's ancestors failed too, as Playwright does (each ancestor fails with the same error). `Failures.md` lists the calls of every failing step of a scenario, so for a failing grandchild it lists its parent's and grandparent's calls as well: probe J's digest lists four calls where the grandchild made one (plans/INGEST_STEP_TREE_PLAN.md Q13; FailuresDigestGenerator, the calls of the failing steps). Since #240 the digest names each failing step at its own address (`s0/0.0.0`), and `kronikol query failures` already puts each call under its own step. The question for the digest: list each failing step's own calls, or the deepest failing step's. It is the digest's rule on every lane, in-process too, not ingest's.

=== F26
TITLE: Reference Playwright reporter: two start records per test, an attachment index that counts Background steps, and unfinished steps written as passed
BODY:
Three faults of the reference Playwright reporter (the sidekick-intelligence-e2e repo's `tests/kronikol-reporter.ts`, the first piece of the planned `@kronikol/playwright`), found while measuring #240 (plans/INGEST_STEP_TREE_PLAN.md F26, F28, F40):

1. **Two `start` records per test.** The fixture writes a `start` record when the test begins and the reporter writes another at its end, expecting ingest to merge the two. Since 4.2.0 a second `start` without `attempt` is the test's next attempt (wiki Ingesting-External-Captures, retries), so every test reads as run twice (`attempt: 2`), and the record the reporter writes, which carries the Gherkin tags, Rule, outline and example row, is the one dropped as an earlier attempt's. Measured on Playwright 1.62.1 (probe M: every test `attempt: 2`); the tags part was read, not run.
2. **An attachment's `step` index counts Background steps.** The reporter numbers a step attachment among all of a scenario's top-level steps, Background steps first, where ingest's `step` index counts the scenario's own top-level rows. In a scenario with a Background, a step's screenshot lands one row late per Background step (read, not run).

3. **A step the test timed out in is written as passed.** When a test times out while it awaits anything but a Playwright action, its open steps never end. Playwright leaves their `duration` at -1 and gives them no error, and the reporter writes `durationMs: -1` and `status: "passed"`. No step of the failed test has failed, so `Failures.md` names no failing step and lists the scenario's calls instead (measured, `round-4/stuck/`, tests t2 and t10).

The fixes are in the reporter: write a step whose `duration` is negative as failed, with the test's own error, when the test did not pass; write one `start` per attempt (or give the second the first's `attempt`), and count a step attachment's index over the scenario's own top-level steps.

=== F32
TITLE: The Jest recipe writes no end for a test Jest skips, so the report shows it passed
BODY:
The Jest recipe of the wiki's ingest page writes a `start` record for a test Jest skips and never an `end`. A scenario with no `end` takes the default result, so the report shows the skipped test as passed (measured on 5.35.2 with a `start` and no `end`; plans/INGEST_STEP_TREE_PLAN.md F32). `kronikol ingest` does warn that the scenario recorded no result. The fix is in the recipe: write `end` with `status: "skipped"` when Jest reports the test skipped.
