# Merge inputs plan: #154

**Written:** 2026-12-27, at 5.35.2 (`main` at `895980fe`). It replaces the draft of 2026-10-19 (at 4.27.0, never on `main`); §13 says what
became of that one. **Status: executed as 5.37.3, 2026-12-28**, on the owner's word of that day ("Go with your recommendations and implement
the plan in full"): every question of §11 at its recommendation, and #154 closed. Sections 1 to 12 are the plan as it was approved. §14 says
what `main` had shipped of it in the meantime, and what the release does that the plan did not say.

Evidence labels: **RUN** (measured here; the output is in the harness), **READ** (in the source, at `895980fe`), **INFERRED** (reasoned from
facts, stated by none). The scripts, their output and the prototype are in
[`MERGE_INPUTS_PLAN.harness/`](MERGE_INPUTS_PLAN.harness/README.md).

Three words are used throughout. A **shard** is one runner's report data file. A **sweep** is what a verb does with a folder it is given: it
looks through every file under it. A **stray** is a file a sweep finds that is no report.

## 1. The answer

1. **The issue is valid, and its headline is already fixed.** A JSON attachment no longer aborts a merge: 5.28.2 made a sweep leave
   `attachments/` alone, while fixing #220, and nobody came back to close #154. RUN: 5.28.1 fails on the issue's example, 5.28.2 merges it.
2. **The rest of it is live.** A `Specifications.json` still aborts the merge of every folder that holds one, which is every run with
   `SpecificationsDataFormat = Json` (RUN, on folders the published 5.35.2 package wrote). So does any JSON file Kronikol did not write.
3. **The cause: a merge has no test for "this file is a report".** It has a list of files that are not, and any JSON file missing from the list is
   fatal. The same failure, with the same message, has been fixed three times by adding a name: in 3.25.3, in 5.21.0 and in 5.28.2.
   `Specifications.json` would be the fourth.
4. **The issue's own suggestion is good, and stops one step short.** It would skip the specifications file by name, and any file that parses and has no
   `features`. On two real checkouts that would have been enough for all 468 strays (RUN). It still aborts on a specifications file with a
   name of its own, which is an option, and on a file that does not parse, such as a log. It leaves the list in place, and the reader's
   own gap with it: a Java merge fragment is read today as a report in which every test passed (§3.3).
5. **This plan gives the merge the missing test.** A file is a report when it has a report's name, or holds what a report holds. Anything else is left, and
   named. **The price is one case that fails today and would then go on:** a plain JSON shard with a name of its own that was lost from its first byte,
   such as an empty file. Nothing tells it from a stray, so the merge names every such file and the merged report says so too (§5.3, Q1).
6. **Two patches do it.** R1 is the merge, and closes #154. R2 is the same fault in `history import --from-ctrf`, `query diff --baseline` and
   `ingest`, with two crashes every sweep shares. Both are built as prototypes, with their facts.

## 2. The issue's claims, today

| Claim | At 5.35.2 |
|---|---|
| A sweep reads every `*.json` but a list of names and folders | Holds. The list is longer: four names, the copies a failed write leaves of them, `*.schema.json`, and the folders `runs/`, `baseline/` and `attachments/` (READ, `MergeCommand.cs:439-516`, `ReportFolders.cs:53-141`). `*.krkl` is swept too, since 4.30.0 |
| The first file that is no report stops the merge with exit 1 | Holds (RUN, C3, C4, C18 to C23) |
| A JSON attachment is such a file | **Fixed in 5.28.2** (RUN, C1 and C2, and on three folders of a real CI run) |
| `Specifications.json` is such a file | Holds. A passing run's fails with advice to turn on `GenerateMergeableData`, which is on (C3). A failing run's is empty, and fails as broken JSON (C4) |
| The workaround is to pass `artifacts/*/TestRunReport.json` | Works in bash only, for plain JSON only. PowerShell and cmd hand the pattern on, and the merge answers `Input not found` (C8). Since 5.0.0 the default file is `TestRunReport.krkl` |
| Suggestion: leave `attachments/` alone | Done |
| Suggestion: skip the specifications file by name | Right for the default name. `YamlSpecificationsFileName` renames it (runs r05 and r06) |
| Suggestion: skip a file that parses and has no `features` | Right for most strays, the `*.deps.json` beside every report in a checkout among them (C18). Not for one that does not parse, nor for a renamed specifications file, which has `features` |

## 3. What is wrong underneath

### 3.1 The rule lists what is not a report

| Release | What was added | Why |
|---|---|---|
| 3.0.41 | `*.schema.json` | with the first merge |
| 3.1.0 | `baseline/` | with the `--baseline` convention |
| **3.25.3** | `History.run.json`, `ctrf-report.json` | **a merge broke on them** |
| 3.27.0 | `runs/`, `Run.json` | with the runs a folder keeps |
| **5.21.0** | `service.json`, and `History.run2.json` and its like | the first with the card, the copies because **a merge broke on them** |
| **5.28.2** | `attachments/` | **a merge broke on it** (this issue) |

No test compares the list with what a run writes, so each gap was found after it had shipped. More are on the way: #153's plan has a merge
write a specifications file beside its report, and the commands in `FLEET_EVIDENCE_PLAN.md` write an `openapi.json` beside a merged one.

### 3.2 It is loud where nothing is lost, and silent where a shard is

A 30-byte settings file costs a merge nothing, and stops it. A shard under a folder of the user's own that happens to be called `runs` or
`baseline` is dropped without a word, and the merge exits 0 with half its input (RUN, C7).

### 3.3 The reader has no such test either

The reader asks a file for `features`, and for `mergeableFormatVersion` or `componentRelationships`. It never asks who wrote it. Kronikol4J's merge
fragments have `features` and `componentRelationships`, and inside them other keys than a shard has. Given two real ones (301 scenarios under 53
feature names), the published 5.35.2 exits 0 and writes a report of **one feature with no name, no durations, and every result Passed**
(RUN). A failing Java test would be reported as a pass. The port's own documentation invites this: it calls the file "consumable by `kronikol merge`"
(READ, `ReportControlOptions.java:18-19`).

### 3.4 Other verbs have the same fault

| Verb | What happens (RUN on 5.35.2) |
|---|---|
| `history import <dir> --from-ctrf` | Stops at the first file that is no JSON, then says `No CTRF document found` beside the document (V1) |
| `query diff --baseline` | Counts a specifications file in `baseline/` as a second report, then says `No baseline to compare against` (V3, a report with a name of its own) |
| `ingest <dir>` | Reads back the `Failures.jsonl` it wrote, and the copies under `runs/`. Each line lands in the next report's diagnostics as malformed (V8) |
| `merge`, `query`, `history record`, `ingest` | Crash with a stack trace on a folder that may not be listed (C11, V5 to V7) |
| `merge` | Crashes with `PathTooLongException` on a link to a folder further up, which pnpm's `node_modules` holds (V9). The other walks are the same .NET call (READ) |

## 4. The options

| | Option | For | Against |
|---|---|---|---|
| a | The issue's, all of it: skip the specifications file by name, and a file that parses and has no `features` | Small. Enough for every stray in two real checkouts. A file that does not parse still fails, so no damaged shard is ever left | Aborts on a renamed specifications file, a log, a settings file with comments. A failing run's renamed specifications file is empty, so the merge aborts just when a run has failed. Keeps the list, and the Java fragment |
| b | Read only `*.krkl` and `*TestRunReport.json`, as `query` does | Simple, and nothing is opened | Leaves a plain JSON shard with a name of its own, which merges today (C5), whole or not |
| c | Take the names from each folder's `Run.json` | Written by the run itself | The wiki's recipe uploads the data file without it. A merge writes none. It lists every output and does not say which is the data file |
| d | Skip whatever the reader refuses | One line | A shard that was cut short is refused too, and would drop out of the merge. The comment in the code warns of exactly this |
| **e** | **A report's name, or a report's content (§5)** | Whatever the reader accepts today still reaches it. A damaged shard still fails, unless both its name and its first bytes are gone. No list | Opens each JSON file that has no report's name. The one case of §5.3 goes on where it failed |

The recommendation is e. If the price in Q1 is too high, a is the fallback, with §5.2's gate added to it.

## 5. R1, a patch: a merge reads what is a report

### 5.1 The rule

A sweep takes a file for a report when either of these is true:

- **Its name says so.** `*.krkl`, or a name ending `TestRunReport.json`: the rule `query` finds a report by. A `.json` beside a `.krkl` of the same name counts too,
  as a run writes its report under one name in either form. Such a file is always read. One that is empty, cut short, or an error page saved by a
  failed download fails the merge, as today.
- **Its content says so** (`MergeableReportReader.WhatItHolds`). The root of the JSON names `mergeableFormatVersion`, or has `features` beside a version
  (`formatVersion`, `kronikolVersion`) or beside `componentRelationships`.

Everything else is left. The folders `runs/`, `baseline/` and `attachments/` are never searched, as now.

Each part of the content test has its reason:

- Every shard Kronikol ever wrote names `mergeableFormatVersion` within its first three keys (READ, at nine tags from 3.0.41, the first with a merge, to
  5.35.2). Damage takes the end of a file, so a shard that was cut is still known by its start, and still fails the merge (C33).
- `features` with a version covers a report written without the mergeable data, which the reader refuses with the right advice, and a shard that was made
  by hand, by another tool, or by one that sorts its keys.
- `features` with `componentRelationships` is what the reader accepts today without a version. Taking it keeps the promise that a sweep leaves no
  file the reader would have read, and hands a Java fragment to §5.2.
- Neither `features` nor a version would do alone. The specifications file has the one. `Run.json`, `service.json` and a `query --json` answer state the
  other (RUN for the files a run and a merge write, READ for the answer).

The test and `ReadFile` open a file through one method, so a UTF-16 file, a byte order mark, zstd and gzip are known to both or to neither. A file
that cannot be opened, or is compressed and does not decode, counts as a report, and the read that follows says which and why.

### 5.2 The reader asks who wrote it

The reader refuses a file that states no version at all: `Not a recognised Kronikol test-run report: it states no version (...)`. Two files reach that line:

- The specifications file, given by name, no longer gets the wrong advice.
- **A Kronikol4J fragment fails the merge**, by name or in a sweep, with a word on which tool merges it. It is somebody's tests, so it is not left
  either: a green report without the Java suite would be no better.

The published schema has required `formatVersion` since 3.1.0, and older shards have `kronikolVersion`, so no shard Kronikol ever wrote is refused. A shard
made by hand that states none merges today and is refused then. One key puts it right, and the message names it.

### 5.3 What it says

```
left 2 files that are no Kronikol report: artifacts/orders/Specifications.json, artifacts/orders/tsconfig.json
left 1 file that holds no JSON, and may be a shard that was damaged: artifacts/payments/Payments.json
```

- **A file that is JSON of another kind** is no shard, whatever happened to it. The first five are named, then `and 7 more`. Each is shown as it was found,
  so with several inputs it is clear whose it is.
- **A file that holds no JSON** might have been one. This is the price named in §1: a plain JSON shard with a name of its own, lost from its first byte, looks
  like a failing run's empty specifications file (C31, C32). So every such file is named, on a line of its own, and **the merged report's diagnostics
  carry the same line**, for whoever reads the report and not the job's log. JSON with comments is read as JSON.
- `skipped 3 files Kronikol writes beside a report (...)` stays, without its last words: "name one explicitly to have it read" led to a refusal.
- **A shard in a folder that is never searched is named when no report stands beside that folder.** Kronikol's own `runs/` stands beside the report
  it belongs to, and what is in it is routine, so nothing is said. Without that neighbour the folder is one of two things: a folder of the user's own
  (`artifacts/runs/payments/TestRunReport.krkl`, C7), or what a run left that died while it was writing. The line says what was left and how
  to include it, and is true of both. A `Run.json` in the folder does not tell them apart, since every downloaded reports folder has one.
- For the same reason `left 12 files under attachments/ ... name one explicitly to merge it` is no longer printed for ordinary attachments. It
  appears today when three real BreakfastProvider folders are merged (RUN).
- With no report at all: `No report to merge: ...`, in place of the advice about `GenerateMergeableData`.
- A pattern with a wildcard in a folder's name says so, and says to pass the folder above it (C8).

### 5.4 Patterns, names and case

A pattern the merge expands itself follows the same rule, so `orders/*` no longer reads the HTML (C9, C10). A file named on the command line is
read and refused for what it is, as today: a typed name that is no report is a mistake worth stopping for. In bash the shell expands the
pattern, so its matches count as named, and `artifacts/*/*.json` still stops at `History.run.json`. The message then names the file.

On Linux, `artifacts/Linux/` and `artifacts/linux/` are two folders. The merge compares paths without case, so today it reads one of the two shards and exits 0
without a word. The prototype reads both (RUN, in a Linux container, `results/linux.txt`).

### 5.5 A duration reads back to the tick

Found on the way, in the same reader, and #152's plan waits for it. A duration is written in seconds and read back with `TimeSpan.FromSeconds`,
which cuts off what the multiplication leaves over. RUN, a million of each: 5.4 to 6.2% come back a tick short, and 0.48% of those under a
second lose another tick when a merged file is read. A copy is known by its duration among other things. So a previous merge left beside its
shards, which the help says is counted once, adds a scenario (C12: 18 where there were 17). Rounding is exact for all three million.

**It needs a second line, in the merger.** A file that 5.35.2 merged holds the short durations. Read exactly, its shards would no longer match it, and
one timed scenario in nineteen would be counted twice, where today nearly none is. So a duration is compared as 5.35.2 read it
(`MergeableReportMerger.Identity`). Files written from then on match exactly, and older ones as well as today (C35, a first merge by 5.35.2 and a
second by the prototype).

### 5.6 What changes for whom

- A sweep or a pattern that met a stray exited 1. It now merges the reports and names the stray. That includes the price of §5.3.
- A Kronikol4J fragment, and a hand-made shard that states no version, were read. They now fail the merge, which names them.
- A merged report's durations are its shards' own, where about one in nineteen was a tick (100 ns) short.
- On Linux, two folders whose names differ in case alone are both read.
- Nothing else in a merged report changes (RUN, `same.py`, on ordinary shards). The merged page is 5.35.2's but for the build's commit id. The merged
  data file differs in the durations alone: on the fixtures, 5.35.2 leaves 2 of 32 a tick short of the shards' own, and the prototype none.
  `service.json` holds that file's hash, so it changes with it.

It is a patch: bug fixes, no option and no public member.

### 5.7 What it costs

A file with a report's name is not opened. Every other JSON file is opened once: 0.2 to 0.4 ms of processor time for a small one, 1.1 s for one of 50 MB, and a
millisecond at most to know a report by its first keys (RUN, `results/cost.txt`). An artifact folder has three or four such files a
shard, so nobody will notice.

The worst case is a whole checkout on Windows, where a virus scanner reads each file the first time anything opens it. With the machine at full load, a
merge of two shards took 9 s; among 1,000 small files written a moment before it took 27 s the first time and 11 s the next (RUN,
`results/sweep-cost.txt`). Until now the merge stopped at the first of them. So the documentation should name the folder with the tests, not the root of
the repository.

## 6. R2, a patch: the other sweeps

- **One walk for every sweep**, `ReportFolders.FilesUnder`. It does not follow a link to a folder it is already in, and enters a folder that
  several links lead to once. It finds the real folder behind a link itself, because .NET reads a relative link from the path it was reached by, and
  pnpm's links are relative. A shard behind a link is still found, and a folder reached both directly and by a link is looked through twice, as today.
- **A folder that may not be listed is one line with its name**, and exit 1 (2 for `query`, where it means no report was found). The merge fails
  rather than going on: one that could not see part of its input cannot say it is whole.
- **`history import --from-ctrf`** leaves a file that is no JSON, names it, and takes the documents after it. One with `ctrf` in its name still fails.
- **`query diff --baseline`** finds the report in `baseline/` by R1's test.
- **`ingest`** leaves `Failures.jsonl` and `history.jsonl`, the two JSON lines files Kronikol writes, wherever a sweep finds them, and says so. Captures in the output
  folder are still read.

It changes no format and adds no option, so it is a patch. It needs R1's test and nothing else.

## 7. Kronikol4J

The port's own merge has the fault in its first form: it reads every `*.json` under a folder, with no exceptions (READ, `MergeCommand.java:75-90` at `4ce0c0c`).
RUN on its current jar, with two real fragments: a stray object is counted as a fragment (`Merged 3 fragment(s)`), and an empty file or a list ends in a
Java stack trace. The fragment states no version, so there is nothing to know one by.

The port's part is therefore three steps: write `kronikolVersion` first in a fragment; leave files that are none, with the old shape still read; and say
`kronikol4j merge` where its documentation says `kronikol merge`. It belongs in the port's tracker. .NET needs nothing from it.

## 8. Tests

Written with the prototype and run against 5.35.2's code as well (`results/red.txt`). Those that pass there are guards: what must stay as it is.

| Release | Facts | What they hold |
|---|---|---|
| R1 | 28 facts, 69 cases, in `MergeReadsWhatIsAReportTests`; 36 cases fail on 5.35.2 | Eleven strays are left and named. Files that hold no JSON are all named, and in the merged report. A shard is read whatever it is called, however it is encoded, and with its keys in any order. A report cut early, a compressed one that does not decode and a file with a report's name that is none all fail the merge. What the reader accepts is never left. A Java fragment fails. Patterns, names, reserved folders, case, the messages, the duration, and a merge by an older version |
| R2 | 11 facts, 16 cases, in `SweepsTests`; 12 cases fail on 5.35.2 | Links back up, links into each other, relative links, a shard behind a link, and the same files as .NET's walk otherwise. A folder that may not be listed, for six commands. The three other verbs |

Each part of the prototype was also broken on purpose, in 31 ways, one at a time (`results/mutants.txt`). All 31 fail a fact. Two did so only once a case had
been added for them: that either version alone tells a report that was written without the mergeable data.

The core suite on both prototypes: 12,753 tests, none failed, 2 skipped (`results/core-suite.txt`), as on `main`. Two earlier runs, stopped
half way on a machine at full load, had three failures in two classes that start shell jobs and Node. Two were time-outs, and the third was not looked into. Both
classes then passed alone, on the prototype and on `main`, and in the full run. The Playwright suite was not run, as
no page changes. The release runs it.

On Linux, in a container, all 85 cases pass but the six that lock a folder with a Windows access rule, which are skipped. Two of them need Linux and run only there.

Two of the facts replace the hand-kept list. One runs the generator with every `Generate...` option on and every data format set to JSON, found by reflection, so that an
output added later is written there too, and asks that a sweep of the folder reads the data file and nothing else. The other does the same for a merge's
own output.

## 9. Documentation

- Wiki (lines at `3786d74`), Merging Parallel Reports: the `<inputs...>` row (line 59) states the rule of §5.1, what a merge says about what it left, and that a pattern
  may have a wildcard in its last part only. A short section shows a checkout: `kronikol merge ./tests`, with the warning that every report under the
  folder is a shard, last week's `bin/Release` included.
- Wiki, Querying Reports (line 86): unchanged by R1. R2 adds the baseline's rule.
- The help of `merge`, and the changelog, which says why the number moved and names the behaviour changes of §5.6.
- Kronikol4J's ledger gets a line for each release.

## 10. The neighbours

- **#152** (the suite a merge drops). A previous merge of two suites swept with its shards counts every scenario twice (C14: 34 for 17). Its session has
  the case and takes it, with the merger's identity, suite and features. §5.5's line in `Identity` stays this plan's, as agreed with it.
- **#231** (a merge that reads a run's earlier processes). It takes the reports under `runs/` itself, after the sweep, so a sweep must go on leaving that
  folder alone. It has a line of its own for a run that died and left kept runs with no report on top. When it ships it takes that case over from §5.3's
  line, so that only one of them speaks. It also takes C13, a previous merge kept in part that keeps all its component calls (its §5.5 and test T10).
- **#153** (`MERGE_AS_ONE_RUN_PLAN.md`: specifications and component diagrams beside a merged report). Where the runs' format is JSON, a merge would write
  `Specifications.json`, blank when a test failed. R1 leaves it, as it leaves a run's own; without R1 a later sweep of that folder aborts, so R1 should
  ship first. Two things follow for that plan. The specifications file must go on stating no version at its root, since `features` beside a version is how
  R1 knows a report. And the list `ResolveInputFiles` returns holds the reports alone after R1, not the files a sweep opened and left.
- **#230**, **#246**: no common code.

## 11. Questions for the owner

1. **May a merge leave a file that is no report, say so, and exit 0, where it failed before?** *Recommended: yes,* with the price of §5.3: a plain JSON shard that has a
   name of its own and arrives empty is named, in the log and in the report, and no longer stops the merge. Since 5.0.0 that takes two options (a report name of its own, and `CompressTestRunReport`
   off) and a damaged file. The alternative is option a of §4, which stops on anything it cannot parse.
2. **Should a Kronikol4J fragment fail the merge?** *Recommended: yes.* Today's answer is a report that says every Java test passed. A repository with both would name
   its .NET folders. Reading the fragments properly would be a feature of its own.
3. **A shard left in a folder of the user's own called `runs`, `baseline` or `attachments`: name it and go on, or fail?** *Recommended: name it.* An
   artifact called `baseline` beside the shards is a plausible layout, and leaving it is right there.
4. **R2 too?** *Recommended: yes, straight after R1.* It is the same fault in verbs the issue does not name.
5. **Wildcards in a folder's name on Windows shells** (`artifacts/*/TestRunReport.krkl`): *recommended: only the message, for now.* Passing the folder does the
   same job, and full patterns would be new input syntax, so a minor.
6. **A comment on #154** saying its example works since 5.28.2: *recommended: one comment, when R1 closes it.*

## 12. Files

| File | R1 | R2 |
|---|---|---|
| `src/Kronikol/Reports/Merge/MergeableReportReader.Recognition.cs` (new) | `WhatItHolds`, and `OpenJson`, taken out of `ReadFile` | |
| `src/Kronikol/Reports/Merge/MergeableReportReader.cs` | `ReadFile` opens through `OpenJson`; `ReadSeconds` | |
| `src/Kronikol/Reports/Merge/MergeableReportReader.Streaming.cs` | the gate of §5.2, first in `Gates.Failure` | |
| `src/Kronikol/Reports/Merge/MergeableReportMerger.cs` | one line in `Identity` (§5.5) | |
| `src/Kronikol/Compression/ReportFileFormat.cs` | `IsCompressed` | |
| `src/Kronikol/Query/QueryCommand.cs` | `WhatASweepFound`, `ReportName`, and `DistinctReports` by it | `ResolveReport`'s walk, `IsBaselineCandidate` |
| `src/Kronikol/Reports/ReportFolders.cs` | `ReservedFolderOf` | `FilesUnder` |
| `src/Kronikol.Tool/MergeCommand.cs` | `ResolveInputFiles`, the messages, the diagnostic, the help | its walk |
| `src/Kronikol.Tool/Commands.cs` | | one catch round every verb |
| `src/Kronikol.Tool/HistoryCommand.cs`, `HistoryCommand.Maintenance.cs`, `IngestCommand.cs` | | their walks, and what each leaves |
| `tests/Kronikol.Tests/Reports/Merge/MergeReadsWhatIsAReportTests.cs`, `tests/Kronikol.Tests/Tool/SweepsTests.cs` (new) | the first | the second |

`ReportFolders.IsWrittenBesideAReport`, the hand-kept list, then decides nothing. It only chooses which line a file is counted in, and a name missing from it
costs a merge nothing.

## 13. Log

**2026-10-19, the draft this replaces.** Two passes at 4.27.0, on the local branch `plan/154-merge-inputs` (worktree `C:/Code/Kronikol-154`, the second
pass uncommitted there). Its diagnosis holds: a sweep has no positive test. What has become of the rest:

| The draft asked for | Now |
|---|---|
| `attachments/` reserved | shipped in 5.28.2 |
| `history record` skipping `baseline/` | shipped in 5.28.2 |
| The Azure DevOps upload including `attachments/` | shipped in 4.28.1 |
| `query` reading a file with a byte order mark | shipped in 4.30.0 |
| Knowing a report by which key comes first | by which keys it has. A shard with its keys in another order merges today, and the draft's test would have dropped it |
| Knowing a Kronikol4J fragment by its file's name | by the reader's own gate: it states no version |
| Naming every report found under `runs/` and `baseline/` | only where no report stands beside the folder, since a run off CI keeps three earlier runs there |
| Dropping a previous merge whose scenarios another file holds | not here: #152 and #231 have two of its causes (§10), and the third is §5.5 |

**2026-12-27, this plan.** Asked by the owner: a critical analysis of #154 and, if it holds, a plan for the underlying problem.

- Every case of the draft was run again on the published 5.35.2, with twenty new ones and nine for the other verbs.
- Real folders, not only made ones: eight written by the published package; three from a BreakfastProvider CI run, whose reports are not mergeable, so the
  merge picked the right three files and refused them for the right reason; a BreakfastProvider checkout, where the published tool announces
  `Merging 43 report file(s)`, none of them a .NET report, and stops at `.claude/settings.json`; and two of its Java fragments.
- Breaking the prototype on purpose showed that a rule kept from the draft, by which key comes first, held nothing the other rules did not. It is gone.
- An independent review of the finished plan and prototype gave ten findings. What it changed: the comparison of durations with a file an older version merged
  (§5.5), which the prototype had broken; the files that hold no JSON (§5.3), which it left with the others; the Java fragment, which it left with exit 0;
  the ingest, which would have ignored captures in its output folder; relative links, case and patterns; and §1 and §4, which had not given the issue's
  last sentence its due.
- The seams with #152, #153 and #231 were agreed with their sessions the same day.
- Not run: the port's fix (§7), macOS, and a machine that is not busy, so no time in the harness is a benchmark.

## 14. Execution, 2026-12-28

**One release, 5.37.3, and not two.** `main` had gone from 5.35.2 to 5.37.0 between the plan and its approval, and three parts of the plan had shipped
with other issues:

- **The one walk of §6, with #218 (5.35.3).** `FolderSweep` reads each folder by where it is, follows a link to a folder that has not been read, and
  tells its caller of a folder it may not list. It is the better one: it takes a report by its own path and not through a link, and `query` goes on
  past a folder it may not list. This plan's `FilesUnder` was dropped.
- **One line for a folder that may not be listed**, with the same release, in `merge`, `ingest`, `export`, `query` and `history record`.
- **The first half of §5.5, with #230 (5.36.5)**: a duration reads back to the tick. Its second half, the comparison with a file an older version
  merged, had not come with it, so 5.36.5 and 5.37.0 did what this plan's review had warned of: a previous merge by an older version, swept with its
  shards, added one scenario in nineteen (RUN, C35 on the published 5.37.0: 18 where there are 17).

What was left of R2 was three fixes, so it shipped with R1.

**What the release does that the plan did not say:**

| Where | What | Why |
|---|---|---|
| §5.3 | A file that a run's `Run.json` lists beside its report is said to be the run's, whatever it is called and even when it is empty. `Specifications.json` is on the list of names as well | A failing run writes that file empty. By the plan's rule the merge would have told of a shard that may be damaged on every red run of a suite with JSON specifications (C4) |
| §5.3 | A report kept under `runs/` is named wherever no report stands beside that folder, a `Run.json` there or not | With the exception for a `Run.json` the merge was silent where a run's own report was missing from an upload |
| §5.3 | A report under one of the three folders that a link leads to has been read, and is not named | #218's walk follows such links |
| §12 | What `ResolveInputFiles` did is a class of its own, `MergeInputs` | It holds what is said of the rest as well as the reports |
| §5.3 | "Not valid JSON" where the plan had "no JSON"; a file that a pattern found is among those only when it is called `.json` | A log and a file that was cut in the middle hold some JSON; and the page beside a report is no damaged shard (C9) |
| §5.1 | JSON of another kind beside a `.krkl` of its name is left. The plan read whatever had that name as the report | A specifications file may be given the report's name. One that is damaged is still read as the report |
| §5.5 | Durations are compared by what is left when nothing more is cut off, and not after one cut | A file merged twice by an older version can be two ticks short; one cut missed 0.5% of the durations under a second (`fixpoint.txt`) |
| §6 | `history import --from-allure` leaves another tool's `*-result.json`, and names the result that is damaged | A list ended the import in an exception, and an object was recorded as a scenario with no name (V12, V13) |
| §6 | `history import --from-ctrf` leaves JSON whose `results` is a list, and takes the documents behind one that was cut | Semgrep writes such a list, and the import ended in an exception (V10); the documents behind a damaged one were not read (V11) |
| §6 | `query diff --baseline` lists the reports when `baseline/` holds several, and falls back to the old rule where it knows none for a report | It said that there was no baseline. A report from before versions were written is still found |
| new | A `durationSeconds` that no duration can have fails the merge with the file's name | Every version ended in an exception |

**The review.** Somebody who had not written the code tried the build beside 5.37.0 and gave twelve findings, seven of them new with this
change. The five that mattered most: a sound shard called `baseline`, found by a pattern, was dropped without a word; damaged files that a pattern
found were called no report of Kronikol's, unless their names held `.json`; a damaged `baseline/` file made the other report there the baseline; a
`Run.json` with half a character in it ended the merge in an exception; and a CTRF document with one test that is none was dropped. What came of it:

| Where | What | Why |
|---|---|---|
| §5.3 | What may be missing is a list of its own, on stderr and in the merged report: a file that is not JSON, a report in a folder that is never searched, an input that held no report or is not there, a run whose `Run.json` lists a report that is not there, the folders a pattern matches | Each was a shard lost with exit 0, and the last three were so in every version. The plan had the first alone in the report |
| §5.3 | Only a file that is called exactly as one of a run's own is said to be it when it is not JSON | `run1.json`, `run2.json`: the second is what the copy of a failed write of `Run.json` is called |
| §5.1 | A list, a text or a number, and JSON with a comment, a mark at its start or more than 1,024 levels, is JSON of another kind | Angular's `tsconfig.json` begins with a comment, and was said to be a shard that may be damaged |
| §5.1 | A report is read though it is called `*.schema.json`, and a schema that is named on the command line is left and said to be | `Orders.Schema` is a name a suite can have |
| §5.1 | Files are looked into four at a time | A sweep of 3,000 new files took 81 s on Windows with a virus scanner; opening one is mostly waiting |
| §6 | `ingest` and `export` leave a file with one of the two names only when no line of it is a capture | A capture called `history.jsonl` was dropped |
| §6 | In `baseline/`, a file that is not JSON stands beside the reports as one that may be the baseline | The other report was compared against without a word |

**Left as they are:** C13 and C14 (#231 and #152), a pattern with a wildcard in a folder's name (Q5: the message only), and the port's own merge (§7), which
is Kronikol4J#5. An input that is not there still leaves the exit at 0. On Windows a file in a folder whose name ends in a full stop, as WSL can make one, cannot be
opened by its path, and stops the merge with its name.

**Checks.** The core suite on Windows (13,833 tests, none failed, 3 skipped), and CI on this change over 5.37.1, 32 jobs, the core suite on Linux as a user and as root, the browser suites and the Release build among them; 5.37.2 shares no source file with it.
