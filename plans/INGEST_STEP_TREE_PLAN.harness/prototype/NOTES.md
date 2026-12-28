# Prototype of R1 (#240): what the code says about the plan

Built 2026-11-07 in the worktree `C:/Code/Kronikol-240` at `55999241` (5.31.2), then restored. A throwaway: nothing was
committed, pushed or released. Line numbers are at `55999241`.

- `r1.patch`: the prototype as it ended, R1 with the coordinator's rules (f) and (g) from `spec/r1e_rule.py`. 9 files, two
  of them new (`src/Kronikol/Ingestion/IngestStepTree.cs`, `tests/Kronikol.Tests/Ingestion/IngestHostStepTests.cs`).
  `git apply --check -R` passed on the built tree, and `git apply --check` passes on the restored tree.
- `r1d.patch`: the same prototype before (f) and (g), the rule exactly as the plan and `spec/r1d_rule.py` write it.
- Scratch (not in the repo): `<scratchpad>/proto/` holds the built tools (`tool-r1` = r1.patch Debug, `tool-r1-release`,
  `tool-r1d`, `tool-r1d-release`, `tool-baseline` = 5.31.2 from source, `tool-mutant-join`), every probe read-back
  (`out/r1d`, `out/r1e`, `skew-out/`), the xunit result files (`results/`) and the scripts that compared them.
  `<scratchpad>` is `<scratch>`.

## In short

1. **The model holds.** The built tool gives the model's answer for every probe call: r1d against `spec-r1d-probes.txt`
   and r1e against `spec-r1e-probes.txt`, on every flag set the probes ran (default 184, chrono 46, pfs 112, the three
   setup variants 8 each), and r1e against `spec-r1e-playwright.txt` on probe M (exact 37, short 5, none 4, WRONG 0, every
   run). Every test that moved is one §8.2 names, and nothing else moved.
2. **F14 as §8.2 writes it cannot go red.** The plan's stepPath fact passes on R1 even with the replay asking the
   `StepCollector`. A white-box fact (the replayed record carries no host step) is red with the replay asking and green
   on R1, and it is red on 5.31.2 too, against "not on 5.31.2". The harm the plan does not name is
   `StepCollector.NoteCall`, which the replay must also skip.
3. **`Failures.md` still lists four calls for probe J.** R1 fixes the addresses (`s0/0.0.0`), but the digest's call table
   unions every failing step and its ancestors (FailuresDigestGenerator.cs:362-368, 412-413), and probe J, like
   Playwright, marks the parent and the child failed too. "With its one call" needs a digest change no edit site lists.
4. **"Two ingests write byte-identical data files" is false with an untimed call.** The replay writes its own clock as
   the call's timestamp (RequestResponseLogger.cs:87-88), on 5.31.2 and on R1. Without untimed calls the files are
   identical, so no id leaks.
5. **The capture regime needs today's top-level rule, not a plain stack**, and the Cucumber lane needs today's builder:
   the "one builder" of §6.1 is three readings in code.
6. **(f) and (g) move no fact and no call of probes A to L**, and on probe M give Playwright's own tree in 8 of 8 tests
   and fix `b-b-last` in runs 1 and 2.
7. **Scale and skew** were measured (below). The pass costs nothing at the plan's bench, and scans every window of a test
   per call. Under a 50 ms skew R1 moves 6 of 126 call shifts, 5.31.2 moves 3.

## 1. Baseline and R1 test results

Runner: the xunit v3 in-process runner, `Kronikol.Tests.exe -class "Kronikol.Tests.Ingestion.*" -class
"*StepIdentityIsNeverWrittenTests" -class "*Ingest*" -class "*Cucumber*" -class "*StepAttribution*" -class "*StepPath*"`
with `KRONIKOL_HISTORY=off` and `KRONIKOL_KEEP_RUNS=off` set by hand (the exe reads no runsettings). No class name
contains StepAttribution. `-class` and `-method` filters AND together, so the extra facts ran separately.

| Tree | Classes | Tests | Pass | Fail |
|---|---|---|---|---|
| 5.31.2 (unchanged) | 45 | 792 | 792 | 0 |
| r1d | 46 | 797 (5 new) | 785 | 12 |
| r1 = r1d + (f) + (g) | 46 | 798 (6 new) | 786 | 12 |

The 12 failures are the same facts with the same messages on r1d and r1, and each is a move §8.2 predicts:

| Fact | 5.31.2 pin | R1 | §8.2 |
|---|---|---|---|
| N `peer/N-nested-doc-table` | `/inner=0` | `/inner=0.0` | N, #240 |
| K1 `review/K1-identical-rows-substeps` | `/x=1` | `/x=1.0` | K1, #240 |
| X1 `position/X1-marked-background` | `/seed=-` | `/seed=b0` | X1, F8 |
| X4 `position/X4-untimed-row-between` | `/basket=1` | `/basket=0` | X4, F5 |
| L2 `review/L2-control-no-extraction` | `s0 /seed=1` | `s0 /seed=0` | L2, F5 |
| L1 `review/L1-sibling-failed-early-unrun-steps-untimed` | `s0 /seed=2; s1 /seed=0 /place=1 /check=2` | `s0 /seed=b0; s1 /seed=b0 /place=b1 /check=0` | L1, Q11 |
| K5 `review/K5-one-instant` | `/x=2` | `/x=-` | K5 |
| J8 `review/J8-levels` | `/o=- /b=1 /sb=1 /n=1 /p=3` | `/o=0 /b=- /sb=1.0 /n=- /p=-` | J8, Q12 |
| Z4 `position/Z4-nested-row-first` | `/inner=- /basket=1` | `/inner=0 /basket=-` | Z4, Q12 |
| J6 `review/J6-retry-raw-bars-only-in-first-attempt` | `/second=0` | `/second=-` | J6, Q12 |
| O `peer/O-heuristic-bg-other-outcome` | `s1, s2 /check=0` | `s1, s2 /check=-` | O, Q12 |
| IngestPipelineTests.cs:403-412 | three sub-steps under the top step | one, the assertions under it at `0.0.0`, `0.0.1` | Q4 |

X2 passes (back at its pin). Every capture-bars fixture passes, S11 included, so "the regime holds". The IngestPipelineTests
move is review item 5's: the child has no `durationMs`, so its window runs to its parent's end and takes both
assertions.

27 more classes that run the changed code (BDDfy step bars, BackgroundAsWritten, ReportAttribution, Card, Export,
RunRotation, RequestResponseLogger and others) passed on r1: 407 pass, 1 skip.

New facts (in r1.patch):

| Fact | 5.31.2 | R1 with the replay asking | R1 |
|---|---|---|---|
| `StepWalkTests.A_call_made_in_a_sub_step_reads_that_sub_step` (nested, deep) | red: `/first-child=0 /second-child=0`, `/child=0 /grandchild=0` | | green |
| `StepWalkTests.A_grandchild_is_listed_under_its_child` | red: `0.1` | | green |
| `IngestHostStepTests.A_hosts_open_step_reaches_no_ingested_call` (white box) | red: OpenStep 2 | red: OpenStep 5 | green |
| `IngestHostStepTests.A_hosts_open_step_moves_no_ingested_calls_step` (the plan's F14 fact) | red, for #240's reason only (`/a=0`) | green | green |
| `IngestHostStepTests.Two_ingests_of_one_input_in_one_process_write_the_same_data_file` (no untimed call) | green | | green |

## 2. Deviations from the plan, and claims the code contradicts

1. **One builder is three readings.** §6.1 wants one builder. The prototype needs:
   - tests-file bars: start order with level ties, untimed records in file order, the stack, windows, ids;
   - capture bars (§6.3): today's order, and **today's top level** with the stack only inside the current root
     (`TodaysTop`). §6.3 says a plain stack "never changes a top-level row". It does: today an orphan level-1 step
     becomes `currentTop` (FeatureSynthesizer.cs:450-451), so a second level-1 step goes under it, where a stack pops
     the orphan and makes the second a root. No fixture has two orphans in a row. The tests-file regime makes them
     two roots, as the model does;
   - Cucumber-owned scenarios: today's builder unchanged (`BuildStepTreeAsPublished`), as §6.3 leaves them as published.
     The merger replaces these scenarios (CucumberFeatureMerger.cs:62-75) and carries over only their attachments,
     flattened in tree order (`AllAttachments`, CucumberFeatureMerger.cs:304-310), so today's builder keeps that order
     exactly. The Cucumber lane's own markers are always timed (CucumberFeatureSynthesizer.cs:658-664). Whether the new
     builder would change anything there was not tested.
2. **FeatureSynthesizer.cs:98 is left alone only because Build takes the trees.** `acc.Steps` is filled in that sort's
   order, so a tree built from it cannot keep untimed records in place. The public `Build` overload, which gets no
   trees, needed its own pass over `records` in file order (now in `Build`).
3. **The regime condition moves ahead of `AddDiagramMarkers`.** It returned `barsInCapture` (IngestPipeline.cs:1309-1338),
   and the trees need it first. `BarsInCapture` and `DrawnByCapture` are now shared methods called before the tree pass.
4. **A bar finds its row by reference.** A `StepMarker` keeps no link to its `TestRunRecord`, so the pass maps record to
   row with `ReferenceEqualityComparer`: `TestRunRecord` is a record with value equality, and K1's identical rows would
   collide.
5. **Q3 needs a twin of a public member.** Changing `TestRunRecord.IsDiagramMarker` (TestRunRecord.cs:237-241) also
   changes the bars of a `kind: step` capture scenario, which draws the tests file's bars beside its own
   (IngestPipeline.cs:1319-1326). The prototype adds an internal `IsDiagramMarkerAsPublished` for the capture regime and
   the Cucumber builder. `BuildStepWindows` (IngestAttribution.cs:476) is left at `!= 0` (Q3 against §7, review item 13).
6. **The bar tie moves a Setup boundary.** Order's own sort ranks a Setup boundary 0, a stamped bar 1 and anything else 2,
   for tests with stamped bars only. A boundary placed from the calls' phases (IngestPipeline.cs:1405-1409, inserted at
   the Action request's index) now also sorts ahead of same-instant records that came before that request. No fact
   covers it.
7. **The trace-join mark makes `NoteCall` unsafe.** The prototype marks an ingest stamp by setting `OpenStepIsItsFlows`,
   whose only other reader is `StepCollector.NoteCall` (StepCollector.cs:557). Called with it, `NoteCall` files every
   ingested request under the host flow's open step in that test's `CallsInFlight`. By reading (not run), 5.31.2 does the
   same whenever the ingest runs in a host step of the same test id, as the replay's own `OpenStepOf` answers "its
   flow's" there (StepCollector.cs:117-120). So the replay
   must skip `NoteCall` as well as `OpenStepOf` (RequestResponseLogger.cs:91-93); `LogReplayed` skips both. The mark is
   load-bearing: on a two-caller, one-trace case (review item 2's shape, `<scratchpad>/proto/synthetic/N-shared-trace`)
   R1 reads the test's call `0.0` in both orders, and a mutant without the mark reads `0` under `--chronological`.
   5.31.2 reads `0`. Probe M has one trace per test but one caller, so the join never fires there.
8. **F14's stepPath effect does not exist under R1.** §3 and §6.3 say the host's id would "reset the resolver's current
   step for the calls after it". Untimed records lead their test's list (ByTimestamp; `OrderAsCallTree` keeps untimed
   units as roots in input order, IngestPipeline.cs:1606-1609), every later record of a tests-file scenario carries an
   ingest stamp (an id, or 0 for none), and a host step opened before the ingest has a lower id than every ingest id, so
   it never outranks a later stamp (ReportGenerator.cs:5436-5443). The plan's fact is green with the replay asking. Use
   the white-box fact, and name `NoteCall` (item 7).
9. **Byte-identical data files** (§8.2): see "In short", item 4. The prototype's fact drops the untimed pair.
10. **`Failures.md`** (§8.2, F12): see "In short", item 3, and §4 below.
11. **The model and the text differ in three places.** The model writes its main answers with assertion mode (a); §6.1
    and Q4 say (b), which the prototype builds. Calls agree either way, but probe G's tree differs from
    `spec-r1d-probes.txt`'s line (the prototype lists the child's assertion at `0.1.0`, which is what the probe table
    expects; the model's file says `0.2`). The model judges a pair at its earliest timestamp, the text at its request's
    else its response's; the prototype follows the model, and no input here tells them apart. The model ends a Background
    row's window at the next row of either list; the text does not say so (review item 13).
12. **F18.** One `DateTimeOffset.UtcNow` for the whole replay gives an untimed pair no duration (probe E: none, where
    5.31.2 wrote 16.16 ms). It still writes that clock as the call's timestamp (item 9).
13. **Ids.** `StepCollector.NextStepId()` is new (internal) to reach the counter (StepCollector.cs:24, 192). Ids are
    minted in start order over every row of a test, Background and own, assertions included. Nothing read
    `latestOpen` in a way an answer depended on (review item 11 holds).
14. **Not built:** Q8 (phase windows from R1's ends), Q12 (the overlap line in `IngestCommand`), the docs and wiki,
    Kronikol4J.
15. **Git.** One path-limited `git add -N` and `git reset -q --` over the two new files, to put them in the r1d diff; it
    touched only those index entries, and both files were left untracked as before. HEAD, the branch and every tracked
    file were not touched by it.

## 3. Probes

Every case A to L through the built tool with `run_cases.py`, `KRONIKOL_HISTORY=off`, `PROBE_OUT_ROOT` in the scratchpad.

| Tool vs model | default | chrono | pfs | setup, pfs-setup, chrono-pfs-setup |
|---|---|---|---|---|
| r1d vs `spec-r1d-probes.txt` | 184 of 184 | 46 of 46 | 112 of 112 | 8, 8, 8 |
| r1 vs `spec-r1e-probes.txt` | 184 of 184 | 46 of 46 | 112 of 112 | 8, 8, 8 |

(148 compared by script; case A's 18 label scenarios carry no test id in their read-back header, so their 36 calls were
read by hand: all `0` and `1`, as the model says.)

r1d and r1 give the same answer for all 366 call readings of probes A to L and list the same 90 trees. Listed trees
match the probe table in 30 of 32 scenarios (5.31.2: 23); the two others are Bs, the guessed Background, by design.

Probe M (`probes/M-playwright/run1`, `run2`, `run3-fast`, truth in `expected.json`):

| Tool | run1 | run2 | run3-fast | Trees as Playwright's |
|---|---|---|---|---|
| r1 | exact 37, short 5, none 4, WRONG 0 | the same | the same | 8 of 8, every run |
| r1d | exact 36, short 6 (`b-b-last` reads `0`, true `0.1`) | the same | exact 37, short 5, none 4 | 6 of 8 (b: `0.1.1 Branch A child`; b2: `1.1 Top A child`) |

r1 differs from the r1e model on no call. (The read-back's own "tree paths DIFFER" lines for probe M come from
`run_cases.py` taking the retry banner, "8 test(s) had more than one start", for a row.)

Two things the probes show beyond the model: the diagram of probe D draws "Given the parent" above `/first-instant` and
"When the next" above `/at-l0-boundary` (5.31.2 drew both calls above their bars), and sub-steps still draw no bar.

## 4. What the report says for a nested ingested scenario (probe J, a failing grandchild)

| Reader | 5.31.2 | R1 |
|---|---|---|
| `Failures.md` failing steps | `s0/0`, `s0/0.0`, `s0/0.1` | `s0/0`, `s0/0.0`, `s0/0.0.0` |
| `Failures.md` calls table | the four calls of step 0 | the same four calls |
| `query failures` | all four calls under `s0/0`; grandchild `s0/0.1` | `/parent-own` under 0, `/child-own` and `/child-after` under 0.0, `/in-grandchild` under 0.0.0 |
| `query steps` | flat | `0 [i0-i6] 4 calls`, `0.0 [i2-i6] 3 calls`, `0.0.0 [i4]` |
| `interactions --step 0.0.0` | nothing matched | `s0/i4 /in-grandchild` |
| `--group-by step` | one bucket, 0 | 0: 1, 0.0: 2, 0.0.0: 1 |

## 5. F14

See §1's table and §2 items 7 and 8. Run: the fact file `IngestHostStepTests.cs` (in r1.patch); the "asking" column is
R1 with `LogReplayed` asking `OpenStepOf` and calling `NoteCall` again, built once and reverted.

## 6. Scale

One test, 300 steps (60 groups of L0 > L1 > L2 > L3 plus a second L1, every step with `durationMs`), 1,000 calls
(`<scratchpad>/proto/gen_scale.py`). Wall time of `kronikol ingest`, best of 5, each run printing 5.31.2 as its version:

| Tool | Best | Runs |
|---|---|---|
| published 5.31.2 (Release) | 1.191 s | 1.234 1.427 1.559 1.191 1.306 |
| r1 Release | 1.146 s | 1.353 1.232 1.146 1.374 1.285 |
| r1d Release | 1.190 s | 1.279 1.354 1.314 1.190 1.202 |
| 5.31.2 from source, Debug | 1.225 s | |
| r1 Debug | 1.241 s | |

At ten times the size (3,000 steps, 10,000 calls) the wall times were noise (r1 12.9 to 19.2 s, published 11.6 to 13.9 s,
best of 3, with other sessions building). The pass alone, in process (Debug, best of 5): 3.2 ms to build and 23.7 ms with
stamping at the bench; 85 ms and 1,145 ms at ten times. The stamp scans every window of the test for each call, so it
grows as steps × calls per test. An index by top-level window would make it logarithmic.

## 7. Skew

Probes B, D, G and L with every interaction timestamp shifted by +50 ms and by -50 ms, default flags and
`--chronological` where the case runs it; calls whose stepPath changes against the unshifted run on the same tool:

| Tool | +50 ms | -50 ms | `--chronological` +50, -50 |
|---|---|---|---|
| r1 | 3 of 63: D `straddle` 0 to 1; G `in-bg` b0 to b0.0, `in-bg-child` b0.0 to b0 | 3 of 63: D `first-instant` 0 to none, `at-l1-boundary` 0.1 to 0.0, `at-l0-boundary` 1 to 0 | 1 of 38, 3 of 38 |
| r1d | 2 of 63 (as r1, without `in-bg-child`) | 3 of 63 (as r1) | 1, 3 |
| 5.31.2 | 3 of 63: D `first-instant` none to 0, `at-l0-boundary` 0 to 1, `straddle` 0 to 1 | 0 of 63 | 3, 0 |

B and L moved nothing on any tool. Every move is a call placed within 50 ms of a boundary (D is the boundary probe, and
G's Background windows are 100 ms with calls 50 ms from their edges). R1 moves both ways because it compares with starts
and ends at every depth. 5.31.2 moves one way only: it compares with top-level starts alone, and its answer at a start
already reads the step before (F7). The extra r1 move under +50 ms is (g): `in-bg-child` lands on its child's end,
which a half-open window no longer holds.

## 8. What the plan should change

- §8.2 F14: replace the stepPath fact with the white-box one, say the fault is on 5.31.2 too, and add `NoteCall` to F14,
  §6.3 and §7's RequestResponseLogger edit.
- §8.2 `Failures.md`: either add a FailuresDigestGenerator edit (each failing step's own calls, or the deepest
  failing step's) or reword: R1 fixes the addresses and `query failures`, and the digest table still unions failing
  ancestors.
- §8.2 byte-identical files: limit the fact to inputs without untimed calls, or stop writing the replay's clock as an
  untimed call's timestamp.
- §6.1 and §6.3: say the capture regime keeps today's top-level rule (not a plain stack) and the Cucumber lane keeps
  today's builder; drop "built by one method" or qualify it.
- §6.3 bar tie: name the Setup boundary placed from the calls' phases, or rank only the boundary placed from the steps.
- §7 edit sites: `BarsInCapture` computed before the tree pass (AddDiagramMarkers stops returning it);
  `IsDiagramMarker` needs an as-published twin for the capture regime; `FeatureSynthesizer.Build`'s public overload
  needs its own file-order pass; `BuildStep`/`BuildAssertionStep` become internal; `StepCollector` gains `NextStepId`.
- §10 Scale and Skew: record the numbers above, and the steps × calls cost.
- The model: write the fixture and probe reports with assertion mode (b), which the plan adopts.
- Take (f) and (g): no fact or probe A to L call moves, and probe M's trees and `b-b-last` become right.
