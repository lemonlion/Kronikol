# Run identity plan: #230

**Written:** 2026-12-27, at 5.35.2 (main at `16559d9f`). **Status: green-lit the same day with every recommendation, and released as 5.36.5 on
2026-12-28.** An independent review broke five rules of the first version before that, each by a run; the design below is the second, measured
again (§5.9). Building it and two reviews of the code moved some of its rules: §5.10 says which, and §5.4 to §5.7 have them as released.

Evidence labels: **RUN** (measured here by a probe in the harness, on the published 5.35.2 unless it says prototype), **READ** (in the
source, `file:line` at `16559d9f`), **DOC** (a provider's own page, in Appendix B), **INFERRED** (reasoned from facts, stated by none),
**ISSUE** (taken from
#230). Every CI row is simulated: the provider's variables are set by hand. Wiki lines are at `4f39b4c`. Every RUN line has its probe and output in
[`RUN_IDENTITY_PLAN.harness/`](RUN_IDENTITY_PLAN.harness/README.md).

#230 reports that `kronikol merge --history` compares a run with itself once the run is in the ledger, unless its id came from GitHub Actions or Azure
DevOps, so a test that has just broken reads as one that was already failing. It suggests that the merge read the id from the files beside
each shard, or that the report carry it.

The issue is right, and it describes the smallest part of the fault. The same confusion makes `kronikol history gate` pass a regression and
`kronikol history import` write a run into the ledger twice. It also happens on GitHub Actions, after a re-run.

## 0. Summary

1. **The issue is valid (RUN).** All five rows of its table reproduce on 5.35.2 (§2.1).
2. **It costs more than one word in a merge (RUN).** Before the record, the merged run in the probe reads `1 broke, 1 fixed, 1 new, 1
   behaviour changed, 1 absent`, all true. After it, `1 still failing, 1 slower, 1 behaviour changed`, and none of the three is true: even
   the behaviour change names another scenario than the real one (§2.2).
3. **The gate is the worst of it (RUN).** Once a run is recorded, `kronikol history gate` over the merged report, or over a shard's data
   file copied on its own, exits 0 with `gate: passed` on a test that has just broken, in every case the issue lists as affected. Before the
   record it exits 1 (§2.3). `history import` of the same file adds the run a second time under another id, and that stays in the ledger
   (§2.4).
4. **The workaround, "merge before you record", is not always there (RUN).** Off CI each test process appends its own line as it ends, by
   default, so there is no moment before the record (§2.6).
5. **GitHub Actions is affected too, after "Re-run failed jobs" (RUN, DOC).** The merged run then holds shards of two attempts, and a merge
   takes its id from whichever file sorts first. The same two files read `1 broke`, exit 1, in one order and `1 still failing`, exit 0, in
   the other (§2.7). In the good order `query history` has the opposite fault: when the re-run passes, it shows attempt 1's failure as this
   report's result (§2.8).
6. **The root cause: a report does not say which run it is (READ).** A run knows its id before it writes its data file, and does not write
   it there. So each reader works it out its own way. There are six ways, and they agree only when the id can be computed again from the CI
   metadata (§3).
7. **The fix (§5).** The data file says which runs it holds, as a list, because a merged report can be several recorded runs. Every reader
   finds a report's own lines by one rule. A run's history ends at the newest of them, and the others are left out of it. An import folds
   the reports of one run into one line, as `record` does with fragments. A report an older library wrote goes by its CI metadata, and by
   the ledger's line that holds the same scenarios with the same results and ended in the same second.
8. **A prototype of it does what is claimed (RUN, §5.9).** Every row of §2 reads the same before and after the record, in either file order,
   off CI and after a re-run, and an older library's reports read right in the new tool but for two cases (§5.8). Of the core suite's 12,753
   facts three change, each on purpose, and no pinned report output moves.
9. **One patch release** with nothing new to call (§6), and three questions for the owner, answered (§9). The first mattered most: whether a
   re-run should count its own first attempt as an earlier run. On GitHub Actions it did, so re-running a red gate turned it green with
   nothing fixed. `HISTORY_ACTION_PLAN.md` found this (F10) and left it to the owner (its Q6). It no longer does (§5.7).

## 1. The report (ISSUE)

| Its claim | Verdict |
|---|---|
| A merge works its run's id out of the shards' `ciMetadata` and never reads the id the run recorded itself under | Right (READ: `MergeCommand.cs:275`, `HistoryRunBuilder.cs:180`) |
| The two agree on Actions and Azure DevOps with no `HistoryRunId`, and nowhere else | Right for a run whose shards are of one attempt. Wrong on Actions after "Re-run failed jobs" (§2.7) |
| Once the run is recorded, a test that has just broken reads as already failing | Right, and every other verdict goes too (§2.2) |
| `Failures.md` follows | Right |
| Workaround: merge before you record | Works in a merge job of its own on CI. Off CI, and in the test job itself on a provider Kronikol does not detect, the run has appended its own line by then (§2.6) |
| Fix: the merge reads `History.run.json` or `Run.json` beside each report | Not enough. The wiki's own recipe uploads one data file per shard and nothing beside it, and a merged report has neither file, so the gate, `query` and `import` over it stay wrong |
| Fix: the report carries the id | The right direction, and not enough alone: a merged report can be several recorded runs, `PriorRuns` takes one id, the gate never looks for its own line, and reports from libraries already released carry nothing (§4) |

## 2. What was measured

The probe's run 7 is read against six recorded runs. In it one scenario breaks, one is fixed, one is slow for the first time, one makes its
call twice for the first time, one calls a service nobody called before, one is gone and one is new (`every-verdict.sh`).

### 2.1 The issue's table (RUN)

| The run's id | A merge before the record | A merge after it |
|---|---|---|
| `gh:9007:1`, `ado:9007:1` | `1 broke, 1 fixed, 1 new, 1 behaviour changed, 1 absent (against 6)` | the same |
| `gitlab:9007:1` (`HistoryRunId`), `local:…`, `custom:7:1` (`HistoryRunId` on Actions) | the same line | `1 still failing, 1 slower, 1 behaviour changed (against 7)` |

### 2.2 No true verdict survives (RUN, `results/labs-verdicts-5.35.2.txt`)

| Scenario | What happened | Before the record | After it |
|---|---|---|---|
| Place order | broke | `broke` | `failing since gitlab:9007:1, 2 runs`: since itself |
| Refund order | was failing, passes | `fixed` | nothing |
| Track order | calls a new service | `behaviour changed`, and `New dependencies: Shop Api>Pricing` | nothing |
| New scenario | first run | `new` | nothing |
| Old scenario | gone | `absent` | nothing |
| Cancel order | slow once | nothing: a duration needs two runs | `slower`: one slow run counted twice |
| List orders | its call made twice, once | nothing: a count needs two runs | `behaviour changed`: one run counted twice |

### 2.3 The gate (RUN)

`kronikol history gate` over the merged report, and over `TestRunReport.krkl` copied on its own, as an artifact upload of the data file is:

| The run's id | Before the record | After it |
|---|---|---|
| `gh:`, `ado:` | exit 1, `new-failures 1 > 0` | exit 1 |
| `gitlab:`, `local:`, `custom:` | exit 1 | **exit 0, `gate: passed`** |

`Gate` builds the run (`HistoryCommand.Maintenance.cs:86`) and never looks for its line, where `query history` does
(`QueryCommand.History.cs:43-44`). The wiki asks for the gate before the record. It also says that a report read later "reads exactly as it
did when it ran" and names the gate and the merge (`Cross-Run-History.md:717-723`), which is not so in these rows. An older report is
misread the other way: a `gitlab:` run outside the gate's `--window` reads `1 fixed` of a test that had never failed, from the failures of
the runs after it (`other-claims.sh`).

### 2.4 Import (RUN)

- **It records a run twice.** `kronikol history import` over the same two files, the run recorded: `duplicate` for `gh:` and `ado:`; for the
  other three `imported`, under `local:20261207T100000Z:2141902c` or `gh:9007:1`, and the ledger goes from 7 lines to 8. Every later run
  then reads one run as two.
- **It loses shards** (not in the issue). On GitHub Actions, two shards' reports imported together give `imported gh:9007:1  7 scenarios`
  and `duplicate gh:9007:1`: the second shard, with its failure, never enters the ledger. `history record` of the same shards' fragments
  folds them into one line of 14 (`review/import-shards-actions.sh`). The wiki offers import for back-filling a ledger from kept artifacts.
- **It keeps the wrong attempt** (not in the issue). A test fails, and a second process of the same run passes it; the first report is
  kept under `runs/`. An import of the folder records the failure and calls the pass a duplicate, so a run that went green is in the
  ledger as red. `record` lays the two over each other: `P`, two attempts (`review/retry-that-fails-again.sh`).

### 2.5 `query history` and `query failures` (RUN)

Right for one local shard, because `OwnLine` finds a `local:` line by its second, scenarios and results (`QueryCommand.History.cs:687-710`,
from `EVIDENCE_SURVIVES_A_RERUN_PLAN.md` F14, which fixed this same defect for this one reader). Wrong for `gitlab:` and `custom:`, and for
two local shards.

### 2.6 Off CI there is no "before the record" (RUN, READ)

A run appends its own line when it ends where Kronikol detects no CI provider, or where an option or `KRONIKOL_HISTORY` names the ledger,
unless told not to (`HistoryRunContext.cs:214`). That is every developer's machine, and the test job itself on GitLab. Two shards of one
suite are two processes, so two ids and two lines (7 of the probe ledger's 14 are marked partial), and a merge of them comes after the
record. It reads `1 still failing (against 14 earlier runs)`, and the gate passes. So **a merged report can be several recorded runs**,
which one id cannot say.

### 2.7 GitHub Actions after "Re-run failed jobs" (RUN, DOC)

Attempt 1: a test breaks in one of two shards, and the run is recorded as `gh:9007:1`. Attempt 2 re-runs that shard alone, and the test
fails again. The merge job, which depends on it, runs again too, and downloads the other shard's artifact from attempt 1: by default the
download action reaches "the current workflow run and any previous run attempts" (DOC), and a public run re-run this way still lists the
artifact its first attempt made (`results/github-rerun-artifacts.txt`). The merged run holds `gh:9007:1` and `gh:9007:2`:

| Which shard's file sorts first | Attempt 2's merge, not recorded yet | The gate on it |
|---|---|---|
| The one that was not re-run | `1 broke (against 6 earlier runs on main)` | exit 1 |
| The one that was re-run | `1 still failing (against 7 earlier runs on main)` | **exit 0** |

`ReconcileCiMetadata` takes the first shard's metadata (`MergeableReportMerger.cs:634`), and the diagnostic for shards of different runs
compares commit and branch (`:617`), which two attempts share, so nothing says so.

"Re-run all jobs" gives a merged run of `gh:9007:2` alone, which reads `1 still failing (against 7)`, exit 0, in both orders. An unsharded
run's re-run does the same. That is `HISTORY_ACTION_PLAN.md` F10, and it is Q1 here.

### 2.8 `query history` shows another attempt's result (RUN; not in the issue)

The same re-run, but the test passes in attempt 2, and the shard that was not re-run sorts first. The merged report says `Place order`
passed. `kronikol query history` over it says `1 broke`, `passed in gh:9006:1 (abc6), failing now`. `OwnLine` takes a line with the run's id
and the same scenarios in the same order as the run itself, whatever its results (`QueryCommand.History.cs:696-699`), and the line it finds
is attempt 1's.

### 2.9 Another run's fragment read as this one's (RUN; not in the issue)

`TryBuild` takes the `History.run.json` beside a report when it lists the same scenarios (`QueryCommand.History.cs:564`) and checks nothing
else. A run that writes none (history switched off, or `GenerateHistoryFragment = false`) leaves the last one where runs are not kept
(`KRONIKOL_KEEP_RUNS=off`). The probe's second run fails `Place order`; `query history` answers from the first run, `nothing changed`, and
the gate exits 0 with `pass rate 0.50` and `gate: passed`. The other way round, a later run whose data file could not be written leaves its
fragment beside the earlier report, with the same result (`review/later-fragment.sh`). The code that moves kept runs aside already guards
against this, believing a fragment only when it was written with the report (`RunRotation.cs:508-511`). The readers do not.

### 2.10 A line left twice (RUN; not in the issue)

`merge=union` can leave one run's line in the ledger twice. The run's own duplicate is handled (#95), another run's is not: it is counted
twice (`PPFFF` for `PPFF`), and `kronikol query history <report> s0` ends in an unhandled `ArgumentException`
(`QueryCommand.History.cs:420`). `history verify` names the line and says `compact` rewrites the file without it, and `compact` keeps it
(`review/line-left-twice.sh`, `review/pruned-known-failure.sh`).

## 3. Root cause (READ)

A run works out its id at `ReportGenerator.cs:419`, before it writes anything. The id goes into `History.run.json`, `Run.json`, the ledger
and the name of the kept folder. It does not go into the data file (`:592-605`), the one file every reader opens and the only one a merge or
an artifact recipe carries. So each reader has a way of its own:

| Reader | How it decides which run a report is | Where |
|---|---|---|
| `merge --history` | Computes an id from the first shard's CI metadata, else a time and a hash of the tool's own folder | `HistoryRunBuilder.cs:226-244` |
| `history gate`, `history import` | The fragment beside the report if the scenarios match, else computes one as above | `QueryCommand.History.cs:540-624` |
| `query history`, `query failures` | The same, then looks for a `local:` line by content | `:663-710` |
| `service.json` | `Run.json` beside it, if it lists the file and is not older; else none, "since a local run's id is salted with what no report holds and a host's own id overrides any run's" | `ServiceCard.cs:74-89` |
| `--run <id>`, kept runs | `Run.json` | `RetainedRunResolver.cs:59` |
| Moving aside a run that left no `Run.json` | The fragment, if it was written with the report, else the file's time | `RunRotation.cs:491-558` |

They agree only where the id can be computed again from the metadata. #95 (3.25.1) made a run's history end at the line with its id, which
is right, and made a wrong id count the run as its own past. The evidence plan's F14 then fixed one of the readers by looking for the line.
This plan fixes the report, and gives the readers one rule.

## 4. Options

| Option | For | Against |
|---|---|---|
| (a) The merge reads `Run.json` or the fragment beside each shard | No change to the data file | Nothing to read under the wiki's recipe; the merged report still says nothing, so the gate, `query` and `import` stay wrong |
| (b) A `--run-id` flag on `merge` and `gate` | Small | The user has to know the id, and several of them after a re-run or off CI; the default stays wrong and silent |
| (c) Detect GitLab and other providers | Good on its own | Leaves off CI, a host's own id and a re-run as they are |
| (d) The gate, import and merge look for the ledger's line by content, as `query history` does | Works for reports already written | A guess where the run knew. Cannot tell the two attempts of §2.7 from their contents, nor several local shards |
| (e) The data file carries the run's own ledger line, with its id | A merge would read what the run recorded, options and all. That is #231's plan, for the mergeable file: without the roster and the raw calls, which the file holds already, the line is 0.7% of the JSON (that session's measurement) | One id, where a merged report can be several runs; and only in a mergeable file, where the gate, `query` and `import` read every data file. It needs (f) beside it |
| **(f) The data file says which runs it holds; one rule finds their lines; (d) for reports that do not say** | Exact for every report written from now on, in every reader; older reports get what a guess can give | A new key in every data file |

**(f).** Nothing in it stands in the way of (c), and #231's plan builds on it.

## 5. The design

### 5.1 `runIds`, in the data file

A root key, an array of strings, oldest first: `"runIds": ["gh:9007:1"]`. A run writes the one id it has already settled
(`ReportGenerator.cs:419`), which is the ledger's when history is on and minted the same way when it is off. In every format a data file
has: JSON and the compressed file in both the standard and the mergeable model, `<RunIds><RunId>` in XML, `RunIds:` in YAML, and both
schemas, as `serviceId` and `shapeTemplates` are.

- **A list,** because of §2.6 and §2.7. **Not `runId`:** `ciMetadata.runId` already holds the provider's own id, a different value.
- **Written on every run.** `serviceId` and `shapeTemplates` are left out when a run declares none, so its bytes stay as they were. Every
  run has an id, so every data file gains about 40 bytes. The formats' version does not move: a reader that does not know the key skips it
  (RUN: 5.35.2's `query` and `merge`, `other-claims.sh`).
- **Left out** when a caller gives none: the public `GenerateTestRunReportData`, and a report built by hand.
- **A `local:` id ends in an 8-digit hash** of the machine's name and the test folder. `Run.json` and `History.run.json` hold the same one
  today. It names neither, but the data file is the one people send on, so the wiki says what it is.

### 5.2 What a merge writes

Every shard's ids, each once, ordered by when each shard's run ended, so the last is the newest. A shard the merge drops as a copy of
another adds none, since the merged report holds none of its scenarios. A shard that does not say, from an older library, counts under the
id its CI metadata gives. That is what tells the two attempts of §2.7 apart for libraries already released. Where no shard says and they all
give one id, the merge writes none: the merged file's own metadata says the same, and a host that set `HistoryRunId` recorded another, which
§5.3 can still find.

### 5.3 One rule for finding a report's own lines

| The report | A line of its suite is its own when |
|---|---|
| says its ids, or has its fragment beside it (§5.6) | it has one of them |
| does not say | it has the id the CI metadata gives, **or** it holds what the report holds: it ended in the same second, with the same scenarios, each with the same result, in any order |
| says ids that no line has (an import made with `--run-id`) | it holds what the report holds |

- **The two ways of the second row are used together,** and the run goes by the first line they find. An import by an older tool (§2.4) may
  have left the run in the ledger under each, and taking either alone reads the other as an earlier run (RUN,
  `review/ledger-damaged-by-import.sh`).
- **By content, never a line under a `gh:` or `ado:` id that is not the one the report's own metadata gives:** had the report been that
  run, its metadata would have given the id. The core suite holds this one (`Import_leaves_what_a_report_attached_and_reads_what_it_retained`
  imports two runs that differ only in their CI run id). The id its own metadata gives can hold a run whose host set a `HistoryRunId`: an
  import that did not know that one recorded it there (§5.10). So a report that says its id takes such a line as well, and one under a
  `local:` id a tool minted.
- **Rows that share an id are compared together,** since a fold can put them in another order. A line that says a result was defaulted, or
  was no test's, agrees with the pass its report writes.

It replaces `OwnLine` and `AdoptOwnLine` and is the one place that decides. What a reader does with the line the run goes by: when it holds
the report's results in the report's order, it is read in the report's place, fingerprints and all, as `query history` does today, so
behaviour verdicts come back. Otherwise only its place is taken. Today a line with the same id is read in the report's place whatever its
results, which is §2.8.

### 5.4 Where a run's history ends

`HistoryLedger.PriorRuns` takes the run instead of one id. **A run's history ends at the line of the newest of its ids, and its other own
lines are left out where they stand.** With the newest not recorded yet, it is the end of the ledger, as for any run being generated.

The first version ended it at the first own line, and the review broke that twice (RUN). With an old shard left in a merge, a test that had
been failing since between the two read `broke`, and the gate failed without a regression (`review/older-shard-in-the-merge.sh`). And off
CI, with one of two shards run again alone, the verdict depended on which process had ended first (`review/one-shard-rerun-locally.sh`). A
third candidate, a cut per scenario by the run each came from, was not built: it needs the merged file to say which scenario came from
which run, and it would read attempt 1's failure as the past of the shard that was re-run (INFERRED).

Two more rules sit in the same place:

- **A line left twice counts once,** where it was first (§2.10), and `prune` and `compact` write it once.
- **A run the ledger holds no line for** is read against its last runs, as the run being generated is. When every run of that window ended
  after it did, none of them is its past: it is read against the runs further back that had ended by then (the code's first review, §5.10),
  and so is an old run that was recorded into a ledger that began later, behind runs that ended after it (the second).
  Where the ledger holds none, it reads as a first run, with the reason where the count of runs is printed today: `this run
  ended before gh:… (2026-11-29), the oldest run of the main stream it could be read against, so it reads as a first run`. The #246 session
  found this one on a consumer's ledger: a run of 14 November, its line pruned, reads `11 behaviour changed, 3531 absent (against 50 earlier
  runs on main)`, the oldest of them of 29 November. `history prune` does that today, and so does a ledger started later. **The gate then
  counts every failure as new and exits 1,** as it does over an empty ledger, and says why: nothing there can say that a failure is old
  (RUN, `older-than-the-ledger.sh`, `review/pruned-known-failure.sh`). This rule is in `HistoryAnalyzer.AnalyseStream` and not in
  `PriorRuns`, because `record` and `import` ask `PriorRuns` for the last full roster to judge whether a line is partial, and a back-fill of
  old reports would lose it. The times are compared over the whole window only, never between two runs: the ledger's order stays the order
  (`CROSS_RUN_HISTORY_PLAN.md` 5.13).

### 5.5 The readers

| Surface | Today | After |
|---|---|---|
| `merge --history` | an id of its own making | the shards' ids, else §5.3. Its own fingerprints stay: it has the calls |
| `history gate` | never looks for its line | finds it. A report copied without its fragment also gets behaviour verdicts once it is recorded, on every provider, where the gate said they were off: `--fail-on behaviour-change` exits 1 on the probe's copy, where 5.35.2 exits 0 (RUN) |
| `query history`, `query failures` | `local:` ids only | every id |
| `history import` | a second line, or a lost shard | makes runs of reports as `record` makes them of fragments (below) |
| `service.json` | `run.id` and `run.at` null for a merge, and for a report copied alone | the file's own id and end when it holds one run; null for a merge of several, as no one id is that run's |
| The merge's labs page | names no run | names the newest, as a run's own page does |
| The printed `run …`, and the evidence lines | one id | one id, the newest |

**Import,** given Kronikol reports (CTRF and Allure stay as they are):

- Reports with one suite and id are one run. One kept under `runs/` with the id of the report on top is an attempt of it, laid under it
  whatever its results, as `record` does; the others are its shards, folded into one line. With no report of its run on top, a folder is a
  kept one only when it, and every other there of the same run, has the name a rotation gives that run: matrix legs below a folder that
  happens to be called `runs`, and a pipeline's shards numbered from 1, are shards (§5.10).
- **A merged report beside its shards adds nothing** and is left out and said; where a shard's own report is gone it has more than they do, and
  they are left out. One report is a merge of others when it has each of their scenarios from the same run of it, by the result, the
  duration and the id of a call, which a merge carries as they are, and they ran while it did, since a merge runs from its shards' first
  start to their last end. A matrix's legs run the same tests, and tests that call nothing and take no time look alike in every run, so what
  they share has to be more than chance gives: a call is proof, and a duration says as much as it is finer than the tenth by which a second
  run of the test differs. Where the tests say nothing, a copy is the same file, and a merge is made up by several that began and ended with it.
- A report that says no id is of the run its parts are of, or that it is a part of, unless its CI variables name another. One made of
  several runs' reports is a merge of several runs.
- `baseline/` is left alone, as `record` leaves it. A report that cannot be read is a failure of the import, exit 1, and its run goes in without it.
- A merge of several runs is not imported. The line names its runs and says to import their own reports, or to name the one line it is to be
  with `--run-id`. Exit 1, unless all of them are in the ledger by then, of whatever suite, with every scenario it holds. As one line it
  would be counted again when a shard's own report or fragment came (RUN, `review/import-merge-then-shards.sh`).
- The ledger is searched by content only for a report that does not say its id and has no fragment of its own, so two frameworks' runs that
  end in one second both go in (RUN, `review/two-frameworks.sh`). An id given with `--run-id` is used as given, for the run on top: the runs a
  folder keeps under `runs/` are left alone, where the oldest of them went in under the id until now.

### 5.6 The fragment beside a report

It is read only when it is the report's own. Its id is one the report says; or, for a report that does not say, its id is the one the CI
metadata gives, or it ended in the same second. And its results are the report's. A run has written one end time into both files since 3.9.0
(READ, at `v3.9.0`, `v3.25.0`, `v4.0.0`, `v5.0.0`), which is also what the match by content rests on. Fixes §2.9 both ways round, for old
reports as well.

### 5.7 Earlier attempts of the same CI run (Q1)

The answer is yes: a line `gh:<run>:<earlier attempt>` ends a run's history as its own does, in every reader. The ledger still gets a line for
every attempt, and the next push reads them all, so a test that failed and then passed on one commit still counts towards `flaky`. Only
GitHub Actions numbers its attempts: on Azure DevOps, and with the wiki's `gitlab:$CI_PIPELINE_ID:1`, a re-run has its first attempt's id, so
it already read this way. Three things follow that the one condition did not give (§5.10):

- **What the suite holds is judged by the run's own earlier attempt,** the newest whole one, before any earlier run: "Re-run failed jobs" runs
  a part of the suite, and on a branch's first run nothing else could say so, so attempt 2's line was marked whole.
- **What another job left failing is still named.** The line `1 scenario outside this partial run was failing when it last ran` starts with the
  run's own attempts.
- **A later attempt that was recorded first** is left out too, and ends nothing. The attempts are taken in the order of their numbers.

The re-run of a run whose failure persists (RUN; the prototype with the condition off and on):

| What is gated in attempt 2 | 5.35.2 | This plan, Q1 no | This plan, Q1 yes |
|---|---|---|---|
| "Re-run failed jobs": the merged report | exit 0 or 1, by which file sorts first | exit 1 | exit 1 |
| The same re-run: the re-run shard's own folder, as an unsharded run is gated | exit 0 | exit 0 | exit 1 |
| "Re-run all jobs": the merged report | exit 0 | exit 0 | exit 1 |

With "no", the merged gate and the shard's own gate would disagree within one attempt, and whether the merged gate held at all would depend on
whether some shard happened to pass the first time: if every shard failed, every shard is re-run, and the merged report is of attempt 2 alone.

What it costs: a re-run that passes no longer reads `fixed` in its own report, and one that fails reads `broke` in its own `Failures.md`
where it read `failing since` attempt 1. The first is the one place attempt 2's report mentions attempt 1's failure. The ledger, `query
history --run` and the next run's reading keep it.

### 5.8 What stays as it is

- **Reports an older library wrote off Actions and Azure DevOps,** in two cases, both exact with the new library: several local shards of
  one suite, merged after they are recorded; and one shard's report, or a merge missing a shard, of a run recorded from several (RUN,
  `review/one-shard-of-several.sh`), or the last process's report of a run that was retried in part. No one line holds what such a report
  holds. Looser matches were considered and dropped: they take another pipeline's run for this one's, or name a report after a later run.
- **A merge of different suites** has no suite and so no history (#152), and a merge outside a pull request's environment reads its own
  stream (#231).
- **Legs below the `runs` folder of another run's report** are left alone by `record`, which says so, and imported by `import`, which takes
  every run it finds. So it was.
- **A run's shards given to `import` in two commands:** the second is a duplicate of the line the first wrote, as with `record`.
- **A report never recorded, read again after later runs were,** reads against them where some run of the window ended before it, as the
  wiki says. That is every pull request under the history action's defaults, which records none. Telling one run from the next by time would
  make a clock a few seconds fast lose the newest run.
- **An id without an attempt** (Azure DevOps, a host's own): a re-run is a duplicate of its first attempt, and the ledger keeps the first
  one's results.
- **One project built for several frameworks, off CI:** each host is a run of the same suite, and the second reads the first's line as an
  earlier run.
- **Two runs from one folder that end in the same second** share a local id, and the second is taken for a duplicate.
- **A ledger that already holds a run twice** (§2.4): its report now reads right, and later runs go on counting it twice until the extra
  line is deleted by hand. The changelog says how to find one: two lines of a suite with the same `at` and `results`.

### 5.9 The prototype

`RUN_IDENTITY_PLAN.harness/prototype.diff`, on `16559d9f`, never committed to `src/`.

| Measured (RUN) | Result |
|---|---|
| `every-verdict.sh`, five kinds of id | The merge, `query history`, `query failures`, the gate and import read the same before and after the record. All five were wrong for `gitlab:` and `custom:` on 5.35.2, and three of the five for `local:` |
| `shards.sh`, four kinds | The same. Off CI, `1 broke, 1 fixed (against 12 earlier runs)`, where 5.35.2 says `1 still failing (against 14)` |
| `rerun-failed-jobs.sh` | Both file orders agree, before and after attempt 2 is recorded, and `query history` reads the report's own results |
| `stale-fragment.sh`, `review/later-fragment.sh` | Another run's fragment is not read, earlier or later, and the gate exits 1 |
| `older-than-the-ledger.sh` | A report whose line was pruned, or that was never recorded and is older than its window, reads as a first run and says why |
| `review/`, the other sequences | One shard run again alone, and an old shard left in a merge, read alike in either order. Shards imported together are one run, a merge of two runs is refused, and two frameworks both go in. A damaged ledger reads right. A line left twice counts once, and `query history s0` opens |
| `other-claims.sh` | 5.35.2's `query` and `merge` read a report with the new key as before. A run older than the gate's `--window` is read against the runs before it. A report imported with `--run-id` is found by its content |
| Reports by 5.35.2's library, read by the prototype's tool | The same readings, all but the two cases of §5.8 |
| The core suite | 12,753 facts, whole, on the final version: three fail, each on purpose (§7), and no pinned report output moves |

The probes, the suite and the review found nine faults in earlier versions of it, and the design above is what fixed them: the line of
attempt 1 taken as attempt 2's results; a second CI run with the same content taken for the first; a fragment refused whose id was the
report's; a history ended at the first own line (two ways, §5.4); shards of one id lost by an import; a merge imported as one line and then
counted again; two frameworks' runs taken for one; a later run's fragment believed; and, in a ledger an older import had damaged, one of the
run's two lines read as its past.

It fell short of this design in five places, all built since: Q1's condition was behind an environment variable; an import read the ledger more
often than it needed; it did not bridge several shards' fragments to a consumer's earlier patterns; a report left out was not said, and one
kept under `runs/` was left out so too; and there were no tests.

### 5.10 What building it and two reviews of the code found

The core suite, the mutations of §7 and two independent reviews of the finished code broke it further, each time by a run. Each row has a fact
that failed first, in `RunIdentityReviewTests` or `RunIdentityImportTests`.

| What was wrong | Now |
|---|---|
| The merge reader cut a duration to the tick below (0.143 s came back as 0.1429999), so for about one duration in sixteen a merged report no longer held what its shards hold, and an import of both counted the run twice | It rounds, and an import allows for the ticks an earlier merge cut |
| An earlier Kronikol's shards, recorded under a `HistoryRunId`, and their merge went in as two runs, and the gate then passed the regression | A report that says no id is also looked for among the reports it came with (§5.5) |
| That rule took an earlier Kronikol's run of one quick test for a part of a later run of them all, and lost it | A report is a part of a run only when it ran while the run's reports did (§5.5) |
| Matrix legs below a folder that is called `runs` were read as attempts of one another, by `import` and `record` alike, and a leg's failure was lost | A folder is a kept run only when it has the name a rotation gives it |
| Where an earlier tool's import had left the run in the ledger under a second id *before* it was recorded, its report read that line as an earlier run | A line under a `local:` id that holds what the report holds is its own as well |
| An import that could not read a shard ended in success and said `0 failed` | It is a failure, exit 1 |
| Off CI, a merge of two suites' runs could never be imported with exit 0: its runs were looked for under the merge's own suite, which it has none of | They are looked for in every suite |
| A run older than its window read as a first run, though the ledger held runs from before it further back | It is read against those (§5.4) |
| The re-run of one job no longer said that a test another job runs was left failing | The run's own earlier attempts are asked first (§5.7) |
| On a branch's first run, the line of a re-run of one job was marked whole | What the suite holds is judged by the first attempt (§5.7) |
| An attempt that a folder holds twice was counted as two | Handed on only where it is not there yet |
| An import laid shards together by their reports' paths, `record` by their fragments' | Both by the place of the fragment |
| Two legs whose tests take no time were taken for copies of one another | A report with as many scenarios is a copy only when both ended together |
| Attempt 2 recorded before attempt 1 was read as attempt 1's past | A later attempt is left out as well (§5.7) |

The second review looked at those fixes and at what they left, and found thirteen more, most of them in `import`:

| What was wrong | Now |
|---|---|
| A leg, a retry or a whole run whose tests took no time, or the same whole milliseconds, was taken for a copy of another and left out; a red leg went in as green | What two reports share has to be more than chance gives (§5.5) |
| An earlier Kronikol's merge was found only where its shards were all there and of one run; else it was a run of its own, and the gate then passed the regression | It is of the run its parts are of, and refused where they are of several |
| The host's id was looked for beside a `local:` line and not beside one under the id the CI variables give | Both |
| An import read `baseline/`: under `--run-id` the baseline became a shard, and a baseline that is a merge of two attempts failed every import | Left alone, as `record` leaves it |
| Shards in `runs/9007-1` and `runs/9007-2`, of a run whose id is `9007`, were laid over each other as attempts; `--run-id` dropped a leg below `runs/`; and a leg's own kept retry there was a shard | A folder is a kept run by a report of that run on top, or by the name a rotation gives it, with every other of that run there |
| One report without a scenario stopped the whole import with an unhandled exception | It is a run of no scenarios, as it was |
| The first-run rule stopped once an old report was recorded, and the gate then passed what it had failed | It holds for a recorded run too (§5.4) |
| A refused merge that alone held a shard's failure, and an import that ended in success | Exit 1, and the first of the scenarios is named |
| What another job left failing went by the ledger's order of the attempts | By their numbers, and runs recorded together go in in the order they ended |
| A fragment cut short, one of a merge's shard, or one of another suite than `--suite` names was called another run's | Each is said as it is |
| `query failures` read a pull request against its own stream (it always had) | Against its target, as the run and `query history` do |

The first half of that rule on kept folders came from the core suite, once the fixes were in: a fact of #246's has a retry kept below its run's
report in a folder called `one`, and by the name alone that was a shard, and its failure came back.

The reviewer's random folders and ledgers, each with an oracle written from this plan and not from the code, are in the harness (`random/`).
On the released code: 500 folders of months, 1,643 runs, each imported as what its runs were; 120 more, imported and recorded into the same
ledger byte for byte; 60 runs under a given id; 120 readings, each against the runs the oracle names; and 116 reports read three times over,
where only a local shard's reading moved, by the line of the other shard, which off CI is a run of its own (§2.6).

Said in the texts and not changed (both reviews): a `HistoryRunId` that has the attempt in it names two runs, so a persisting failure still passes a re-run
there; a data file gated on its own once the run is recorded has the retries and the calls its line has, so `--fail-on flaky` and
`behaviour-change` can trip on it then and not before; and on GitHub Actions a merge of two suites goes in as a run of no suite, as it did
(#152's plan takes it up).

## 6. Release

One patch, 5.36.5: bug fixes, nothing new to call, one new key a reader of the data file may meet. 5.2.6
(`notATest`), 5.4.3 (`keyedByOutline`) and 5.9.1 (`stableIdName`, `nameAsWritten`) are the precedents. `HistoryRun.Ids`,
`MergeableReport.RunIds` and `PriorRuns` are internal. The changelog calls out what a reader sees move:

- the gate can now fail where it passed, `--fail-on behaviour-change` can trip on a report copied without its fragment, on GitHub Actions as
  well, and a report older than the ledger is gated as a first run;
- `history import` folds shards into one line, and refuses a merge of several runs;
- under Q1, a re-run's own report reads as its first attempt did.

Before #231's second release and #246's pruning, which build on it, and after #246's first release, which gave a folded run an order of its
own: a line is read in the report's place through that order (`HistoryFold.InTheOrderOf`), and an import hands each report on with the place its
fragment has, so that a run's shards are laid together as `record` lays them.

| Step | What | Green when |
|---|---|---|
| S1 | Where a history ends, and the one lookup: `HistoryRun.Ids`, `PriorRuns` by run, `ReportHistory`, the fragment check, a line left twice, a run with no line; through `query history`, `query failures` and the gate | T2, T3, T7 to T15 |
| S2 | The key: the two JSON models, XML, YAML, both schemas, the scanner, the merge reader, the merger, the renderer | T16 to T21 |
| S3 | The merge, import, the card, the labs page | T1, T4 to T6, T22 to T33 |
| S4 | Q1, if yes | T34 to T36 |
| S5 | The harness again on the release build, the records of §8, the release | §2's tables with no row that changes at the record |

## 7. Tests

In `tests/Kronikol.Tests/History/`: `RunIdentityTests`, `RunIdentityLookupTests` (§5.3, §5.4), `RunIdentityFileTests` (§5.1, §5.2),
`RunIdentityImportTests`, and `RunIdentityReviewTests` for what the reviews of the code broke it with (§5.10). Each drives `MergeCommand.Run`,
`HistoryCommand.Run` and `QueryCommand.Run` with the environment passed in, over runs the generator itself writes (`RunIdentityWorld`), in the
`DiagramsFetcher` collection. **R** is red on 5.35.2; **G** passes there and must go on passing; both means some of its rows are each.

| # | | Fact | Holds |
|---|---|---|---|
| T1 | R, G | A merge reads the same before and after its run is recorded, for each of `gh`, `ado`, `gitlab`, `local`, a host's id on Actions (the whole reading compared, not one count) | §2.1, §2.2 |
| T2 | R, G | The gate exits 1 on a regression after the record, over the merged report and over a copied data file, for each | §2.3 |
| T3 | R, G | `query history` and `query failures` say of a copied report what they said before the record, for each | §2.5 |
| T4 | R | Two shards with ids of their own: neither line counts, whichever process ended first, and with one of them run again alone | §2.6, §5.4 |
| T5 | R, G | An older shard merged with today's: a test that has failed since between them is still failing (red for `gh`, by which file comes first) | §5.4 |
| T6 | R, G | A merge of attempts 1 and 2 reads the same whichever file comes first, recorded or not | §2.7 |
| T7 | R | `query history` and the gate read the report's own results when a line has its id and other results | §2.8 |
| T8 | R | A fragment of an earlier run, or a later one, beside a report is not read, with and without `runIds`; one that says a result was defaulted, or was no test's, still is | §2.9, §5.6 |
| T9 | R | By content: any order of scenarios, rows that share an id included; not when one result, one scenario or the second differs; never a `gh:` or `ado:` line | §5.3 |
| T10 | R | An old report in a ledger that holds its run under two ids: neither counts | §5.3 |
| T11 | R, G | A run older than the read window is still found, by id and by content | §5.3 |
| T12 | R | A report whose line was pruned, or that was never recorded, reads as a first run when every run the ledger holds ended after it, and against the runs before it when only its window did; every surface says why; the gate exits 1 on its failures | §5.4 |
| T13 | G | The run being generated is read against every run before it, one of them stamped seconds after it included | §5.4 |
| T14 | G | Old reports imported into a ledger that starts later: a filtered run among them is still recorded as partial | §5.4 |
| T15 | R | A line left twice counts once, `query history <report> s0` opens, and `prune` and `compact` write it once | §2.10 |
| T16 | R | Every format carries the run's id, the same one as `Run.json` and the ledger's line, with history on and off, and with `HistoryRunId` | §5.1 |
| T17 | R, G | Both schemas declare it, and accept a file without it | §5.1 |
| T18 | G | `GenerateTestRunReportData` called by itself writes no key | §5.1 |
| T19 | R | A merge writes every shard's id once, the newest last; a merge of a merged file keeps them; a shard dropped as a copy adds none | §5.2 |
| T20 | R, G | A shard from an older library gives its CI id when shards differ, and nothing when they agree | §5.2 |
| T21 | R | The scanner and the merge reader read the key wherever it sits, and take a value that is not a list of strings as absent | §5.1 |
| T22 | R | The gate over a copied, recorded report gives behaviour verdicts, and does not say they are off | §5.5 |
| T23 | R | Shards' reports imported together are one line with every shard's results, on Actions too; a retry kept under `runs/` is an attempt, one that fails again the same way included, and the line is what `record` writes of the same folder; a merged report beside its shards adds nothing, and is said | §2.4, §5.5 |
| T24 | R, G | An import of a recorded run is a duplicate that names the ledger's id, for each | §2.4 |
| T25 | R | A merge of several runs is not imported, its line names them, the exit is 1 unless all are there; with `--run-id` it is one line | §5.5 |
| T26 | R, G | Two frameworks' runs that ended in one second both go in, from their folders and from their data files alone | §5.5 |
| T27 | G | `import --run-id` uses the id given, whatever the report says and the ledger holds | §5.5 |
| T28 | R, G | The card of a report copied alone, and of a merge of one run, has `run.id` and `run.at`; a merge of two runs has neither; a report that does not say has none; `behaviourHash` does not move | §5.5 |
| T29 | R | The merge's labs page names the run | §5.5 |
| T30 | R | An old report (no key): T1 to T4 and T6 in the new tool, but for the cases of §5.8 | §5.3 |
| T31 | G | A run's own reading, its digest and its ledger line do not change by a byte, a re-run's under Q1 apart | all |
| T32 | G | `history record` of two attempts still writes two lines | §5.7 |
| T33 | R | An import of many reports reads the ledger once per run it appends | §5.9 |
| T34 | R | A re-run's gate exits 1 on a failure its first attempt recorded: sharded, unsharded, both re-run buttons, and when every shard failed the first time | Q1 |
| T35 | G | The next push still reads both attempts, and a failure they share is `failing` there | Q1 |
| T36 | G | `gh:70:1` is no attempt of `gh:7:2`, and a host's `custom:7:1` is none of `custom:7:2` | Q1 |

Three facts change on purpose. Two of `CardCommandTests` hold that a card has no `run.id` without `Run.json` beside the report, which stays
true of a report that does not say its own (T28). One of `QueryHistoryWholeTextTests` pairs a local run's fragment with a CI run's report of
a week later.

**Mutations:** each rule undone in the source, one at a time, and at least one fact has to fail: `RUN_IDENTITY_PLAN.harness/mutations/`, the
table with what caught each. All 97 are caught. The ones that were not at first each got a fact.

**Then:** the core suite whole, the release build of `release.slnf`, the end-to-end suite (the labs page), and the harness.

## 8. Records

- **Wiki, a fault of its own found on the way (READ, RUN).** Since 5.0.0 a run writes `TestRunReport.krkl` by default and no
  `TestRunReport.json`, and the merge workflow still uploads `**/Reports/TestRunReport.json` (`Merging-Parallel-Reports.md:217`). A reader
  who copies it uploads nothing, and the merge stops with `No matching report files found`. The combined upload and the baseline steps name
  the `.json` too (`:236`, `:271`, `:292`), and so does the tagging recipe (`Marking-New-and-Changed-Tests.md:126-128`, which needs
  `CompressTestRunReport = false` or `kronikol decode`). It waited for no release: corrected on both pages on 2026-12-27 (wiki `3786d74`,
  `RUN_IDENTITY_PLAN.harness/wiki-recipe.diff`).
- **Wiki, this plan's.** `Merging-Parallel-Reports.md`: the caveat (`:339-346`) goes, for what a merge reads and why and the case of two
  attempts; the card's `run.id` (`:103-105`). `Cross-Run-History.md`: which runs a run is read against (`:717-723`, now true, with §5.4's
  exceptions), the fragment beside a report (`:751-753`), the gate (`:829`), import (`:911`), and F10's limit under Q1.
  `Querying-Reports.md:1607-1609`, the fragment again. `Generated-Reports.md`: the root-field table (`:373`), the kept-runs section
  (`:548`). `Service-Card.md:46`. `Report-Configuration.md:207`.
- **The history action:** with Q1, its README's limit "A re-run passes on the failure it re-ran" goes, and `gate.sh`'s comment.
- **Tool help:** `kronikol card` says where `run.id` comes from (`CardCommand.cs`); `history import`'s line.
- **Changelog,** with the version and why, the behaviour changes of §6, and how to find a run recorded twice.
- **Kronikol4J:** a ledger line. The port writes its own data file and has no history, so it has no id to write.
- **ROADMAP and PLANS_STATUS** rows. (`HISTORY_ACTION_PLAN.md` Q6 already points here.) **#230** closed with what it did not say.

## 9. Questions for the owner, answered 2026-12-27: every recommendation taken

1. **Should a re-run leave out its own earlier attempts?** Yes. On GitHub Actions it counts them today: attempt 1 fails the gate on a new
   failure, and a re-run passes it with nothing fixed. **Recommended: yes, leave them out,** in every reader. A re-run then says what
   attempt 1 said until the code changes, and the next push reads the failure as already failing, as it does now. Azure DevOps and GitLab
   already read this way. If not, some re-runs will pass and others will not, for reasons nobody could guess (§5.7, which also has the
   cost).
2. **Should the new tool also look for an older library's report by its content,** where its CI metadata gives no id (off CI, GitLab, a
   host's own id; §5.3)? Yes. **Recommended: yes.** The recipes install the newest tool while a suite's packages stay where they are, so without
   it the gate goes on passing regressions there until the library is upgraded too. It is a guess, but one that needs the same second, the
   same scenarios and the same results. It leaves the two cases of §5.8. (On Actions and Azure DevOps old reports go by their CI id as now,
   whatever the answer.)
3. **Ship it as a patch of its own, ahead of the two plans that build on it?** Yes. **Recommended: yes.** #231's second release starts from the
   ids this one adds, and #246's release that prunes the ledger by default needs §5.4's rule for a run with no line; both sessions agree.
   #231's first release (the scenarios of a second process in one job, which a merge loses) touches none of this and can go first or after.

The fourth, asked with the plan's hand-over, was whether the wiki's recipe should be corrected at once: yes, and it is (§8).

**Decided here:** the key's name and that every run writes it; that a merge of several runs is not imported as
one; that a report older than everything the ledger keeps is gated as a first run; that a merged run goes by its newest id where one is
printed.

## 10. For anyone on an earlier release

- **Gate the run's own reports folder,** which has `History.run.json` in it, not the merged report, or gate before recording.
- **Merge before recording.** Where Kronikol detects no CI provider, `WriteHistoryLedger = false` keeps a run from appending its own line,
  so there is a "before".
- **Import with `--run-id`** and the run's own id (from `Run.json`) when it is not from Actions or Azure DevOps; import a sharded run's
  fragments with `history record`, never its reports.
- **On GitHub, do not take a green re-run of a red gate as a fix.** Read the gate of the first attempt.

## 11. The neighbours

- **#231** plans two more keys: `historyRun`, the run's own line in a mergeable file, folded by the merge under the newest of `runIds`, and
  `historySettings`, the history options a run set. The seam, agreed with that session: `MergeableReport.RunIds`, `HistoryRun.Ids`,
  `PriorRuns` taking the run, and §5.6's check, which it reuses. It reads this plan's fragment first, then the file's own line, then §5.3.
  Its first release changes `HistoryFold.Attempts`, which this plan's import uses for reports under `runs/` (a pass run again adds no
  try), and adds three paths to the wiki's merge recipe after §8's correction, for the scenarios of a job's earlier processes.
- **#246** plans the ledger's size, with a release that prunes by default. `PriorRuns` and §5.3 need the id of every line that is kept, as
  #95 does now, and it keeps them. §5.4's rule for a run with no line is what makes its pruning safe: agreed with that session, its release
  does not ship without the rule, whichever plan goes first.

## Appendix A. Harness

[`RUN_IDENTITY_PLAN.harness/README.md`](RUN_IDENTITY_PLAN.harness/README.md).

## Appendix B. Sources

| Fact | Source |
|---|---|
| A job in a re-run can download artifacts of earlier attempts: "By default with no token specified, the action will only be able to download from the current workflow run and any previous run attempts" | GitHub's post on v4 artifacts, github.blog, 2024-02-12, read 2026-12-27 |
| Seen on one public run, 2026-12-27: a re-run of the failed jobs alone still lists the artifact its first attempt made. Seven runs re-run whole list only their last attempt's | `backstage/backstage` run 52145297564 and seven others, `results/github-rerun-artifacts.txt` |
| Two attempts can each hold an artifact of one name: `latest` "In the case of reruns, this can be useful to avoid duplicates", and the download action passes it as true | `actions/toolkit`, `packages/artifact/src/internal/shared/interfaces.ts:78`; `actions/download-artifact`, `src/download-artifact.ts`, read 2026-12-27 |
| "Re-run failed jobs" runs the failed jobs and the jobs that depend on them again | GitHub docs, "Re-running workflows and jobs", read 2026-12-27 |
| `GITHUB_RUN_ID` does not change on a re-run, `GITHUB_RUN_ATTEMPT` does | GitHub docs, variables reference; `CROSS_RUN_HISTORY_PLAN.md` §3.3 |
