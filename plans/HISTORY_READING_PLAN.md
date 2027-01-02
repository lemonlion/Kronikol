# History reading plan: #231

**Written:** 2026-12-27, at 5.35.2 (main at `16559d9f`). **Status: green-lit in full on 2026-12-28**, every question of section 12 at its
recommendation, and being executed. Section 15 is the log, and says where what was built differs from what sections 5 and 6 say.

Evidence labels: **RUN** (measured here by a probe in the harness, on 5.35.2's own source unless it says prototype), **READ** (in the
source, `file:line` at `16559d9f`), **ISSUE** (taken from #231), **INFERRED** (reasoned from facts, stated by none). Every CI run is
simulated: the provider's variables are set by hand. Wiki lines are at `4f39b4c`. Every RUN line has its probe and its output in
[`HISTORY_READING_PLAN.harness/`](HISTORY_READING_PLAN.harness/README.md).

#231 reports that `kronikol merge --history` builds the run's line of history from the report files alone. The options a host set in code
and the attempts kept under `runs/` never reach it, so in some cases the merged report gives another verdict than the run gave itself. It
suggests putting those options into `History.run.json` and reading that file, and `runs/`, beside each report.

The issue is right, and it describes the smaller part of the fault. Where one CI job ran its tests in two processes, a merge does not only
misread the history: it drops the scenarios the first process ran, failures included, and says nothing. And the merge is not the only reader
that has to guess what a run already knew.

## 0. Summary

1. **The issue is valid (RUN).** All ten rows of its table and both of its "two more" reproduce on 5.35.2. In 36 of its 61 generated cases
   the merge and the run agree on every field (§2.1).
2. **The worst of it is not in the issue: a failing run merges green (RUN).** A job runs its tests in two steps, or a retry extension runs
   some again in a second process. The second process's report replaces the first's, which is kept under `runs/`. The merge skips `runs/`,
   so the merged report holds what the last process ran: 3 of 4 scenarios, all passing, where step 1's test had failed. `kronikol history
   gate` over that job's own folder says `gate: passed` and exits 0. `history record` has read both processes since 3.27.0. No other reader
   does, and `record` itself loses a failure when the second process skips the test (§2.2).
3. **The options are unknown to every reader outside the run, not to the merge alone (RUN).** With `HistoryCountRuns = 1` in code, the run
   says `1 behaviour changed` and the gate passes. Told `--count-runs 1`, it fails. On a pull request `query failures` says `unknown - no
   earlier run in this stream` of a test the run itself called `broke` (§2.3).
4. **Two of the ten rows are not about history at all (RUN, READ).** The merge computes each scenario's `stableId` again, although the file
   holds it, and gets another one (§2.4).
5. **The issue's own fix would not reach most merges (READ).** The wiki's recipe uploads the report alone, so there is no fragment beside it
   to read. A merged report has none either, so a gate over one would stay as blind as it is now (§4).
6. **The root cause: readers work out again what the run has already decided (§3).** A run settles its line of history, each scenario's id
   and the settings it reads its past under. The first goes to a side file, the second to a place the merge does not look, the third
   nowhere.
7. **The fix is two releases, a patch and a minor.**

   | | What | Fixes | Needs |
   |---|---|---|---|
   | R1 (§5) | **The merged report is the run.** Each process writes down the ones before it and what they failed. The merge puts them back, whole where it has their reports and as failed rows where it does not, and keeps the ids the reports hold | Four of the ten rows, and the failing run that merges green, whatever a workflow uploads | #246's R1, for the host a fragment ran on |
   | R2 (§6) | **A report carries its run's line and settings.** Every reader takes both from the report, and over a folder reads the whole run | The other six rows, both of the "two more", the gate and the query verbs | #230's release and #246's R1 |

8. **A prototype of both does what is claimed (RUN, §8).** With R1 the merge agrees with the run on every field in 38 of the 61 cases, with
   both in 56, and the other five are explained. Two independent reviews broke the design twice, with 23 findings. Each is taken in, or is a
   limit that §7 names; what the second one changed is designed here and not prototyped yet. The line costs a mergeable report 0.6 to 0.8%
   of its JSON.
9. **Four decisions for the owner (§12).** Each changes what somebody sees. Two weigh most. Does a merged report gain what an earlier
   process ran, so that a merge that read green may read red (Q1)? And do the gate and the query verbs follow what the suite set in code, so
   that a gate may change its answer (Q3)?
10. **One fault found on the way needed no release, and is fixed:** the wiki's merge recipe uploaded `**/Reports/TestRunReport.json`, and a
    run has written `TestRunReport.krkl` by default since 5.0.0, so a job that copied the recipe uploaded nothing (RUN). #230's session
    corrected the wiki on 2026-12-27 (`3786d74`). A job that copied it before still has the old line. This plan adds three paths (§5.2).

## 1. The report (ISSUE)

| What #231 says | Verdict |
|---|---|
| A merge builds its line from the report files alone, so options and `runs/` never reach it | Right (READ: `MergeCommand.cs:272-281` builds it, `:459-463` skips `runs/`) |
| The table's ten rows | All reproduce (RUN) |
| "Only what a merge says is affected: `history record` writes the ledger, and a merge doesn't touch it" | Wrong twice. The gate and two query verbs guess the same options (§2.3). And in the seventh row it is `record` that is wrong: it calls a test that passed both times `flaky`, and writes that into the ledger. `1 flaky` is right there, which neither side says (§2.2) |
| Which shard is given first decides a scenario that fails in one and passes in another | Right (§2.5) |
| Silent about a real change across a shape rule upgrade | Right, and still so between rules 11 and 12 (RUN: three runs by 5.34.2, one by 5.35.2) |
| "In other cases only fields behind the line differ" | Right. With R2 all of them agree |
| Fix: the options in `History.run.json`, read beside each report, with `runs/` | Half of one (§4) |
| "A merge given only the report files would still have to fall back to the defaults and say so" | Not when the report carries what the run knew. Falling back, and saying so, is then for reports of older libraries |

## 2. What was measured

### 2.1 The issue's cases (RUN)

| Case | The run's own line | The merge, 5.35.2 | With R1 | With R1 and R2 |
|---|---|---|---|---|
| Five options (`HistoryBranch`, `HistoryPartialRun` either way, `HistoryCountRuns`, `HistoryMinRuns`, `HistoryReordered`), six rows | As in the issue | As in the issue | The same | The run's |
| A retry in a second process | `2 flaky`, one of them false | `nothing changed` | Both `1 flaky` | Both `1 flaky` |
| The same, the failed test alone | `1 flaky` | `nothing changed` | `1 flaky` | `1 flaky` |
| A null in `ExampleValues`; two features of one display name | `nothing changed` | `1 new` | `nothing changed` | `nothing changed` |
| A scenario failing in shard `a`, passing in `b`, the shards given `b` first | `1 always failing` | `1 broke, 1 fixed` | The same | `1 always failing`, in either order |
| A shape rule upgrade | `1 behaviour changed` | `nothing changed` | The same | `1 behaviour changed` |
| Cases that agree on every field, of 61 | | 36 | 38 | 56 |

After R2 five cases still differ, and in none is the merge at fault. In `reorder` and `window` the harness does not hand its own reading the
option, and the merge has it right. `rerun-failed-job`, in two variants, is two runs in the ledger by design. `two-suites` is #152.

The cases were run twice: by #231's own harness on the published package, and by a port of it that runs them in one process on any build.
The two agree in 60 of the 61. In the other, `pr-branch-no-base`, the original reads the merged report in the run's environment and not in
the merge's, and misses the difference.

### 2.2 A run that took two processes (RUN)

A job runs its tests in two steps into one reports folder, under one run id. The first step's test fails and the second's passes. Another
job is the run's other shard (`two-steps-readers`).

| Reader | 5.35.2 | With R1 | With R1 and R2 |
|---|---|---|---|
| `kronikol merge` of both jobs' folders | 3 scenarios, all passing, `nothing changed` | 4 scenarios, `1 broke` | 4 scenarios, `1 broke` |
| The same, given the reports alone, as the wiki's recipe uploads them | The same, and nothing said | 4 scenarios, `1 broke`: the failure is a row without its steps, and a warning says where they are | As R1 |
| `history gate` on that job's folder | `gate: passed`, exit 0 | The same | `gate: FAILED (new-failures 1 > 0)`, exit 1 |
| `query history` on it | `nothing changed` | The same | `1 broke` |
| `history record` | All 4 scenarios | All 4 | All 4 |

The step that failed is red in CI by itself. What stays green is whatever reads the reports after it: the merged report a team opens, and
the gate, which is there to decide. Where the test step runs with `continue-on-error` so that the gate can, nothing is red at all. A retry
extension is the plainer case: the job goes green, and nothing outside the ledger says that a test needed a second try.

**A failure and then a skip is lost everywhere** (`failed-then-skipped`, the review's). Step 1 runs the integration tests, and one fails.
Step 2 runs the whole suite without their environment, so they skip themselves. The merged report says `# No failures`, the gate passes, and
`record` writes `SP`: the later process's result wins, whatever it is (READ, `HistoryLedgerWriter.cs:498-502`).

Two more faults of `record` show in a retry, and both go into the ledger for later runs to read:

- **It calls a test that passed both times a pass on retry.** Where the second process runs the whole suite again, the line's `attempts`
  read `22` where `2-` is right, so the test is `flaky`. `HistoryFold.Attempts` adds the tries of every scenario both processes ran,
  whatever the first one's result was (READ, `HistoryLedgerWriter.cs:500`).
- **It writes a run that recovered down as failed, where two rows share an id.** Two rows of a data-driven test look alike, the second
  fails, and a retry runs that one alone. The k-th row of an id is taken for the k-th, so the retry's pass is laid over the first row's and
  the old failure stays: the line reads `PF`, where `PP` is right (`look-alikes`).

And a consumer who has worked around the missing scenarios by giving the merge both reports by name (`merge Reports/runs/<run> Reports`)
gets `1 broke, 1 new` for a test that recovered.

### 2.3 What a reader outside the run has to guess (RUN)

| Reader | 5.35.2 | The run said |
|---|---|---|
| The gate on the run's own folder, `HistoryCountRuns = 1` set in code | `nothing changed`, exit 0. With `--count-runs 1`: exit 1 | `1 behaviour changed` |
| The gate on a merged report | `behaviour verdicts off`, whatever it is told | |
| `query failures` on a pull request | `unknown - no earlier run in this stream` | `broke` |
| `query history`, the gate and the merge over a pull request's report on somebody's own machine | 0 runs, in the pull request's own stream | `1 broke`, against 6 runs of `main` |
| The gate on a data file copied without its folder, `HistoryPartialRun = false` | `nothing changed` | `10 absent` |

A suite that sets an option in code has to say it again to each reader as a flag. BreakfastProvider sets `HistoryMinRuns = 3` in code and
repeats `min-runs: '3'` in two workflows (READ, `640c190`: `_tests.yml:303`, `_tests-tunit.yml:245`).

### 2.4 Ids the merge computes again (RUN, READ)

A data file holds each scenario's `stableId`. `kronikol query`, the gate and the ledger take it from there (`ReportScanner.cs:1027`). The
merge's reader skips it (`MergeableReportReader.cs:152`) and computes one from the feature, the name and the example values
(`ScenarioStableId.cs:74`). That gives another id when the file cannot hold all of those: a compressed report leaves out a null, and two
features of one display name become one feature. The value itself is not lost to a reader, since an empty cell is drawn for a null and for a
missing value alike (`ReportGenerator.cs:4071`).

It happens between suites too. Two suites that each have an `Orders / Place order` give a merged report in which both scenarios have **one**
id, and it is neither of theirs (`suites`). And it happens between versions. The data file has grown keys so that a merge can compute an id
it already holds: `keyedByOutline` (5.4.3), `stableIdName` (5.9.1), `stableIdOutlineId` and `stableIdExampleValues` (5.16.5). A tool older
than such a key gets another id, "as other mixed-version merges already may" (`CHANGELOG.md`, 5.4.3).

### 2.5 The order of the shards (RUN)

An OS matrix runs one suite on two legs, and one scenario always fails on one of them. The merged report's verdicts depend on which leg's
folder is given or sorts first: `2 broke, 1 fixed, 2 flaky` or `1 broke, 2 flaky, 1 still failing`, where `1 broke, 1 always failing` is
right (`matrix-hosts`). The plan for #246 found the same in `history record`, and gives the fold an order of its own.

### 2.6 Found on the way

- **`record` counts one fragment found in two folders as two shards (RUN).** An artifact downloaded twice gives a line of 6 scenarios from 3
  shards for a run of 4 from 2, and the next run reads `2 absent`. A merge counts it once.
- **The merged component diagram counts some calls twice (RUN).** With yesterday's merged file left in the folder, and one of its scenarios
  different today, it says `6 calls across 6 tests` over a file that holds 4 calls of 4 scenarios. What the merge drops as a copy takes its
  calls along, and not what they had added to the counts (READ, `MergeableReportMerger.cs:371-383`).
- **Two test projects, or two target frameworks, that write into one reports folder (RUN).** The later one's report replaces the earlier
  one's, and the merge has the later one's alone, silently. `record` takes the second framework for a retry of the first.
- **What a rotation keeps is not every process (RUN, READ).** `KeepRuns` prunes, `KRONIKOL_KEEP_RUNS=off` keeps none, and where two reports
  share a folder the rotation leaves alone what the last `Run.json` does not list (`RunRotation.cs:211`). So a merge that read `runs/` and
  nothing else would still lose failures.
- **`merge --history` and `query failures` cannot name the calls that changed (READ).** They hand the analysis no list of calls
  (`MergeCommand.cs:261`, `QueryCommand.History.cs:481`), so the evidence says that the calls changed and not which.

### 2.7 What carrying the line costs (RUN)

On four of BreakfastProvider's reports, of 187 to 214 scenarios, the line without its roster and its raw calls adds 15 to 39 KB: 0.6 to 0.8%
of the JSON, and 1.8 to 2.1% of the compressed file (`results/size.txt`).

## 3. Root cause (READ)

A run knows everything #231 asks for by the time it writes its data file. It has built its line, given each scenario its id and resolved its
options (`HistoryRunContext.cs:139-197`). What it then leaves behind is a report that holds the scenarios and the calls, a fragment beside
it that holds the line, and nothing that holds the options. Each reader starts from the files it has and works out the rest:

| Reader | The run's line | What it reads the past under | The processes before the last |
|---|---|---|---|
| The run itself | made from its calls | the options | amended in a ledger it writes itself |
| `history record` | the fragment | (the two about partial runs, since 5.28.2) | laid over each other, since 3.27.0 |
| `history gate` | the fragment beside, else worked out | flags, else the defaults | not read |
| `query history` | the fragment beside, else the ledger's, else worked out | flags, else the defaults | not read |
| `query failures` | the same | the defaults, and never the pull request's target | not read |
| `merge --history` | always worked out, from the merged calls | the defaults | not read |

The last column has a history. The merge skips `runs/` on purpose since 3.27.0: swept in as a shard, a kept run put an old failure beside
its own green re-run (`EVIDENCE_SURVIVES_A_RERUN_PLAN.md`, F6). The same plan saw that `record` must not skip the ones that are earlier
processes of the same run, and gave it the fold that lays them over each other (F15). The merge was left with the half that leaves out.

Each other difference was fixed where somebody met it. 5.19.0 gave the merge the consumer's templates, 5.27.14 the methods as they were
written, and 5.28.2 the partial flag, the rows that look alike and a path's last space. Every one of those repaired a field of a second
derivation that need not exist. The next option or the next rule would open the next gap.

## 4. Options

| | Option | For | Against |
|---|---|---|---|
| (a) | The issue's: the options in `History.run.json`, read beside each report, with `runs/` | No change to the data file | Nothing to read under the wiki's recipe. A merged report has no fragment, so the gate over it stays blind. Reads the attempts' history and still leaves their scenarios out of the report. Does nothing for the two rows that are about ids |
| (b) | The settings alone, in the data file | Small. Fixes six rows | The merge goes on working the line out, so the shard order, the rule upgrade and the gate over a merged report stay, and so does the next field |
| (c) | Flags on `merge`, as the gate has them | Small | The host has said it once in code already. One set of flags for shards that can differ. Whoever does not know of the fault does not pass them |
| (d) | A fragment written beside the merged report | The gate over a merged report has its line | `record` would count it as one more shard, and under the recipe the merge has nothing to make it from |
| (e) | The whole fragment in the data file | Nothing to design | It says the report again: its roster is the file's scenarios and its raw calls are the file's calls. For one real shard that is 31 MB (#246) |
| (f) | The later process writes the whole run's report itself | Every reader finds one run | Only a mergeable report can be put together again, and every retry would read the last report at the end of a test run. The folder keeps both already. Putting a run together is what the merge is for |
| (g) | The merge puts back the kept reports it is given, and says what it was not given (this plan's first design) | Smaller | Under the wiki's recipe, after a pruned process, or with runs not kept, a merge of a failing run is still green with a warning, and "a failure that is only mentioned is still a green report" (§12, Q1) |
| **(h)** | **Each process writes down the ones before it and what they failed, the merge puts a run's processes together from that and from the kept reports (R1), and the data file carries the line, without what the file already holds, and the settings (R2)** | One derivation, made by the run. It works under the recipe, for a merged report, and for a merge of merges | Two releases, and two keys in the data file |

## 5. R1, a patch: the merged report is the run

### 5.1 A process writes down the ones before it

Every process writes into its `Run.json` every scenario it ran, by id, with its result, and what it failed. When the next process of the run
starts to write its files, that `Run.json` is still on top of the folder. It reads it before the rotation moves it
(`ReportGenerator.cs:428`) and writes down every process of its run that wrote there before it: all of them in its own `Run.json` and in its
fragment, and those that wrote the same report in its mergeable data file too, before `features`:

```jsonc
"earlierProcesses": [ {
  "process": 1, "id": "5f3a9c1e", "directory": "runs/gh_1007_1", "at": "2026-12-01T16:00:00Z", "scenarios": 2, "failed": 1, "resultsHash": "5d1c09ae", "timesHash": "76d2ce98", "passedAlone": 1,
  "failures": [ { "stableId": "868096f7904d820a", "testId": "1b4f0e98", "feature": "Feature B", "name": "b one", "error": "boom" } ] } ]
```

- **The list is handed on** from one `Run.json` to the next, so nothing in it depends on what a rotation kept. A process that `KeepRuns`
  pruned, that `KRONIKOL_KEEP_RUNS=off` never kept, or whose files a rotation leaves in place because another report's `Run.json` is on top
  (`RunRotation.cs:211`), is there with what it failed. `directory` is left out for those. An entry also gives its folder up when the folder
  is gone, or when a later process has been given its name.
- **`process` numbers them in the order they ran,** and no clock is asked for that order: one that is set back between two processes, or
  two that end in one second, put the first one's result over the second's.
- **Each process marks what it ran again:** `ranAgainBy`, its number, on a failure it gave a verdict to. The scenarios that no process has
  run again are handed on in `Run.json` with their results, and the counts of those it alone passed or skipped are `passedAlone` and
  `skippedAlone`. A process works out what it ran again by the step a reader lays the processes over each other with
  (`RunProcesses.Over`), so the two agree. A mark speaks only for a process that is not there: where that one is, its own rows say it.
- **What tells one process from another** where a merge is given several folders of one run is an `id` that each process gives itself, eight digits by
  chance, in its `Run.json` (`processId`), in its fragment, and in every list that names it. A process's own data file does not say it, as a first
  process's keeps its bytes: a reader has it from the `Run.json` beside that, and a file of an older Kronikol says none. There it is the run, the second it
  ended in, the suite, the host, how many tests it ran, `resultsHash`: which tests those were and which of them failed, and `timesHash`: how long each
  took. None of these is enough. The shards of a matrix end together, and one shard's failure was lost where another's process ended with it (§15);
  two legs that fail one test alike are two; and two whose tests all fail at once, by a fixture that throws, agree on everything. So without an id two
  folders' processes that look alike are one only where one folder knows the other's last process: one job's folder at two points of its run.
- **A process that writes its run as two reports,** a full one and a short one, is one process with two names (`alsoReports`), and comes before the next
  one of either name.
- **`report`, `suite` and `host`** are written where they differ from the file's own. The host is the runtime's major and minor version and
  the system (`net10.0 linux`). Each `Run.json` holds its own report's name and host, which the next process needs.
- **Every failure is in it.** Which of them a later process runs again nobody knows yet, so a list of the first hundred was a list of the
  wrong ones as soon as those ran again. An error is cut to 200 characters, and only the first 1,000 have theirs. A thousand failures take a
  third of a megabyte.
- **A day is the limit for an id that a host made.** A host that builds `HistoryRunId` from a CI variable gives every run on a developer's machine one id,
  and without a limit the list would grow with each of them and hold failures of weeks ago. An id a CI provider gave is one run's for good, however long a
  step of it took or waited, and has none: with one, a job whose second step ended 25 hours after its first lost that one's failure, in its ledger line too.
- **A test that never ended,** on a host that has such reported as failed, is a failure to whoever has the report, and a result nobody knows to the ledger.
  The list has it among the failures, as `neverEnded`.
- **A process that was killed while it wrote** is known by what it left, its fragment or its report. What it would have handed on is worked out by the step a
  finished one takes (`RanProcess.After`), so that the next one counts from the same.
- **A run of one process writes no key** and its data file keeps its bytes.

### 5.2 The merge puts them back

`MergeFiles` (`MergeableReportRenderer.cs:278`) hands each report it has read to a new internal step, `EarlierAttempts.Read`.

- **Where an earlier process's report is beneath the one on top,** it is read and put back whole: steps, calls, diagrams and attachments.
- **Where it is not,** what it failed is put back from the list: a failed row with its name, its feature and its error, and a line that says
  where its steps are. So a merge that is given the report alone, which is what the wiki's recipe uploads, is red where the run was red,
  with nobody's workflow changed. A failure that a later process ran again counts as a try of the row that one left, so a recovered test
  reads `flaky` there as well. A row like this has no fingerprint and takes part in no behaviour verdict. The merged data file marks it
  (`callsUnknown`), so a further merge knows, and `Failures.md` says where its steps are. The marks of the list hold for a report that is
  read whole as well: a failure that a missing process ran again does not come back.
- **One report given twice is one,** in two folders or as a folder and its data file, whatever was put back beneath either copy.
- **Each scenario once, with the last verdict it was given.** A skip is no verdict: a second step whose tests skip themselves for want of an
  environment does not take the place of the first one's failure, or of its pass (§5.4).
- **With its tries, in the order the run first ran them.** `Scenario.Attempt` is the number of tries over all the processes, so the report
  draws its `retry` badge, and CTRF and `query scenarios` say it.
- **Put together as reports are,** so ids that two processes both minted are told apart, but without the checks for shards that hold the
  same rows, which would drop one of two rows that look alike, or say of them that they ran in more than one shard.
- **Another suite's process, or one on another host, is another leg and no retry.** Its report is merged as one of its own, as if it had
  been given by name. Laid over each other, a test that fails on .NET 8 alone would read as a pass on its second try. Two suites in one
  merge have no history yet (#152), and that is the price of showing both.
- **A warning, on stderr and in the diagnostics, says what is missing,** and only when something is: what an earlier process alone ran and
  did not fail, or a report that could not be read. It says how many scenarios that is, and that a process before it may have passed them as well where one
  that is here can have: a number does not say which they were. The exit code stays 0. Where a folder holds kept runs and no report on top, as a process
  that died while it wrote leaves it, the newest kept one is read in its place **if it is of the run being merged**: its run id is that of
  another report given, or of the CI run the merge is a step of. The warning says so. As first written this took any kept run where nothing
  else was given. On a runner that keeps its workspace that is the last build's report, and a merge whose shards had all crashed would have
  shown yesterday's green results as today's.
- **Two reports can share a folder,** and one's being there does not say that the other's last process finished: the newest kept one of each
  name that is missing is read in its place, under the same condition.
- **A merged file that is known to lack scenarios says so** (`partial`, at its root, and in `suites` of each suite it is true of), so that a gate over it, a
  merge of it, an import or a `query diff` does not read them as taken out of the suite. Of that suite: one project's missing process says nothing of
  another project in the merge. Such a merge writes no Specifications, which are of the whole suite (#153's, 5.43.0).
- **What the processes of a run were told differently** is at its default, as it is between two reports, and is said as that is. How many tests the suite has any of
  them may say, one of which nothing is left included.
- **A merge written over a job's own report** has what is kept beneath it, and is no process after those: where the folder's `Run.json` lists a report and
  another stands under its name, nothing beneath it is read, by a merge or by an import.
- **A process is counted once.** An entry whose own report the merge was given elsewhere is left out, and rows from
  a list are not taken for copies of one another.
- **A report that a step moved to a folder of its own** is not missing where the merge is given that folder, by what the report says of itself and not by its name.
- **A report by an older library names no process.** There the folder's `Run.json` does, where it is that report's and has none of the new
  members: the runs under `runs/` with its run id and report name.
- **A kept report given by name beside the one on top of it** is that run's earlier process and is read once. Given by itself it is a report
  of its own, as now.
- **Runs with another id and rotations that did not finish** (`runs/.incoming-*`) are left alone, as `record` leaves them.

A consumer who uploads the whole reports folder, or lets Kronikol publish it (`PublishCiArtifacts`), hands the merge everything already: the
kept runs go with it (READ, `CiArtifactPublisher.cs:38`). For the others the recipe gets three paths beside the data file:
`**/Reports/Run.json`, `**/Reports/runs/*/Run.json` and `**/Reports/runs/*/TestRunReport.krkl`. With them the rows have their steps, and
what passed is there too.

A merge reads a shard's processes newest first and lets go of the steps and calls of what a later one ran again before it reads the next, so a
job that ran its suite twenty times costs it little more than one of its reports. If memory runs out, the message names the shard, as it
has since 5.35.1.

### 5.3 Ids are carried

`ReadScenario` keeps the `stableId` the file holds (`Scenario.WrittenStableId`, internal), and `ScenarioStableId.For` returns it before
computing one. The merged report's ids are then the ones its reports hold, as `kronikol query`, the ledger and a link to a scenario already
know them. A scenario from a file without one, or built in code, is computed as now.

That holds for reports of different suites as well (Q2). The merged file still names no suite. The diagnostic at
`MergeableReportMerger.cs:612`, which says that no id will match the shards', says instead that each scenario keeps its own.

### 5.4 One fold of a run's processes

`HistoryFold.Attempts` is the one place that lays a run's processes over each other. `record` uses it, and a run that amends its own line
does (`HistoryLedgerWriter.cs:154`). It reads the list as the merge does, from the fragment, so a process that was not kept counts in the
ledger too, and a process of another suite or host is a run or a leg of its own there as well. That needs #246's `host` in the fragment, so
R1 goes after #246's R1. The three rules are new:

- **A verdict is replaced only by a verdict:** a pass, a failure, or a pass with a bypassed step. Today the later process's result wins
  whatever it is, so a failure and then a skip is recorded as a skip.
- **A try counts where the one before it failed.** A pass that is run again is a pass, not a pass on retry. So `record` writes `2-` for
  §2.2's run.
- **A run that amends its own line has a harder question:** the line says what each scenario came to, and not which process ran it. The
  processes before it in its folder say what they ran, so the rows of the line that are theirs, on its report, suite and host, are its
  earlier tries. Every other row is another leg's or another folder's, and this process stands beside it as a shard does. A line of two days
  before under the same id is another run's, and gives way. Whether the line is partial is judged again over both.
- **`history import` makes the same line of the reports,** from what a report writes down of the processes before it too. What another suite's
  process failed is a line of that suite, and a report that is kept beneath another suite's is read with what that one knows of it. A process that was killed
  after its fragment and before its report is imported from the fragment.
- **Rows that share an id are paired by the id the framework gave each test,** which the data file and the list hold and the fragment gains.
  Where that does not settle which row ran again, the failure stays: the k-th is the k-th where as many were given a verdict again, and else like goes to like.
  Pairing by place loses a recovery today, and pairing with the failed row first, as the prototype does, can hide a failure: a second step that runs only the
  row that had passed.

A ledger keeps the lines it has: a false `2` leaves the window as runs are added.

### 5.5 Two small ones

- **`record` counts a folder it finds twice once.** Two folders whose fragment on top is the same, byte for byte, are one. Of the two the
  one that kept more is read, and of two that kept as much the first in path order, which is the one a merge reads. A fragment on top is
  never dropped for one under `runs/`: a job that found another job's folder on its runner holds that job's fragment as well, and there it
  is the other job's only one.
- **What leaves with a scenario.** `Without`, the one place that takes a scenario out of a report, for a copy as for a row that ran again,
  also takes its calls off the component diagram's counts. The counts are the run's own, made under a participant filter that no file
  records (`MergeableReportMerger.cs:526-534`), so they are reduced and never made again. The internal-flow map stays whole, as now: one
  segment can name another that holds its flow (`InternalFlowHtmlGenerator.cs:243-247`).

## 6. R2, a minor: a report carries its run's line and settings

It is built on #230's release, which gives every report its `runIds` and every reader one rule for finding a run's own lines, and on #246's
R1, which gives the fold its order.

### 6.1 One key, and the settings in it

A root key in a JSON data file, before `features`, so that a reader that wants it alone stops there:

```jsonc
"historyRuns": [ {
  "suite": "Orders.Tests",
  "settings": { "countRuns": 1, "minRuns": 3, "stream": "main" },
  "run": { }, "shapes": { }, "bridgeShapes": [ ], "host": "net10.0 linux x64"      // §6.2, in a mergeable file only
} ]
```

**One entry a suite.** A run has one suite and writes one entry. A merge of several suites writes one for each, with the settings each
project set. This plan reads the entry of a report that has one suite; #152's plan, which gives each feature its suite, reads the others. A
list from the start saves it a second change of the format. A file that is not mergeable has an entry only when there are settings to write.

The settings:

- **Only what a reader would not take on its own:** each option that is not at its default (`window`, `minRuns`, `flakyRate`, `slowerBy`,
  `slowerMinMs`, `alternatingRuns`, `countRuns`, `degradedBy`, `partialThreshold`, `reordered`), and `partialRun` where the host said. A run
  that sets nothing writes no key and keeps its bytes.
- **`stream` is the answer, not the option.** It is written where the host named a branch or a pull request's target decided it, resolved as
  the run resolved it (`HistoryRunContext.cs:139-140`), so a pull request's report reads against `main` anywhere. `compareStream` is written
  with it.
- **A flag wins.** The gate, the merge and `query history` print one line that says what they took from the report: `settings:
  HistoryCountRuns 1, HistoryMinRuns 3, from the report`.
- **Not in the XML and YAML files,** which nothing reads back.

`HistoryDurations`, `HistoryShapes` and `HistoryErrorKeys` need no member: switched off, they show as what the line lacks. `HistoryRunId` is
#230's, and `HistoryShapeTemplates` has been in the data file since 5.19.0.

### 6.2 The run's line

In mergeable files only. The entry holds the fragment's members but two: not `roster`, which is the suite's own scenarios in the file's
order, and not `rawCalls`, which are their calls in the file. That leaves `run`, `shapes`, `bridgeShapes`, `partialThreshold` and #246's
`host`; and in a merged file `slots`, where the holders of an id are numbered otherwise than its rows stand.

- **It is read only when it is the file's:** the hash of its roster is that of the file's scenarios, and its results are the file's,
  compared as #230 compares a fragment's (its §5.6). A script that takes a scenario out of the JSON, or edits a result, leaves a line nobody
  uses. The wiki's tagging recipe edits tags, which changes neither.
- **The schema names it and leaves its members undescribed,** as it does `internalFlowSegments`. The compressed file leaves out empty
  members the schema describes and does not require (`ReportJsonPruner`), and in a bridge an empty entry means "the same under that rule".
- **It stays beside `runIds`.** Every data file has those, and a merged report lists every run it holds, where a line has one id.

### 6.3 The merge

1. Each scenario is numbered with its report and its place there, before the merge renames, drops or reorders anything
   (`Scenario.MergedFrom`, internal).
2. When the rows are settled, each report's line gives the positions that were kept. A run's processes are laid over each other first
   (§5.4), one known only by its failures as a line without fingerprints. The lines are then given one run id, the newest of #230's
   `runIds`, and folded as `record` folds its shards, in #246's order: by place, then host, then what each recorded.
3. The folded line is put in the order of the merged report's rows (#246's `HistoryFoldedRun.Positions`), each keeping the slot the fold
   gave it.
4. The merged file carries that line and the settings, so the gate over it has behaviour verdicts, and a merge can be merged again.

**A report's folder is its place only where its fragment lies beside it,** since `record` was then given the same folders. A report uploaded
by itself says nothing of where its fragment went, and its host decides, as it does in `record` over the history action's artifacts, whose
names are alike for every leg. With the folder as the place there, a merge disagreed with the ledger on every run: `1 broke, 1 fixed` over
eight runs that were all the same (RUN, `two-layouts-nothing-new`).

So where reports and fragments lie together, the line a merge reads is the line `record` writes. That is the property the tests hold (T39).
Where they travel apart, the two agree as long as the shards hold different scenarios, or their legs ran on different hosts.

- **A report without a line** (an older library's, or a run with history off): the merged line is worked out from the calls as it is now,
  bridged to the kept rules, and the merge says how many reports carried none.
- **Settings the reports of one suite do not agree on** are read at the default, and named. A report that carries no line cannot say, and
  does not count as disagreeing: `the reports do not record the same HistoryCountRuns, so the default is used`.
- **The consumer's earlier templates.** Only the ledger knows what they were. Where the window holds a run made under others, the line is
  bridged from the merged calls, which the report has.
- **The analysis is given the calls,** so the evidence names the ones that changed.

### 6.4 The other readers

`ReportHistory.TryBuild` (`QueryCommand.History.cs:540`) is where the gate, both query verbs and the import get a report's line. It takes
the first of: the fragment beside the report, when #230's check says it is the report's; the line the file carries; the ledger's line, by
#230's rule; the one it works out. With a line the file carries it hands on the file's own calls as well, read only when the window holds a
run made under other templates.

**Over a reports folder it reads what `history record` makes of that folder:**

- **The run's earlier processes that wrote this report,** as the report names them (§5.1), else its `Run.json`, are laid beneath it by the
  same fold. Each one's line is its fragment's, else the one its data file carries, else what it failed. So it works over a folder with no
  fragments in it, and over the data file alone.
- **A process on another host is another leg,** and is folded beside the report as a shard is, so the gate judges both.
- **The report's own scenarios come first,** in its order. The others follow, named by `sid:` as a run read from the ledger names them, and
  a line says that they are there and not in this report.
- **The calls before any rule** are folded too. `HistoryFold.Attempts` drops them today, which costs a run read under other templates its
  behaviour verdicts.
- **The import asks for the report's own line,** without its folder, because #230's import lays the processes over each other itself.

| Reader | What changes |
|---|---|
| `history gate` | The run's settings, where no flag is given. Over a folder, the whole run: a new failure in step 1 trips it, and a pass that took a second process is `flaky`. Over a merged report, behaviour verdicts |
| `query history` | The same |
| `query failures` | The run's settings and the pull request's target, which it never asked for; it names the calls that changed |
| `history import` | A mergeable report copied on its own keeps its fingerprints |

### 6.5 Rows that share an id

A merged report's rows stand in the order its reports were given, and their slots are the ledger's. `HistoryHtml.Entry`
(`HistoryHtml.cs:32`) looks for the k-th row of an id at slot k. It takes the k-th entry of that id instead, whatever its slot is.

## 7. What stays as it is

**Where a run cannot be told from its files.** The wiki's new section says how to avoid each (§11):

- **Two configurations of one suite** (a feature flag on, then off), run one after the other into one folder, look like a retry: same run,
  suite, folder and host. So a failure that only the first one has is shown as a pass on the second try. A reports folder or a `SuiteName`
  for each keeps them apart.
- **Two different tests with one id,** one in each step, look like one test run twice (`two-tests-one-id`), under a framework that gives a
  test a new id in each process (xUnit v2, TUnit). Where another test of the run is met again under its id, the ids are known to hold, and the
  two are told apart.
- **Another job's folder left on a runner** that keeps its workspace looks like an earlier process of the job that finds it, so a test that
  failed there reads as retried here. The other job's own report still has its failure (`reused-workspace`).
- **A job that uploads its folder after each step** gives the merge its first process twice, once by itself and once beneath the second, and
  a test it ran again has two rows.
- **A test whose name changes from process to process** (a new Guid or the time in it) has another id each time, so its retry is not known
  for one, and the failure stands: red where the merge is green today.
- **Two report names in one folder** share one `History.run.json`. `record` has the last writer's scenarios, and of the other report what
  the list says failed. The merge has both.
- **Two matrix legs of one suite and one host that ran the same tests, failed the same ones and ended in one second** are one process where nothing says the
  id of one of them, its data file alone say, and the times do not tell them apart either. What failed is still red, once and not twice.
- **Files of an older Kronikol** say no id and name no process. Two of its jobs whose steps look alike twice, in the same seconds, are one where one ran a step
  more; and a process of it that ran between two others hands nothing on of the ones before it.
- **A test whose framework id moved while other tests kept theirs** is two tests to every reader, so its failure stays red after a retry that passed: an
  xUnit v3 theory that is not listed beforehand numbers its rows, and data in another order moves them. One other test that keeps its id is enough to know
  that ids hold, and then another id is another test. The other way round a failure would be laid under another test's pass.
- **Rows that look alike, under a framework that mints its ids anew, of which one was skipped the second time.** Nothing says which, so a failure stays.
- **A step's report given in a folder of its own** counts as a shard, though a later one names it: two legs of a matrix on one machine that keeps its
  workspace leave just that. Beside the one that names it, in the reports folder that one wrote into, it is that one's earlier process; in a folder that reports
  were collected in it can be another job's.
- **A process that was killed between its report and its fragment** is in the merge and in an import, and `record`, which reads fragments, has nothing of it.
- **What the last process of a report had failed when it was killed** is in the merge's warning, by name, and not among its rows: no report says it. `record` and an import have it from the
  process's fragment. A later process of that report writes it down, and then it is a row.
- **What a merged file says it lacks it goes on lacking,** though the report it lacked is merged with it later: its rows come right, and the file stays `partial`. Merge the reports
  again, and not the merge.
- **A capture ingested again and again as it grows,** on CI, is a try more each time: each ingest is a process of the run that ran the tests before it again.
- **Two processes that write into one folder at the same moment** can each move the other's files, and one of them may leave nothing.
- **An import of a merged file beside one of its own shards** counts a small shard's tests twice, where too little tells the two apart.
- **A merged file given with the data file alone of one of its own shards** has what an earlier process of that one failed twice, once with its steps: the file does not say whose rows it holds.
- **A merge of merges whose legs hold the same scenarios** orders the legs of the first merge before the others (`re-merge-legs`). Merged at
  once, they are right.

**What this plan leaves alone:**

- **Both attempts of a re-run job given to one merge** are both kept, and the extra row reads `new` (`rerun`). The download action takes the
  newest artifact of a name, so it takes names that hold the attempt to get there.
- **The later process's own report, page and console** are about what that process ran, and `query failures` over the folder lists that
  report's failures. `Failures.md` already says that an earlier attempt failed, and where its report is. The plan that kept the runs left
  this open (`EVIDENCE_SURVIVES_A_RERUN_PLAN.md` 6.3), and nothing here needs it.
- **A run read from the ledger alone,** with `--run` or with no report, is read under flags and defaults. A line holds no settings.
- **Off CI two processes are two runs,** unless the host gives them one `HistoryRunId`.
- **One leg's own report where two legs share a suite name** reads both legs' positions as its past. #246 found it and asks for an issue of
  its own (its Q9).

## 8. The prototype

`prototype/r1-alone.diff` and `prototype/r1-and-r2.diff` in the harness, both on `16559d9f`, never in `src/`.

An independent review tried 25 sequences on the first design and broke it. Its eleven findings were all real, and two of them made R1 worse
than 5.35.2: a rule for copies that made `record` lose a failing leg, and popups that lost their flow. What follows is the second design's.
A second review then ran 28 more, from random sequences to a folder of three agents, and found twelve things, all of them written into §5 to
§7 and none of them in the prototype.

| Measured (RUN) | Result |
|---|---|
| The issue's 61 cases | 36 agree on every field on 5.35.2, 38 with R1, 56 with both (§2.1) |
| 28 more cases of this plan's | All that were wrong read right but one: two steps, two features, two report names, two target frameworks, two suites in one folder, three processes, a retry of all, of the failed, and of one of two rows alike, a runner's own retries in the second process, reports given by name, a copied artifact, a pull request read elsewhere, a matrix by host and by name, a merge of a merge, settings that disagree, one shard with history off. The one is `matrix`: two legs whose artifact names change places from run to run, in a form that is not the action's. #246's rule goes by the name first, and no order is right there |
| The review's 25 | Each reads right, or is a limit of §7: the skip after a failure, the pruned process, runs not kept, the crash after a rotation, the retry behind another report's name, the other job's folder, the gate over the recipe's artifact, over two names, over two hosts, and after a change of templates |
| §6.3's claim, over 90 random layouts of one run (shards, legs, up to three processes a folder, copies, rows that share an id) | The line the merged report carries is the line `record` writes, holder by holder, in all 90, and its rows are the line's. With the fold broken on purpose, 4 of 12 fail |
| A shape rule upgrade, three runs by 5.34.2 and one by the prototype | The merge says `1 behaviour changed`, as the run does. 5.35.2 says nothing |
| What a data file gains (`keys`) | R1: nothing in a first process's file, `earlierProcesses` in a later one's. R2, as two keys: the line in a mergeable file, and the settings in any only where an option is set. Each stands before `features` |
| Files and tools of different versions | 5.35.2's tool reads the prototype's reports as it reads its own. The prototype's tool reads 5.35.2's, says that they carry no line, and works it out |
| The repository's own suite on R1 | 12,749 of the core suite's 12,753 facts. 23 fail and 63 skip for what the copy they ran in lacks (documentation files, search vectors, test projects, a git checkout), none of them about merges or history, and the same 23 fail there on 5.35.2's own DLLs. The other four, of the history action's record step, ran out of time on a crowded machine |
| The same on R1 and R2 | On the first design all 12,753: the same 23, and three on purpose (two in `HistoryBridgeTests` and `HistoryLedgerTests` that pin the shard order #246 changes, and `SkillDriftTests`, which wants the new `!` lines in the skill). On the second, 9,818 had run when this was written, history, merges and most of the tool among them: nothing new but `ListCapSourceTests`, which reads a `Take(2)` of the prototype's as a list limit |

**Where it falls short of this design:** it has no tests and no documentation. Of §5 it lacks what the second review changed: the ids, `at`,
`notRunAgain` and the limits of the list, which it takes from `Failures.jsonl`; the list in the fragment, and `record` reading it; rows
paired by the framework's id; the bypassed pass; the marks on whole reports; the kept run read where nothing is on top; and `callsUnknown`.
It writes §6.1's key as two, and folds the lines of two suites into one. It is built on 5.35.2 without #230, so a merge goes by the first
report's id, and it holds a copy of #246's order. It checks a carried line by its roster and not by its results, and reads the file's calls
whether the window needs them or not. `query history --json` has no `settings` member, and the version its messages name is made up.

## 9. Releases

| | Steps | Bump |
|---|---|---|
| **R1** | S1 the fold of a run's processes, and copies in `record` (§5.4, §5.5). S2 ids carried (§5.3). S3 the list a process writes (§5.1). S4 the merge (§5.2). S5 the records of §11 | Patch |
| **R2** | S1 the settings, written and read by the gate and the query verbs. S2 the line, the merge, the merged file. S3 the folder. S4 the records of §11 | Minor |

**R1 is a patch:** nothing in it is there to call. Its members are internal, and `earlierProcesses` in the data file and three members in
`Run.json` are what the fix needs, as `notATest` was in 5.2.6, `keyedByOutline` in 5.4.3 and `stableIdName` in 5.9.1.

**R2 is a minor.** It is a fix as well, but a report says something a reader could not get before, the gate and the queries follow it, and
`query history --json` gains a `settings` member. 5.19.0 counted the `shapeTemplates` block among its new public surface, and 5.26.0 a new
`--json` member.

R1 goes after #246's R1, which puts the host into the fragment, and R2 after that and #230's release. Both are being built (§14).

**What the changelogs call out:**

- **R1.** A merged report gains what an earlier process of its run ran, or at least what it failed, so a merge that read green can read red.
  A gate over a merged report sees a retry in a second process, so with `--fail-on flaky` it can start to fail. In the ledger, a suite run
  twice no longer reads `flaky` for what passed both times, and a skip no longer takes the place of a pass or a failure. A test whose name
  changes from process to process stays red after its retry (§7). Two suites that share a reports folder are both in the merge. It then has
  no history, and the gate over it takes every failure for a new one, as it does over any merge of two suites today (#152). A merged report
  of several suites changes its ids once: compared with a merged baseline from before, every scenario reads as new, once.
- **R2.** The gate can give another answer than before: under options the suite had set in code all along, over what an earlier process ran,
  with `--fail-on flaky` over a test that a second process passed, and over merged reports, where behaviour verdicts were off.

## 10. Tests (red first, on 5.35.2)

Those marked * pass today and must go on passing. Each drives `MergeCommand.Run`, `HistoryCommand.Run` and `QueryCommand.Run` with the
environment passed in, as `MergedRunHistoryTests` and `ShardPartialTests` do, in the `DiagramsFetcher` collection.

### 10.1 R1

| # | Fact | Holds |
|---|---|---|
| T1 | A job of two steps merges with both steps' scenarios, and the first step's failure is the merged run's | §2.2 |
| T2 | The same where the steps run different features, and where the first's sort after the second's: the rows stand in the order the run first ran them | §5.2 |
| T3 | *Two steps that name their reports differently are two reports, as now. With a retry of one of them, before or after the other ran, what it failed goes beneath that one alone | §5.1, §5.2 |
| T4 | Two target frameworks in one folder, and two suites in one: every leg's rows, the failure among them, and no try counted | §5.2 |
| T5 | A retry of the failed test alone; of the whole suite; three processes; a runner's own second try in the last one. The tries are 2, 2, 3 and 3, and a pass run again has none | §5.4 |
| T6 | A failure and then a skip is a failure, a pass and then a skip a pass, and a skip and then either is that one, with one try. A pass on a second try, run again and passed, is still two | §5.4 |
| T7 | Two rows of one id, the second failing: a second process that runs the failed one alone recovers it, one that runs the other alone leaves the failure, and one whose ids do not say leaves it too | §5.4 |
| T8 | The three facts above through the merge, through `record`, and through a run that amends its own ledger line: one answer | §5.4 |
| T9 | A row takes its steps, calls, diagrams and attachments from the process that gave its verdict, and none from another; runtime ids both processes minted stay apart; two rows that look alike are both kept, and nothing says that they ran in two shards | §5.2 |
| T10 | The component diagram counts each scenario's row once; so does a merge of which a part was supplied already. A popup whose flow a dropped row's segment holds still opens (Playwright) | §2.6, §5.5 |
| T11 | The report alone, as the recipe uploads it: the failure is a row in the HTML, the data file, `Failures.md` and CTRF, and fails the gate; one that a later process passed counts as a try; neither reads a behaviour verdict | §5.2 |
| T12 | The list survives a process that `KeepRuns` pruned, `KRONIKOL_KEEP_RUNS=off`, another report's `Run.json` on top, a process that died after its rotation, `GenerateFailuresDigest` off, and history off | §5.1 |
| T13 | A kept folder's name that a later process was given leads to that one's report and to no other | §5.1 |
| T14 | Two runs with one `HistoryRunId`, two days apart, are two runs: the second names no earlier process | §5.1 |
| T15 | *A first process's data file keeps its bytes. A second report written by one process (LightBDD) is no second process | §5.1 |
| T16 | The merge warns, and exits 0, when something is missing: passes of a process it was not given, a kept report it cannot read, `runs/` with no report on top. It says nothing after a retry of everything, with `Run.json` and `runs/` there, or for a kept report given by itself | §5.2 |
| T17 | *Another run's report under `runs/`, a rotation that did not finish and a `baseline/` stay out of the merge | §5.2 |
| T18 | A kept report given by name beside the one on top is read once; *given alone, it is a report of its own | §5.2 |
| T19 | A report by an older library, which names no process, with its `Run.json` and `runs/`: put back all the same | §5.2 |
| T20 | The schema accepts the key and a file without it; `Run.json` with the new members reads in 5.35.2, and one without them here | §5.1 |
| T21 | A row with a null example value, and two features of one name, keep their ids in the merged HTML, data file and `Failures.md`, from a `.krkl` and from a `.json` | §5.3 |
| T22 | Reports of two suites with one scenario name: two ids, each its report's, and a diagnostic that says so | §5.3 |
| T23 | *A file with no `stableId`, and a report built in code, get the ids they get today | §5.3 |
| T24 | One artifact in two folders is one shard to `record`, which says so, and the folder that kept more is the one read. A fragment on top that is also under another folder's `runs/` stays; *two shards that differ in anything are two | §5.5 |
| T25 | A failure and then a pass with a bypassed step is that pass | §5.4 |
| T26 | Three processes of which the merge is given the first and the last: what the missing one passed does not come back as a failure | §5.2 |
| T27 | Two legs that fail one test alike, their reports alone given: two failed rows. A process whose own report was given as well is counted once | §5.2 |
| T28 | `record` over the fragments alone, as the action saves them: a process that was not kept, two hosts and two suites in one folder give the lines the merge reads | §5.4 |
| T29 | A process that dies after its rotation: the merge reads the newest kept run in its place, and says so | §5.2 |
| T30 | A merge of a merged file with a row put back from a list reads no behaviour verdict on it, and `Failures.md` says where its steps are | §5.2 |
| T31 | A thousand failures leave `Run.json` under 100 KB, with the number of the rest; a not-a-test row of each process stays | §5.1 |

**Mutations,** each to be caught: take kept runs of any id; of any report name; lay a process of another suite, or another host, beneath;
keep the first verdict and not the last; let a skip replace a verdict; count a pass as a try; pair rows by place alone; append what is put
back and not order it; drop a row and keep its calls or its counts; take a dropped row's segments out of the map; read the list after the
rotation; start it anew in each process; drop the day's limit; keep a folder that is gone; leave `ranAgain` out; give a row without calls
the fingerprint of no calls; warn always, or never; write the key always; compute the id first; count copies among kept fragments.

### 10.2 R2

| # | Fact | Holds |
|---|---|---|
| T32 | Each option of §6.1 set in code: the gate, `query history`, `query failures` and the merge read as the run did (a theory over the options) | §2.3 |
| T33 | *A run that sets nothing writes no settings, and its standard file no key | §6.1 |
| T34 | `stream`: a pull request, a named branch, and `HistoryBranch = ""` on a pull request; each read with no CI variables | §6.1 |
| T35 | A flag wins over the report, and the line that names the settings leaves that one out | §6.1 |
| T36 | The line is in mergeable files alone, before `features`; read back from a `.krkl` it is the fragment's line, empty bridge entries too | §6.2 |
| T37 | A file with a scenario taken out, one reordered, or one result edited: the line is not used. With a tag edited: it is | §6.2 |
| T38 | The issue's rows and its two more, each through `merge` and through the gate over the merged report | §2.1 |
| T39 | Where reports and fragments lie together, the line the merge reads is the line `record` writes (generated: shards, legs, processes, copies, look-alike rows), and a fold broken on purpose fails | §6.3 |
| T40 | Reports and fragments in artifacts of their own: legs on two hosts read as `record` wrote them | §6.3 |
| T41 | A merge of a merge and a shard reads as a merge of the three, for shards that hold different scenarios; the last merge's output left in the folder changes nothing | §6.3 |
| T42 | One report without a line: worked out as today, and said | §6.3 |
| T43 | Reports that disagree on a setting: the default, and its name | §6.3 |
| T44 | A window made under other templates than the run's, for a run of one process and of two: the merge, the gate on the folder and the gate on the merged report give the run's behaviour verdicts | §6.3, §6.4 |
| T45 | The gate over a folder: a new failure in an earlier process trips it, a pass on a second process is `flaky`, and the pass rate counts both; with fragments, with none, and over the data file alone | §6.4 |
| T46 | Two report names in a folder: the gate on each judges its own processes. Two hosts: it judges both legs | §6.4 |
| T47 | `query history` lists what only an earlier process ran, and `--sid` opens it | §6.4 |
| T48 | *Over a folder with no earlier process the gate and the query print what they print today | §6.4 |
| T49 | An import of a folder counts its tries once, and one of a mergeable report on its own keeps its fingerprints | §6.4 |
| T50 | The merge's evidence, and `query failures`', name the calls that changed | §2.6 |
| T51 | Two legs' rows in the merged History tab: each row has its own leg's verdict, whichever report was given first (Playwright, on the labs page and the report) | §6.5 |
| T52 | 5.35.2's published tool over this release's files, and this release's tool over 5.35.2's | §8 |
| T53 | A merge of two suites writes an entry for each, with its settings; a merged line goes by the newest id; no settings in XML or YAML; `query history --json` has them | §6.1, §6.3 |
| T54 | Out of memory over a kept report names it | §5.2 |

**Mutations:** write defaults; write the option and not the resolved stream; let the report win over a flag; skip the roster's hash, or the
results; describe the line in the schema, so the pruner thins it; append the key after `features`; fold in the order given; number slots by
row; take a report's folder as its place always, or never; take the first report's settings where they differ; stay silent about a report
without a line; read `runs/` of another id, name or host as a retry; take a kept process's line from its fragment alone; drop the calls
before any rule; put an earlier process's scenarios before the report's own; let the import read the folder; leave the calls out of the
analysis.

**Then, for each release:** the core suite whole, the end-to-end suite, the Release build of `release.slnf`, the harness and the review's
cases again on the release build, and a fresh review before the tag.

## 11. Records

- **Wiki, `Merging-Parallel-Reports`.** `stableId` across the merge (`:143-160`) says that ids are recomputed; they are carried. The recipe
  gets `Run.json` and `runs/`, on top of #230's correction (`3786d74`). A new section says what a merge does with a job that ran its tests
  more than once, and how to keep two configurations, two jobs on one runner and two suites apart (§7). Limitations (`:339-350`) loses the
  pull request's caveat, and #230 takes the one about ids.
- **Wiki, `Cross-Run-History`.** The branch rule (`:376-381`), a merge has a bridge now (`:468`), which readers follow the run's options
  (`:740-767`, `:802-829`), and "A retry is an attempt, not a shard" (`:833-866`): the merge, the gate and the query verbs read it too, what
  counts as a try, and what a skip does. `Generated-Reports`: the two keys, and `Run.json`'s members. `Report-Configuration`: that the
  history options travel with the report.
- **The history action's README:** `min-runs` and its neighbours are for reading otherwise than the suite does.
- **The skill, both copies:** the two new `!` lines. `SkillDriftTests` fails without them (RUN).
- **`CHANGELOG.md`,** with the version, why the part moved, and §9's call-outs. The plans' index, and a pointer in
  `EVIDENCE_SURVIVES_A_RERUN_PLAN.md` 6.3 and at F21 of `CALLS_AND_EVENTS_PLAN.md`.
- **Kronikol4J:** a line in its divergence ledger for each release. The port writes no history and no mergeable data, so it has nothing to
  carry.
- **#231** closed with what it did not say. #152 gets a comment: the ids are fixed, the suite is not.

## 12. Questions for the owner

| | Question | Recommended |
|---|---|---|
| **Q1** | Does a merged report gain what an earlier process of its run ran (a), or does the merge only say that something is missing (b)? | **(a).** `history record` has counted those scenarios since 3.27.0, and a failure that is only mentioned is still a green report. The cost is that a merge that reads green today can read red after the upgrade, with no change to anybody's workflow |
| **Q2** | Do merged reports of **different** suites keep each scenario's own id as well, or is that left to #152? | **Keep them.** Today two suites' scenarios of one name get one id, which is neither's. The cost is one diff: against a merged baseline from before the upgrade, everything reads as new, once |
| **Q3** | Do the gate and the query verbs read under what the suite set in code? | **Yes,** in R2 with the merge. A gate can change its answer on the upgrade. It prints which settings it took, and a flag overrides each of them |
| **Q4** | Over a reports folder, does the gate judge what an earlier process of the run ran as well? | **Yes.** A failure in step 1 then fails the gate. With `--fail-on flaky`, which is off by default, so does a test that needed a second process to pass: the wiki already calls that flaky, and `record` writes it so, but the gate has never seen it. A team that uses a retry extension and that flag together will notice |

**Decided here, unless you say otherwise:** R1 is a patch and R2 a minor; the line is in mergeable files alone; the settings are not in XML
and YAML; a merge that is missing something warns and exits 0; the later process's own page stays as it is.

## 13. Meanwhile

- **Steps that run different tests:** give each step a `ReportsFolderPath` of its own. Two folders are two shards, and the merge and
  `record` read both.
- **A retry in a second process:** read the ledger (`kronikol query history --run <id>`) or the folder's `Failures.md`, and not the merged
  report or the gate.
- **Options set in code:** give the gate the same values as flags (`--count-runs`, `--min-runs`, `--branch`).
- **A pull request's report read elsewhere:** `--branch main`; for a merge, set `GITHUB_BASE_REF`.
- **The recipe:** a job that copied it before 2026-12-27 uploads nothing. Upload `**/Reports/TestRunReport.krkl`.

## 14. The neighbours

Both were green-lit on 2026-12-27 and are being built. R1 is to be written on top of whatever they have shipped by then, and R2 needs both.

- **#230** (`RUN_IDENTITY_PLAN.md`, on `plan/230-merge-run-id`): `runIds` in every data file, one rule for a run's own lines, and the check
  that a fragment is its report's. R2 gives a merged line the newest of the ids, with the rest beside it, and reads in the order of §6.4.
  Its import lays a folder's processes over each other, with §5.4's fold, and asks `TryBuild` for the report alone. Agreed with that
  session. Its plan still names two keys where §6.1 has one, and R1 gives its import the hosts to keep apart.
- **#246** (`HISTORY_SIZE_PLAN.md`, on `plan/246-history-size`): the order of a fold, the fragment's `host`, and `Positions`. It carries
  host and place through `HistoryFold.Attempts`; R1 here changes how that method counts and pairs, and takes the double count in `record`.
  Its later releases thin the ledger's lines, not the fragment's or this key's: a reader then asks the analysis for a run's calls, as §6.3
  does. Agreed with that session.
- **#153**, a merge that reads as one run, is being planned. Its root key `reportOptions` follows the rules of §6.1's settings and holds no
  history option, and its `resultDefaulted` closes a limit of §7. Whichever of the two ships first adds that mark, with its reader and its
  schema entry, as #153's prototype has them. Its release that keeps relationships per suite goes over R1. Agreed with that session.
- **#154**, which files a merge reads, is being planned too. It names what a sweep leaves under a folder called `runs/`. Where that is a
  kept run with no report on top, §5.2's warning takes its line over and keeps the hint to name the folder, since it can also be a user's
  own folder of shards. Agreed with that session.
- **#152**, the suite a merge drops between projects, is being planned. R1's ids are its first half, `historyRuns` holds one entry a suite
  for it, and it should not trail R1 by long, since R1 makes merges of two suites a little commoner. Agreed with that session.

## Appendix A. Harness

[`HISTORY_READING_PLAN.harness/README.md`](HISTORY_READING_PLAN.harness/README.md): the probes, both prototypes, the review's cases, and
every result quoted here.

## 15. Log

**2026-12-28, R1 built** (`release/231-r1`). What came out other than sections 5 and 10.1 say:

- **`Run.json` says more than §5.1 has:** the report's name, the host, `ranIds` (the scenarios given a verdict, by id), and `testIdsHold`, once
  a test has been met again under the id its framework gave it. The last one is for a run that amends its own ledger line, and for a later process
  that meets none of the tests that showed it: without it a failure could be laid under another test's pass there and stay in the merge.
- **A row is told apart from another of its id more often.** An id that no other row goes by is another test once the ids are known to hold, and
  else the k-th is the k-th where as many ran again, and like goes to like where fewer did, so that the failure stays.
- **Processes that used different `HistoryShapeTemplates`** and reach no rule in common (a suite's first recorded run) claimed the first one's
  for every row, and the next run read a change. Found by #246's session. The line claims the rule most of its rows can be read under, and the
  others have no fingerprint.
- **Two older faults of the same fold are fixed with it:** a run of two processes lost its host's `HistoryPartialThreshold`, so `record` judged it by the
  default; and a count of calls was written as 0, and read as none, where nobody knows them.
- **A thousand random runs find what cases do not.** 4,000 of them against a known truth found three faults of the fold after 26 cases had passed. Of
  98 deliberate breaks 22 survived the first round, and 21 of those were a scenario no fact had: a test that has always failed and is put back
  without its calls, two reports of one folder that share a test, a process that two reports name and nobody gave.

**2026-12-28, R1 reviewed and reworked.** An independent review of the first build ran it on cases of its own and found fifteen faults after every
deliberate break had been caught. Several lost a failure, which is what R1 is there to end. What they had in common, and what changed:

- **A second is no identity.** A process was known by when it ended, so two shards whose first steps ended together were one process, and the
  failure of one of them was nowhere. `resultsHash` says what the process ran and failed.
- **What is written down overruled what is there.** A mark was worked out against one process and read against all of them, so among tests that
  share an id it could take off a failure that stood. The two are one step now, and a mark speaks only for a process that is not there.
- **A list cut to a hundred before anybody knows what runs again** is a list of what ran again. It is not cut.
- **A clock decided the order,** and put a failure under the pass that came before it wherever it was set back.
- **Each reader had its own idea of what counts once.** `record` counted another suite's process twice on an agent that keeps its workspace, a merge
  counted a retried test twice where one artifact was given twice, and `import` knew of no earlier process at all.
- **A process that died** was taken for none where another report was in the folder, or where it had got as far as its fragment.
- **A run that amended its own line took another framework's pass for its own second try.** That is older than this plan (3.27.0), and so is
  that a line which ended later than the run was left as it was, without a word.

**2026-12-29 and 2027-01-02, a second review, and main moved under it.** A second independent review ran the rework on cases of its own and on some 500 random
jobs and matrices with a known truth. It found fourteen faults. Twelve are fixed, each with a fact that failed first, one of them for a report in the same folder alone; the other two are limits that §7
now names. What the fixes changed in the design:

- **What a dead process hands on is worked out as a finished one's is.** A process that was killed was told by another rule than one that ended, and several faults were that.
- **Two processes are one by what they ran, how it ended and how long it took,** and a copy of a report is one only where what came before it is the same as well.
- **One run written again is no process before itself:** a capture that is ingested twice counted every test twice in the ledger.
- **A list speaks for a process that is missing once, by the file that knows the most of it,** and a process that counts elsewhere leaves a gap, where the marks
  still hold.
- **The day is for ids a host made.**

Meanwhile main gained a suite for each feature of a merge (#152), the run's own options, Specifications and diagrams in a merge (#153), the mark of a result that is none,
and suites found after the fact (#194). Each met this at a seam no fact of either side had, and each has one now: rows of two processes that look alike were marked as run in two
shards, and left the Specifications; a merge of two projects took the calls of a dropped scenario off every project's connections; the ids a scenario had without a
suite were read from the file, where they are to be worked out; an import knew a process with a test that never ended no more.

**2027-01-02, a third review,** of the second one's fixes and of the seams with main. It found sixteen things, half of them in what this release had added. All but one are fixed, each with a
fact that failed first; the other is a limit that §7 now names. Three lost a failure:

- **Two legs whose tests all failed at once** were one process to `record` and `import`, and the retry of one hid what the other had failed: a green line, with every file there. No list of
  what a process ran tells two apart for certain, so each now gives itself an id, and where none is said two jobs' folders share nothing.
- **Two jobs whose last steps both skipped everything,** by a released library, were one artifact given twice to an upgraded tool, and the first one's failure went with it.
- **A kept report whose number fitted none of the list's** was taken for one that was there and was not read, and then struck the failure that the list had of it.

Of the others, one shows what a per-merge word costs in a merge of many projects: one project's missing process made every other one `partial`, and what those had lost was `absent` no more.
One is older than this plan: an import that came upon a process killed before its report wrote a whole, green line over it.
