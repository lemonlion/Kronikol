# Third review of #231 R1 (`release/231-r1`, library build 4438c8c2d + what became 3a4f52405)

**How to run a case.** `$LAB/n.sh new FILE` runs a case file on the branch's libraries (`$LAB/lab2`, a copy of the lab with more words), `$LAB/n.sh base FILE` on f1a38a31b's
(`$LAB/labbase`; its DLLs are copied from a worktree whose build is stamped `5.45.4+f1a38a31b` and whose branch changes nothing in the tool, history, merge, rotation or query code).
Words added: `store X PATH` / `fetch PATH X` (folders written by the real 5.45.4 library are read by the branch's tool that way), `expected=N`, `title=`, `server=`, `found=NAME`
(a suite newly found), `specs`, `x(n.1;m.)=P` (an outline row, `m` null), `ids`, `root`, `diags`, `grep`, `ls`.

(Findings in the order they were confirmed; the final order of harm is at the end.)

---

## A. `record` drops a whole job when the last steps of two jobs look alike and the files are a released library's; the merge does too. Regression for `record`.

Ran, on folders written by the real 5.45.4 library (`cases/a3w.txt` writes and stores them on base, `cases/a3r.txt` reads them on the branch). A matrix; step 1 the unit tests, step 2 the
integration tests, which skip themselves for want of an environment; both second steps end in one second.

```
run A/Reports x=F!boom,y=P,z=P
run A/Reports i1=S,i2=S minute=1
run B/Reports x=P,y=F!bang,z=P
run B/Reports i1=S,i2=S minute=1
record A B        (and: import A B, merge out A B)
```

| | f1a38a31b | This branch |
|---|---|---|
| `record` | `x=F, x=P, y=P, y=F, ...` 10 scenarios from 2 shards | `left out B/Reports/History.run.json: the same fragment as A/...`; `x=F, y=P, z=P, i1=S, i2=S`: **B's failure is not in the ledger**, for good |
| `merge` | `i1=S, i2=S` (it never read `runs/`) | `x=F, y=P, z=P, i1=S, i2=S`, and a diagnostic that B's five "were supplied twice": B's `y=F` is lost |
| `import` | loses `x` (`x=P@2, y=F@2`) | loses `x` (`x=P@2, y=F`): A's failure passes for B's first try |

- **Cause:** the cure of the second review's finding 1 compares the processes that the files on top name. A file of 5.45.4 or older names none, so `Before(...)` is empty on both sides
  (`RunsOwnProcesses.CopiesAmong`), and `HistoryCommand.Copies` never looked beneath at all: two fragments on top that are byte for byte the same take `runs/` of one of them away
  (`HistoryCommand.cs`, `foreach (var (copy, of) in Copies(fragments))` with `IsBelow`). What is kept beneath says that they are two, and nothing asks it.
- **When:** the tool (or the history action) is newer than the library in the test projects, which is the usual order of an upgrade.

## B. A merge of the whole folder loses a failure, and says that it has it: two report names and one process killed while it wrote

Ran (`cases/e8.txt`, E8; found by random world 20307).

```
run job c=P report=Contract
run job a=F!boom,b=P minute=1 report=Unit
run job c=P minute=2 report=Contract wrote=data+fragment+other      # killed before its Run.json
run job z=P minute=3 report=Unit
merge out job
```

- **Came out:** `c=P, z=P`, green. On stderr and in the report: "an earlier process of this run ended at ... having run 2 scenarios and failed 1, and its report was not kept: 1 scenario it failed is in the
  merged report without its steps, and 1 scenario that it alone passed is missing." Its report is there (`runs/gh_1007_1/Unit.krkl`), and the failure is not in the merged report.
- **Should:** `c=P, a=F, b=P, z=P`. The data file alone gives `a=F, z=P`; `record` and `import` have `a=F`. With a later pass or failure of `a` (E8c, E8d) the merge is right, as the later row stands.
- **Not a regression** (base reads the two reports on top alone), but it is the loss R1 is there to end, and here with untrue words.
- **Cause, two that meet:**
  1. `RunRotation.LastProcessOf`: a process that is known by its *report* names those of its own report alone, so its number comes out too low where another report's ran before it (`After` -> `RanProcess.After` /
     `AsItSays` -> `NumberAfter`). That number goes into the `Run.json` of the folder it is moved to (`onTop`: `"process": 1`), while the list the next process hands on has the right one (2), worked out from the
     killed one's fragment. With two killed processes the numbers can also come out twice in one list (`[1, 2, 2]`, E5) and are then counted on by `Numbered`.
  2. `EarlierProcess.WhereTheyAre` and `RunsOwnProcesses.WithTheRestOfItsRun` take a kept report for a named process only where the two numbers agree. So the process is written down as "nowhere", the merge puts its failures
     back from the list, skips the kept report (`marks.Exists(mark.IsWrittenAgain)`), and then `WithoutWhatIsWhole` strikes the rows again, because `processes.All` has the kept report's mark: "its own report is among those merged".
- The second half is the dangerous one: any kept report that is counted as given and then not laid takes the failures of its process with it. Striking rows for the reports that were really laid would make a wrong number harmless.

## C. One failure put back from the list takes every picture out of the merged CI summary, and the merge says something untrue about it. Regression.

Ran (`cases/b1.txt`).

```
run job a=F!boom,z=P calls=2
run job c=P minute=1 calls=2
alone job art
merge art --ci-summary          (rawmerge art -o out/Combined.html --ci-summary)
```

- **Came out:** no picture in `CiSummary.md`; "The diagrams are shown as their PlantUML source, without pictures: the report does not say which PlantUML server its run uses (a mergeable report says it since Kronikol 5.37.1)", and the
  same as a warning on stderr. The report says it. The merged data file has no `plantUmlServerBaseUrl` either, so a merge of it has none.
- **Should:** the pictures, as the whole folder gives them (B2 in the same file), and as base gives them for the report alone.
- **Cause:** `RunsOwnProcesses.FailuresOf` makes a report of the list, without the server; `MergeableReportMerger.MergePlantUmlServer` takes it for a report of an older Kronikol that does not say (`silent`). One such row in one of ten
  shards is enough ("1 of 10 reports does not say"). A report made of a list holds no diagram, so it has no vote to give.
- It comes exactly where a run failed and the recipe uploads the data file alone.

## D. One project's missing process makes every other project of the merge "partial": their removed tests are no longer said. Regression.

Ran (`cases/j3.txt`), on both builds. `Alpha.Tests` is whole and has lost one test of 21; `Shop.Tests` ran in two steps, and its data file alone is uploaded, as the recipe has it. Nothing failed anywhere.

```
(three recorded runs of Alpha.Tests: 20*a=P,gone=P)
run alpha 20*a=P suite=Alpha.Tests
run shop s=P,t=P
run shop u=P minute=1
alone alpha art/alpha ; alone shop art/shop
merge art --history ledger     and then: query history out/Combined.krkl
```

- **Came out:** merge: no history line at all. `query history`: `nothing changed`, and "Alpha.Tests: this run is partial: 20 scenarios, the last full run had 21 — a filter answers for what ran of it only".
- **Should, and on f1a38a31b:** `1 absent`, "Alpha.Tests: 1 absent". No filter was used, and Alpha's run is whole.
- **Cause:** `MergeableReport.MissesScenarios` is one flag for the merge (`MergeableReportMerger.cs`, `reports.Any(r => r.MissesScenarios)`), written as `partial` at the file's root; `MergeCommand.HistoryRunsOf` and
  `QueryCommand.History.Rebuilt` give it to the run of each suite. Since 5.40.1 a merged file says such things by suite (`suites[]`, `SuitePart`), and this one is not among them.
- It is no rare case: one project with a second step or a retry among nine, and the other eight lose the word in every run, as long as the recipe uploads data files alone.
- **And for good, where that merged file is imported** (`cases/j5.txt`, J5): `history import out/Combined.krkl` writes `Alpha.Tests ... partial=True`. On base `partial=False`. A partial line is no run that later
  ones are read against, so what Alpha lost in this run is never `absent` in the next either.

## E. A merge writes the specifications of a whole suite though a process of the run said how many tests it has (low; not a regression)

Ran (`cases/c2.txt`, C4; C5 is the control).

```
run job a=F!boom expected=10 specs        # stops at the first failure: 1 of 10 tests ran
run job a=P minute=1 expected=1 specs     # the retry of it alone, which counts what it was to run
merge job
```

- **Came out:** `expectedTestCount: 1` in the merged file, and Specifications.html and .yml are written as the whole suite's. With one more test that passed in step 1 (C5): "Specifications not written: Shop.Tests: 2 of 10 tests".
- **Should:** not written, "1 of 10 tests". `CountTheSuites`' own words: a run's suite "has as many as the largest number any of them gives".
- **Cause:** `RunsOwnProcesses.LaidOver` gives `OfOneRun` only the processes that have a row left (`parts`), and with one part not even that: `whole = parts.Count == 1 ? parts[0] : ...`. The number of a process all of whose tests
  ran again is dropped. It is lost among three processes as well (10, then 2, then 1: the merge says 2).

## F. Options that two steps of one job differ on fall to their defaults without the word that two folders get (low; regression of the title)

Ran (`cases/c2.txt`, C2 and C3).

```
run job a=P,b=P title=Unit_tests
run job c=P minute=1 title=Integration_tests
merge job
```

- **Came out:** the merged report is called "Test Run Report", and nothing says why. The same two reports in two folders (C3): "The reports differ on 1 report option, left at its default: testRunReportTitle. Set it with --report-options."
  On base the merged report had the title of the report on top.
- **Cause:** `OptionsDiffering` of the inner merge (`OfOneRun`) is thrown away: the outer `MergeableReportMerger.Merge` computes it again from reports that have lost the option already, and sets `OptionsDiffering = optionsDiffering`.

## G. "Report 4 names no suite", where three were given (low; regression)

Ran (`cases/d1.txt`, D1; D2 is the control).

```
run one a=P,b=P host=net8.0_linux_x64
run one a=P,b=P minute=1 host=net10.0_linux_x64
run two m=P suite=Alpha.Tests
run three m=P suite=none found=-
merge one two three
```

- **Came out:** "Merging 3 report file(s)", and then the diagnostics "Report 4 names no suite, ... Set SuiteName in that project" and "Merged 4 reports that do not agree on the environment". **Should:** report 3, as base says: the number is the place in the list that
  the command has printed (`UnnamedDiagnostics`' own comment). A kept report that is given by name beside the one on top moves the numbers the other way.
- The numbers in the diagnostics on `HistoryShapeTemplates` and parties ("reports 1 and 3 record ...") are made the same way (reasoned).
- **Cause:** `RunsOwnProcesses.PutTogether` returns a report for each leg and none for what lies beneath another, and `MergeableReportMerger.Merge` counts those.

## H. An older tool's merge of the same run beside its shards is no longer known for a copy where the two differ in an id or in tries (low; regression)

Ran: `cases/d3w.txt` on base writes a shard and its merge, `cases/d3r.txt` reads them on the branch; `cases/h1w.txt` and `cases/h1r.txt` the same for a job of two steps.

- `run s1 x(n.1;m.)=P,x(n.2;m.)=F,y=P` (an empty cell), merged by 5.45.4, then the branch's tool over a folder that holds both: `x=P, x=F, y=P, x=P, x=F`, "1 scenario(s) were supplied twice". **Should:** 3 scenarios, as base has it: the failing row is there twice.
- **Cause:** `WhatItIs` goes by the id a file was written with. A merge by 5.45.4 wrote one it had computed without the null, its shard's file has the run's own. `OthersScenarios` got `ScenarioStableId.Under` for just this, for the merges before 5.40.1 alone.
- The same for a test that recovered (`a=P` in the older merge, `a=P@2` now). Both need the same run merged by two versions, so they are rare.

## I. `import` is silent about a process that left its fragment alone, and its line says the opposite of `record`'s (low)

Ran (`cases/j5.txt`, J6; `cases/k1.txt`, K5).

```
run job a=P,z=P
run job q=F!bang minute=1 wrote=fragment      # killed after History.run.json, before its report
import job        ->  a=P, z=P   partial=False, no word
record job        ->  a=P, z=P, q=F
merge job         ->  a=P, z=P, and a warning: "it ran 1 scenario, of which 1 failed: q"
```

- The line is in the ledger for good, whole and green. Nothing says that the folder's last process left no report, which `History.run.json` beside `runs/` shows. Base's import is as silent.

## J. `query diff` counts the calls of a failure put back from the list as lost, and what the merge knows it lacks as gone (low)

Ran (`cases/q2.txt`).

```
run green a=P,z=P,c=P run=6 calls=2
run job a=F!boom,z=P calls=2 ; run job c=P minute=1 calls=2 ; alone job art ; merge out art
query diff green/TestRunReport.krkl out/Combined.krkl
```

- **Came out:** "Tracking (4): total 4 → 2 calls (-2) · Stock0 2 → 1 calls (-1) · Stock1 2 → 1 calls (-1)", and "Gone (1): z".
- **Should:** nothing under Tracking: the row's calls are unknown (`callsUnknown`), which the scenario list and `flow` say already. And of `z`, that the merged file lacks it (`partial`), not that it is gone.
- **Cause:** `TrackingLosses` (`QueryCommand.Search.cs`) sums the calls of every matched scenario, a `CallsUnknown` one's as none; the verb does not read `ReportIndex.Partial`. This is the check a suite runs after a change to its
  tracking, so a loss it invents is looked for.

## K. One process that draws its run under two report names: the retry's pass leaves the failure in the ledger, and the first name's data file says nothing of it. Regression in the ledger.

Ran (`cases/l5.txt`, L5 and L6, on both builds). A host that writes one run as two reports (one full, one short) into one folder; both have the same tests and times.

```
run job a=F!boom,z=P report=Full ms=1000 recorded
run job a=F!boom,z=P report=Short same ms=1000 recorded        # the same process
run job a=P minute=1 report=Full ms=2000 recorded              # the retry
run job a=P minute=1 report=Short same ms=2000 recorded
ledger
```

- **Came out (the line the runs amend themselves):** `a=P, a=F, z=P`, 2 shards: a recovered test is red, for good. **On f1a38a31b:** `a=P@2, z=P`.
- **L6:** the retry runs `c` alone, and Full's data file is what is uploaded: merged `c=P`, green, no word of `a`. The `earlierProcesses` of Full.krkl is empty (Short's names the process). Base is green there too.
- **Cause:** `RunRotation.Claim.Before` drops the drawing under the other name from the list ("the same run drawn twice": `HasTheResultsOf`), and that drawing's `Run.json` takes the first one's place. So from then on the run knows
  a process that wrote `Short`, and none that wrote `Full`. The next process's `Full` finds no process of its leg (`EarlierProcess.IsOf` compares the report's name): in the data file it names none, and in the ledger
  `AmendingProcess.Over` lays it beside the line as a shard. Its `Short` would put that right, but `IsWrittenAgain` finds each of its rows in the line by now, as `Full` has just added them, and refuses it.

## L. A step that passes its tests and one of another job that skips the same tests are one process where they end in one second: `record` and `import` drop the passes. Regression.

Ran, all files by the new library and all there (`cases/m1.txt`; M3 is the control, `cases/m1b.txt` the same on base). A matrix whose integration tests run on one leg and skip themselves on the other.

```
run B t1=P,t2=P,t3=P
run B u=P minute=1
run C t1=S,t2=S,t3=S
record B C        (and import B C)
```

- **Came out:** `t1=S, t2=S, t3=S, u=P`, 4 scenarios, `partial=False`, no word: the three passes of B are not in the ledger, for good. **On f1a38a31b, and with C's step a second later (M3):** 7 scenarios, `t1=P, t1=S, t2=P, t2=S, ...`.
- **A merge of the two data files alone** (M1, `out2`): `u=P, t1=S, t2=S, t3=S`, and nothing is said of B's three passes, which "1 scenario that it alone passed is missing" is there for; nor is the file `partial`.
- **Cause:** `ProcessMark`. `HashOf` leaves out on purpose whether a test that did not fail passed, and `TookOf` gives null where none took a millisecond, which a process that skipped everything never has; null is "nothing says", and agrees with any time
  (`Agree`). So the two are one, `ProcessesGiven.IsElsewhere` finds B's first step under C, and `RunLegs.Laid` marks every row of it `RanAgain`. The reasoning in `HashOf` ("nothing is lost where one is taken for the other") holds for failures alone.
  A time of its own for "none took any" (and null for "nothing says" only) tells them apart.
- Two steps that both skip everything, in one second, are one as well, with every file there: one leg's `S` rows are gone from the ledger (seeds 20007, 20009, 20010 of `cases/r1.out`). Section 7 names that for a reader that has only what a later process wrote down.

## M. "What it ran is not in the merge", of a report that is in it (low to medium: untrue words, and `partial`)

Ran (`cases/n1.txt`, N1).

```
run job a=F!boom,b=P report=Unit
movefile job/Unit.krkl collected/Unit.krkl          # a step collects each data file into a folder of its own
run job c=P,d=P minute=1 report=Contract
merge out job collected
```

- **Came out:** all four rows, and "Warning: job holds no Unit report, which a process of the run gh:1007:1 wrote or was writing when it died. What it ran is not in the merge: it ran 2 scenarios, of which 1 failed: a." It is in the merge, `a=F`
  included, and nothing died. The merged file is `partial` by it, its history says no absent test (see D), and the specifications are not written.
- **Cause:** the last loop of `MergeInputs.StandInsOf` looks for the process's report among the files of that folder and its `runs/` alone (`there`), and not among all that the merge was given. `IsItsReport` can tell it wherever it lies, by run and end.

## N. `import` does not ask the report on top where that is another project's: a recovered test is red in its line, which `record` and the merge have right (low to medium; not a regression)

Ran (`cases/r5.txt`; found by `holes 20000 20060 long-suites-hosts`, seeds 20032 and 20054: in those 61 worlds the merge and `record` were right every time).

```
run job t1=F!boom,z=P
run job t1=P minute=1
run job m=P minute=2 suite=Alpha.Tests           # one folder, one report name
copy job art ; delif art/runs/gh_1007_1-2        # the retry's own files are not in the artifact
```

| | Shop.Tests |
|---|---|
| merge | `z=P` and a warning that one scenario is missing |
| `record art` | `z=P`, `partial=True` |
| `import art` | **`t1=F, z=P`, `partial=False`**, under the word that 1 scenario is not in its line |

- The other way round (R2: `t1=P`, then `t1=F` in the process that is missing): merge and `record` `t1=F, z=P`; `import` `t1=F, t1=P, z=P` from 2 shards.
- **Cause:** `import` groups reports by suite and id before it lays anything (`RunsOf`, `known.GroupBy(r => r.Run)`), so a kept report of Shop beneath Alpha's stands alone (`ShardsOf`, `alone`) and is laid by its own list, which is from before the
  retry. What Alpha's list says of that process (`ranAgainBy`) is asked for the missing ones only (`Beside`). `record` groups by folder and id.

(On finding A, `import`: with the files of 5.45.4 a kept step that skipped everything is taken for a copy of another job's *kept* step too, and then A's failure passes for B's first try: `cases/o2w.txt` and `cases/o2r.txt`, O4 and O5: `t1=P@2`, where the
merge and `record` have `t1=F, t1=P`. Base has `t1=F@2` there.)

## O. HIGH, regression. `record` and `import` lose every failure of a job, with all files there, where another job's first step failed the same tests at once and recovered them

Ran by the new library (`cases/u4.txt`, U4 and U5, on both builds; `cases/u1.txt`, U1 to U4, for the data files alone). Two legs of a matrix on one host. A fixture throws on both, so every test of the first step fails in
0 ms, and both steps end in one second. A's retry passes them, B's second step runs other tests, or skips these.

```
run A a=F!fixture,b=F!fixture ms=0 samezero
run A a=P,b=P minute=1
run B a=F!fixture,b=F!fixture ms=0 samezero
run B c=P minute=1
record A B          (and import A B)
```

| | f1a38a31b | This branch |
|---|---|---|
| `record`, `import` | `a=P@2, a=F, b=P@2, b=F, c=P` | `a=P@2, b=P@2, c=P`: **green, no word**, 2 shards |
| merge of the folders | `a=P, b=P, c=P` | right: `a=P@2, b=P@2, a=F, b=F, c=P` |
| merge of the two data files alone (U1, U3) | | `a=P@2, c=P`: green, and no word of `a` |

- **Cause:** the two first steps have one mark: one second, the same tests, the same failures, and no time (`ProcessMark.TookOf` is null where no test took a millisecond, and null agrees with everything; equal times of a few quick tests do it too).
  `RunLegs.Of` asks `given.IsElsewhere(...)` even of a fragment that lies beneath its own top, so B's first step "counts with A's", and `Laid` marks all its rows `RanAgain`. In a merge of data files alone `ProcessesGiven.Settle` lets the top speak
  that leaves *the least* standing: A's, which ran them again.
- Section 7 has two such legs as a limit, "to whoever has only what a later process wrote down", and says "What failed is still red, once and not twice". Here all files are there, and where one leg recovered it and the other did not it is not red at all.
- **What would tell them apart without a time:** two processes of one folder know each other. Where two tops both name a process and neither names the other, they are of two folders, and what they name is two processes, whatever its mark. (That
  cures L as well.)
- **Real times do it as well** (`cases/z1.txt`, Z1): two quick tests that took 5 and 6 ms on both legs give the same green line, `a=P@2, b=P, c=P`.

## P. `partial`, and the words on what is missing, stay when nothing is missing any more (low)

Ran (`cases/t5.txt`, T5).

```
run job a=F!boom,z=P calls=2
run job c=P minute=1 calls=2
alone job art ; merge m1 art ; merge m2 m1 job
```

- **Came out:** `m2` holds `c=P, a=F, z=P`, all with their steps, and still `partial: true` and the diagnostic "1 scenario it failed is in the merged report without its steps, and 1 scenario that it alone passed is missing. Give the merge Run.json and runs/".
  The folder merged by itself (`m3`) has neither.
- **Cause:** `RunsOwnProcesses.WithoutWhatIsWhole` strikes the rows an earlier merge had put back, and leaves that merge's `MissesScenarios` and its diagnostics; the merger then takes any report's flag for the whole.

---

# The findings in order of harm

"Regression" means that I ran the same case on f1a38a31b and it was right there; "no", that base had the same fault. B, C, E, F, G and N were run on base last, in one file (`cases/onbase3.txt`, `cases/onbase3.out`).
I have not run anything on the fixes made in the tree since 3a4f52405.

| | | Harm | Regression |
|---|---|---|---|
| 1 | **O** | `record` and `import` lose a job's failures, all files there: green, no word. The merge of data files alone too | yes, for `record` and `import` |
| 2 | **A** | `record` and the merge lose a job's failures with a released library's files; `import` shows one as recovered (said to be fixed in the tree) | yes, for `record` |
| 3 | **B** | The merge of a whole folder loses a failure and says it has it, after one process was killed (said to be fixed in the tree) | no |
| 4 | **K** | Two report names by one process: a recovered test stays red in the ledger; the first name's data file alone merges green | yes, in the ledger |
| 5 | **I** | `import` writes a green, whole line over a process that left its fragment alone, which failed | no |
| 6 | **N** | `import` leaves a recovered test red where another project's report is on top | no |
| 7 | **L** | `record` and `import` drop a job's passes from the ledger line | yes |
| 8 | **D** | One project's missing process hides the removed tests of every other project; imported, it marks their lines partial for good | yes |
| 9 | **C** | No picture in the CI summary, and an untrue reason (said to be fixed in the tree) | yes |
| 10 | **M** | "Not in the merge", "when it died", of a report that is in it; `partial` by it | not run on base |
| 11 | **J** | `query diff` counts unknown calls as lost, and what is missing as gone | not run on base |
| 12 | **H** | An older tool's merge beside its shards: rows twice, a failing one among them | yes |
| 13 | **E** | Specifications of a whole suite from a part of it | no |
| 14 | **P** | `partial` and its words outlive their reason | not run on base |
| 15 | **F** | Differing options of two steps dropped without a word | yes, for the title |
| 16 | **G** | The number of a report in the diagnostics is not its place in the list | yes |

O and L have one root, and so has the part of section 7 that O contradicts.

# Seen, not proved

- **All data files in one folder** (an artifact download that puts every job's file together): where B's only step has the mark of A's first, `PutUnderTheOneBeside` would lay B beneath A, and A's retry would recover B's failures, in the merge. O's shape. `cases/y1.txt`, **not run**.
- A failure put back of an outline row whose name does not hold its values says "x" and not which row. Seen in the output of `cases/g1.txt`, G2; not weighed.
- `FailuresOf` takes the feature of the report on top by its name, so another suite's failure would get that feature's tags and description. Read only, no case.
- The names of failed tests go to the console as they are (`MergeInputs.WhatItRan`), where other outputs break what a CI acts on. `cases/l1.txt`, L4, was to show it and does not: the name in it was cut at its "=".
- `query services` ends with "a service missing here was never called" over a report with a row whose calls are unknown. `cases/q1.txt`.
- A duration on a half millisecond is rounded differently by `Rebuilt` (seconds times 1000) in 0.6% of such values, and an `import` without fragments would then not know the process. Computed, not run, and very rare.
- Two versions of Kronikol in one folder with two report names: 10 of 51 worlds differ (`cases/p2.out`). I looked at five: one cause is the one the tree has fixed since, the others are files an older Kronikol wrote over. The other five are not worked through.
- 3 `import` lines and 9 merges are red otherwise than they should be in `cases/r1.out`, where I gave all jobs equal times on purpose. The merges I read come from the copy rule that base has (same id, result, time and message); I did not run them on base, nor work through the three imports.

# What held

- **Suites, hosts, unnamed suites, merges in stages** (`mix`, 43 worlds): merged at once, in two stages, and again with one of the parts, in either order: the same rows, what failed last red, no id twice, and the relationships of each suite equal to the calls the file holds. Of 31 more
  that compared start, end, run ids, `partial` and expected counts, 29 were the same; 2 differ in how the counts of projects without a name add up in stages, which is #153's rule by my reading.
- **Artifacts with holes** (`holes`, 61 worlds): the merge and `record` right in all, their words on what is missing counted against the truth; `import` in 59 (N).
- **`KeepRuns` 1 to 3** (`worlds ... prune`, 61): all right. On CI nothing of the same run is pruned, so only those with a host's id can have tested it, and I did not count how many really pruned.
- **Folders by the real 5.45.4** with times of their own (40 matrices): what is red is right in all three readers.
- The first runs of the given generators were cut off by my time limit (`w1` to `w4`, 69 worlds begun): what is red was right in every reader but for B and a report torn in half on top, which stops the merge as a damaged file does. Rows differed where two report names share
  one fragment (section 7), and where nothing was kept.
- By hand: processes that end on fractions of a second; the runner's own tries with a process's; rows that are not tests; bypassed and skipped after a failure; attachments of one name in two processes and two suites, and in a merge of a merge; hashed error keys; a merge written into
  the job's own folder; the recipe's paths without fragments; an older Kronikol's steps with the new one's on top, one host; plain JSON; a project without a suite beside one with; odd run ids; `import --run-id`; last processes that died, with and without another shard.

# What I did not check

- The fixes made in the tree while I reviewed. Everything here ran on the build in `$LAB/lib`.
- Base by a build of my own: its DLLs are from another worktree, stamped `5.45.4+f1a38a31b`; what was uncommitted there when it was built I cannot rule out.
- The merged page in a browser; Linux and macOS; a real retry extension and a real framework; the history action.
- Cost and memory. The fingerprint bridges between processes (#246). XML and YAML data files.
- A newly found suite (#194) against lines from before 5.43.1: my case (`cases/g1.txt`, G3) wrote those lines with today's version on them, so it shows nothing.
