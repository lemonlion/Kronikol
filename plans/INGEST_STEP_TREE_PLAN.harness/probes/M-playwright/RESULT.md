# Probe M: a real Playwright run through the reference reporter (#240)

This answers the plan's open gate (`INGEST_STEP_TREE_PLAN.md` §8.4, "A real producer with levels"): what the reference
Playwright reporter really writes for nested and overlapping steps, how published 5.31.2 reads it, and what R1's model
(`spec/r1d_rule.py`) gives on it. Adaptations and the way to run it again are in `NOTES.md`.

What was run (2026-11-07, Windows, Node v25.9.0):

1. `@playwright/test` 1.62.1 with the reference reporter (`kronikol-reporter.ts`, `kronikol.ts`, `bdd-data.ts`,
   `config.ts`, `otel.ts`, all byte-identical to the sidekick copies) and its fixture minus the browser. Eight tests,
   one worker, no retries, `request` fixture only, every call to a local tap in another process that writes Kronikol
   interaction NDJSON. Three runs: `run1` and `run2` (the tap answers after 3 ms) and `run3-fast` (at once). 46 calls a run.
2. The truth: Playwright's own step tree (`pw-tree.jsonl`, from a second reporter). Each call's URL names the step it is
   made in, and all 138 agree with Playwright's tree (`run*/expected-check.txt`).
3. Published Kronikol.Tool 5.31.2: `kronikol ingest` through `../run_cases.py`, read back with `kronikol query` only.
4. The model, `spec/r1d_rule.py` unchanged, with assertions (a) and (b). Separately, and labelled as such, a variant that
   is not the plan's rule: the same model with its tree built from file order.

## In short

- **File order is the true tree; start order is not.** In all 8 tests of all 3 runs the reporter's `step` records are a
  pre-order of Playwright's tree, and the stack rule over **file order** rebuilds it exactly, both `Promise.all` shapes
  included. Over **start order** (plan §6.1, and `StartOrder` in the R1 code now in this worktree) it is right in 6 of 8:
  in each `Promise.all` test the first branch's child is listed under the second branch.
- **Calls, of 46 a run.** 5.31.2: 26 exact, 18 stop short at their top-level step, 2 name a step they were not made in,
  the same in every run. R1's model: 36 exact (37 in run3-fast), 0 name a wrong step. All 30 calls outside the two
  `Promise.all` tests are exact in every run. Of the 16 inside them, 6 are exact (7), 6 read the parent (5), 4 read none.
- **The tree's order does not change any call.** The file-order variant gives every call the model's answer, in every
  run. Only the listed tree changes.
- **A same-millisecond tie decided one call.** Branch B's last call reached the tap in the millisecond Branch A's step
  ended, in both 3 ms runs. A's closed window still held it, so R1 read the parent. In run3-fast it came 30 ms later and
  was exact.
- **Not in the plan:** ingest reads every test of this reporter and fixture as retried, because each test has two
  `start` records. Every scenario is `attempt: 2`, and the reporter's own `start` is dropped.
- **F7 did not occur:** no call reached the tap in its step's first millisecond (at least 1 ms after, 126 times). A
  parent's own call came 1 ms after its child ended in 5 of 18 cases, and never 0 ms.

## 1. The raw records

Step and assertion records of run1 in file order: line in `tests.ndjson`, text (keyword joined), level, start in ms
past Playwright's `result.startTime`, `durationMs`. Run2 and run3-fast have the same records in the same order. Only the
times differ (`run*/analysis.txt`).

| Test | Records in file order |
|---|---|
| a 240 shape | 4: Given the parent (L0, +32, 96 ms); 5: The first child (L1, +54, 40 ms); 7: The grandchild (L2, +65, 15 ms); 8: The second child (L1, +95, 16 ms); 9: When the next (L0, +128, 14 ms) |
| b Promise.all under a parent | 15: Run both branches (L0, +15, 144 ms); 16: Branch A (L1, +37, 93 ms); 17: Branch A child (L2, +97, 16 ms); 18: Branch B (L1, +38, 106 ms); 19: Branch B child (L2, +53, 11 ms) |
| b2 Promise.all at the top level | 26: Top A (L0, +23, 60 ms); 27: Top A child (L1, +68, 15 ms); 28: Top B (L0, +24, 107 ms); 29: Top B child (L1, +38, 16 ms); 30: Top C (L0, +131, 15 ms) |
| c expect inside a child | 36: assertion 'Expect to be' (passed, +37); 37: assertion 'Expect to be ok' (passed, +38); 39: Outer step (L0, +8, 57 ms); 40: Inner step with expects (L1, +18, 31 ms); 41: Second step (L0, +65, 15 ms) |
| d beforeEach makes a call and holds a step | 48: Body step (L0, +55, 15 ms) |
| e a boxed step | 55: Boxed step (L0, +5, 51 ms); 56: Inside the box (L1, +25, 15 ms); 57: After the box (L0, +56, 15 ms) |
| f a failing grandchild | 63: assertion 'The grandchild fails on purpose' (failed, +54); 65: Top step (L0, +10, 47 ms, failed); 66: Child step (L1, +20, 37 ms, failed); 67: Failing grandchild (L2, +35, 22 ms, failed) |
| g calls at a step start | 76: Step one (L0, +31, 31 ms); 77: Step two (L0, +62, 12 ms); 78: Step three (L0, +75, 15 ms); 79: Step four (L0, +91, 29 ms); 80: Step four child one (L1, +91, 14 ms); 81: Step four child two (L1, +105, 15 ms); 82: Step five (L0, +120, 16 ms); 83: Step six (L0, +136, 15 ms) |

**Pre-order:** yes, in 8 of 8 tests in every run. The step records' (text, level) sequence equals the pre-order walk of
Playwright's `test.step` tree outside hooks, with the depth as the level.

**`Promise.all`: the sibling windows overlap, in every run.**

| Pair | run1 | run2 | run3-fast |
|---|---|---|---|
| Branch A and Branch B (test b) | [+37, +130] and [+38, +144]: 92 ms shared | 88 ms | 64 ms |
| Top A and Top B (test b2) | [+23, +83] and [+24, +131]: 59 ms shared | 74 ms | 58 ms |

No other siblings overlap. Sequential siblings at most touch: the next step starts in the millisecond the last one ended,
8 or 9 pairs a run, in tests a, b2, c, e and g.

**The trees.** File order and start order agree, and are right, for a, c, d, e, f and g. For the two `Promise.all`
tests (every run):

| Test | True tree = stack rule over file order | Stack rule over start order (plan §6.1, the model) | 5.31.2 lists |
|---|---|---|---|
| b | 0 Run both branches, 0.0 Branch A, **0.0.0 Branch A child**, 0.1 Branch B, 0.1.0 Branch B child | 0, 0.0 Branch A, 0.1 Branch B, 0.1.0 Branch B child, **0.1.1 Branch A child**; both children marked as taking no call | 0, 0.0 Branch A, 0.1 Branch B, 0.2 Branch B child, **0.3 Branch A child** (flattened, under its grandparent) |
| b2 | 0 Top A, **0.0 Top A child**, 1 Top B, 1.0 Top B child, 2 Top C | 0 Top A, 1 Top B, 1.0 Top B child, **1.1 Top A child**, 2 Top C | the same as start order |

The time sort is what goes wrong: Branch A's child starts (+97) after Branch B has started (+38), so in start order the
stack has Branch B on top when the child arrives. In file order it arrives right after Branch A.

## 2. What the reporter wrote

- **Two `start` and two `end` records per test.** The fixture writes `start` at setup (`fixtures.ts:182`, `testName` with
  the spec file in front) and `end` at teardown. The reporter writes, at `onTestEnd`, its assertions (during the walk),
  its own `start` (timestamp `result.startTime`, `kronikol-reporter.ts:260`), the steps in pre-order
  (`kronikol-reporter.ts:172`), the attachments and a fallback `end`. The worker writes the fixture's records and the
  runner writes the reporter's, so the next test's fixture `start` can fall between them (run1 line 6, inside test a's).
- **Hooks.** The `test.step` inside `beforeEach` is not written; the hook's subtree is skipped. The hook's two calls carry
  the test's id (the identity is minted before the hook runs) and read no step in 5.31.2 and in the model.
- **`expect`.** One `assertion` record per `expect` step, the synchronous `toBe` and the awaited `toBeOK` alike, with the
  trimmed label (`Expect to be`, `Expect to be ok`; a custom message kept, `The grandchild fails on purpose`), status,
  the expect's start time and, when it failed, the error. No `level`, `durationMs` or parent. They come before the
  reporter's `start` and every step record (c: lines 36 and 37, steps 39 to 41).
- **`box: true`.** Invisible to the reporter: Playwright's reporter `TestStep` has no `box` (the only key beyond the
  documented ones is `titlePath`, for every category). The boxed step and its child are written as ordinary steps
  (L0 and L1), and the model reads the child's call exactly.
- **`pw:api` `request` calls.** Titled `GET "/t/..."`, the URL as passed. That is not an action verb
  (`kronikol.ts:214`, `:239`), so no `ui` record is written: `ui.ndjson` is empty in all three runs. The
  `Create request context` step in the fixture is skipped too.
- **`stepDelimiters` (on).** Every top-level `test.step` is written at level 0, 18 a run. Read, not run: with it off,
  `kronikol-reporter.ts:129` writes only level 1 and deeper, so sub-steps would have no level-0 parent.
- **Times.** `timestamp` is Playwright's step start, `durationMs` its measured `duration`. Both are whole milliseconds
  from `Date.now()` in the worker, the clock the tap stamps calls with. A request reached the tap 0 to 17 ms after its
  `pw:api` step began, median 1 (2 in run3-fast). The largest are a test's first call.
- **A failure.** Every step of the failing chain carries `status: failed` and the same error (f: lines 65 to 67;
  `kronikol-reporter.ts:242`), plus a failed `assertion` record. The test has `error-context` and `trace` attachments,
  and every test has the two link attachments. One `testrun` record ends the file.

## 3. Every call

True address from Playwright's tree; 5.31.2's `stepPath` (`default/observed.txt`); the model's answer, which is the
same under assertions (a) and (b) for every call. A cell holds one value when the three runs agree. The file-order
variant gives the model's answer for every call. Classes: exact, short (an ancestor of the true step), none, WRONG (a
step off the true path). All three runs in `summary.txt`.

| Test | Call | True | 5.31.2 | R1 model |
|---|---|---|---|---|
| a | a-parent-before | 0 | 0 | 0 |
| a | a-child1 | 0.0 | 0 short | 0.0 |
| a | a-grandchild | 0.0.0 | 0 short | 0.0.0 |
| a | a-child1-after-grandchild | 0.0 | 0 short | 0.0 |
| a | a-child2 | 0.1 | 0 short | 0.1 |
| a | a-parent-after | 0 | 0 | 0 |
| a | a-next | 1 | 1 | 1 |
| b | b-parent-before | 0 | 0 | 0 |
| b | b-a-first | 0.0 | 0 short | 0 short |
| b | b-a-child | 0.0.0 | 0 short | 0 short |
| b | b-a-last | 0.0 | 0 short | 0 short |
| b | b-b-first | 0.1 | 0 short | 0 short |
| b | b-b-child | 0.1.0 | 0 short | 0 short |
| b | b-b-last | 0.1 | 0 short | 0 short; run3-fast 0.1 |
| b | b-parent-during | 0 | 0 | 0 |
| b | b-parent-after | 0 | 0 | 0 |
| b2 | b2-before-any-step | - | - | - |
| b2 | b2-a-first | 0 | 1 **WRONG** | - none |
| b2 | b2-a-child | 0.0 | 1 **WRONG** | - none |
| b2 | b2-b-first | 1 | 1 | - none |
| b2 | b2-b-child | 1.0 | 1 short | - none |
| b2 | b2-b-last | 1 | 1 | 1 |
| b2 | b2-c | 2 | 2 | 2 |
| c | c-outer-before | 0 | 0 | 0 |
| c | c-inner-before | 0.0 | 0 short | 0.0 |
| c | c-inner-after | 0.0 | 0 short | 0.0 |
| c | c-outer-after | 0 | 0 | 0 |
| c | c-second | 1 | 1 | 1 |
| d | d-hook-own (in `beforeEach`) | - | - | - |
| d | d-hook-step (a step in `beforeEach`) | - | - | - |
| d | d-body-before-any-step | - | - | - |
| d | d-body-step | 0 | 0 | 0 |
| e | e-box-own | 0 | 0 | 0 |
| e | e-box-inner | 0.0 | 0 short | 0.0 |
| e | e-box-after-inner | 0 | 0 | 0 |
| e | e-after-box | 1 | 1 | 1 |
| f | f-top | 0 | 0 | 0 |
| f | f-child | 0.0 | 0 short | 0.0 |
| f | f-grandchild | 0.0.0 | 0 short | 0.0.0 |
| g | g-s1 | 0 | 0 | 0 |
| g | g-s2 | 1 | 1 | 1 |
| g | g-s3 | 2 | 2 | 2 |
| g | g-s4-child1 | 3.0 | 3 short | 3.0 |
| g | g-s4-child2 | 3.1 | 3 short | 3.1 |
| g | g-s5 | 4 | 4 | 4 |
| g | g-s6 | 5 | 5 | 5 |

| Run | 5.31.2 right / wrong (short, none, WRONG) | R1 model right / wrong (short, none, WRONG) | File-order variant |
|---|---|---|---|
| run1 | 26 / 20 (18, 0, 2) | 36 / 10 (6, 4, 0) | 36 / 10 (6, 4, 0) |
| run2 | 26 / 20 (18, 0, 2) | 36 / 10 (6, 4, 0) | 36 / 10 (6, 4, 0) |
| run3-fast | 26 / 20 (18, 0, 2) | 37 / 9 (5, 4, 0) | 37 / 9 (5, 4, 0) |

5.31.2's two WRONG answers are its walk: Top A's calls come after Top B's bar (+24), so they read Top B.

The rows listed, where they differ from the truth (besides b and b2, section 1): 5.31.2 flattens a to `0, 0.0, 0.1 The
grandchild, 0.2 The second child, 1` and f to `0, 0.0, 0.1 Failing grandchild, 0.2 ✗`, and puts c's two ✓ rows at
`0.1, 0.2` under Outer step. The model under (a) puts c's ✓ rows at `0.1, 0.2` and f's ✗ row at `0.1`. Under (b) (Q4) it
lists the true tree: c's at `0.0.0, 0.0.1`, f's at `0.0.0.0`.

## 4. Against the plan

1. **"`level` and order cannot carry a tree whose steps overlap"** (`INGEST_STEP_TREE_PLAN.md:206`, item 5; F23 at `:152`;
   `notes/producers.md:287`, inferred there) holds for **start** order only. For this producer, `level` plus **file**
   order carries the exact tree, overlaps included (section 1). `notes/producers.md:85` already says the records are a
   pre-order. §6.1 (`:230`) sorts them anyway, so R1 as written lists Branch A's child under Branch B. That is the case
   §6.3 item 2 describes (`:315`, "stays listed under the later-started one"), but that row is under a step that is not
   its ancestor. For test b this is worse than 5.31.2, which lists the child flattened under its grandparent. For b2,
   5.31.2 already lists it under Top B. The R1 code in this worktree does the same (`IngestStepTree.cs:129`, `:174-190`,
   read, not run). File order changes no call answer here (the variant), only the rows. A failing step inside a branch
   would be named at that wrong address too (inferred). File order cannot be the rule for every producer: probe K writes
   steps as they end. Whether a file is a pre-order can be read from it (each step's file-order stack parent starts at or
   before it, true in all 8 tests here). That is a suggestion, not run.
2. **"A `Promise.all` shape reads the parent, never a wrong sub-step"** (`:57`, and `:316`) holds for calls: no model
   answer named a step off the call's path in 138. It does not hold for the rows (item 1).
3. **The §8.4 gate sentence** (`:486`, "on 5.31.2 every sub-step call reads its top-level step, and on R1 each reads the
   step it was made in") fails on this suite both ways. On 5.31.2 two calls read a top-level step they were not made in
   (b2, Top A's calls read Top B). The model leaves 10 calls (9 in run3-fast) short of their step or with none, by §6.3
   item 2's design. The 30 calls outside `Promise.all` meet it in every run.
4. **Closed window ends** (`:302`, "Windows include both ends") with the overlap rule made one call depend on a
   millisecond. In run1 and run2 Branch B's last call (`b-b-last`) reached the tap in the millisecond Branch A's step
   ended (+130, +152), so both windows held it and it read the parent. In run3-fast it came 30 ms after and read 0.1.
   Inferred cause: B's 60 ms timer expired while Node's event loop waited and ran in the same turn as A's last response,
   so B's request left as A's step closed. A window that excluded its end for the overlap test would have read it
   exactly (by the model's rule, not run). For a parent's own call made just after its child ended, the gap was 1 ms in 5
   of 18 cases and never 0. At 0 ms, the latest-started rule over closed ends would give the call to the child (inferred).
5. **`Failures.md`** (§8.2, `:456`, "named once, at `0.0.0`, with its one call"). Probe J's input put the error on the
   grandchild alone and had no assertion. The real reporter puts it on every step of the chain and adds a failed
   `assertion` record. So 5.31.2's digest lists four failing steps: `s6/0`, `s6/0.0`, `s6/0.1` (the flattened
   grandchild) and `s6/0.2` (the ✗ row). It lists the top step's three calls as the failing step's (F12, now on a real
   producer). The model puts the grandchild at `0.0.0` with its one call and the ✗ row at `0.1` (a) or `0.0.0.0` (b).
   What R1's digest would list for four failing rows is not known; nothing of R1 was run.
6. **Two `start` records read as a retry** (not in the plan). Ingest printed "8 test(s) had more than one start without
   an attempt number; each start after a test's first was read as a retry", and `query scenarios` gives every scenario
   `attempt: 2`. The reporter's `start` is timed `result.startTime`, before the fixture's (`fixtures.ts:182`), so it opens
   attempt 1 and is dropped (`TestAttempts.cs:4-7`, read in this worktree). Each scenario keeps the fixture's name, so
   `Failures.md` reads `Probe.spec.ts › Probe.spec.ts › f a failing grandchild`. That contradicts the reporter's own comment
   (`kronikol-reporter.ts:169`, "the synthesiser lets the later record fill in what the earlier one left empty"). In a BDD
   run without Cucumber messages, the dropped record is the one carrying tags, rule and example values (inferred). It does
   not touch #240's numbers: no record of a step or call was dropped (no "left out" line; all 46 calls listed in each
   run). §6.3 builds its trees right after this drop (`:265`).
7. **F7 not reproduced with this producer.** Every call reached the tap 1 ms or more after its step's start (2 ms or more
   in run3-fast), over 42 calls in a step per run. So 5.31.2 read test g's immediate top-level calls right. A capture
   point in the test process could tie (inferred).
8. **Consistent with the plan, measured:** durations are measured, and only `Promise.all` siblings overlap (`:444`). A
   child starting in its parent's millisecond (g's Step four and its first child, run1 and run3-fast) is kept under it
   by the level tie. Every call of a test carries one trace id, the test id, with a tap that reads
   `test-tracking-trace-id` as ProxyTap does (`:333`). All 8 scenarios are in the
   tests-file-bars regime.

## 5. Ran or inferred

- **Ran:** the three Playwright runs; the ingests and every `kronikol query` read-back on published 5.31.2; the model
  and the file-order variant; every count, time and tree above.
- **Inferred:** the event-loop cause of the tie (item 4); what a window excluding its end would give; a 0 ms gap's
  answer; R1's `Failures.md`; what the dropped `start` costs a BDD run; `stepDelimiters` off; the pre-order check.
- **Not run:** the R1 code in this worktree's `src/`.
