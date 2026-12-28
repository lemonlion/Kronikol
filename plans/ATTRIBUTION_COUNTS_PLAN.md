# Attribution counts plan: #179

**Written:** 2026-12-27, at 5.35.2 (`895980fe`). **Status: executed as 5.37.4, 2026-12-28**, on the owner's word of that day ("Go
with your recommendations and implement the plan in full"). Section 11 is the record. It replaces a draft of 2026-10-19, written at
4.27.0 and never committed, which the harness keeps whole (`2026-10-19/OCTOBER_DRAFT.md`). Section 10 says what this one changes.

Evidence labels: **RUN** (measured here, with its script and output in
[`ATTRIBUTION_COUNTS_PLAN.harness/`](ATTRIBUTION_COUNTS_PLAN.harness/README.md)), **READ** (in the source, `file:line` at
`895980fe`, or in the wiki at `4f39b4c`), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #179). IA is
`src/Kronikol/Ingestion/IngestAttribution.cs` and IP is `src/Kronikol/Ingestion/IngestPipeline.cs`.

A database tap cannot see which test made a call, so an ingest works it out from the times the tests started and ended. Under
`WindowAttributionMode.ExclusiveOnly`, a call made while two tests were running is left without a test, and a line in the run's
diagnostics says how many records that was: `WindowAttribution ExclusiveOnly: N interaction record(s) fell inside more than one
test window and stayed unattributed.` #179 reports that N has been half of what it should be since 4.14.9.

## 0. Summary

**Is the issue right?** Yes, and 5.35.2 still does it. A call is two records, a request and its response. When two tests were
running, both stay without a test and the line counts one. No record is filed wrongly because of it and no diagram changes. The
harm is a wrong number in a place people compare from run to run. Only a program that calls `IngestPipeline.Run` can meet it:
`kronikol ingest` has no option for this mode.

**Is its suggestion enough?** No. It suggests counting the responses as well. That undoes the halving and leaves the line wrong for
a second reason: the number is taken before the wire and span views of a call are merged, so it counts calls that a span then
names. On a simulated run shaped like the issue's, where the right answer is known (RUN, 2.3):

| | The line says | Right answer |
|---|---|---|
| 5.35.2 | 676 | 880 |
| With the issue's suggestion | 1,352 | 880 |
| With this plan | 880 | 880 |

**The underlying problem.** The line describes how the run ended, but its number is added up part of the way through, by a pass that
is judging something else. So it goes wrong each time the steps around it change, and it has twice: 3.22.3 moved the merge ahead of
the two lines beside it and left this one where it was, and 4.14.9 changed which records get judged. The line beside it,
`UnattributedInteractions`, is counted from the records at the end. It came through both changes right, without being touched.

**The fix.** Count this line the same way: from the records, after the merge. That needs one question answered late, "how many tests
were running when this call was made?", so a small internal class (`TestsInFlight`, about 90 lines) answers it for the window pass
and for the line alike. The content-claims pass has the same fault in another form, and splits a call besides. There, a call two
tests claim becomes one call again.

**Found by the review before the release, and fixed with it:** a retried test's window held everything that ran between its attempts,
so two tests looked to be running where one was. That made this number wrong as well, and cost a retried suite some of its calls
(section 11.2).

**What it costs.** One patch release. Nothing public is added or removed, no option changes, and the wording of the line stays. It has
been built and run as a prototype: its 23 new facts pass on it, and 15 of them fail on 5.35.2 (section 6).

## 1. The issue, claim by claim

| Claim (ISSUE) | Verdict | Evidence |
|---|---|---|
| 4.6.0 and 4.14.7 count both halves of a call, and the change came with 4.14.9 | **Right.** 2 up to 4.14.8, 1 from 4.14.9 to 5.35.2 | RUN on nine published versions, 2.1 |
| `ambiguous` only goes up for a record judged on its own timestamp, while `attributed` counts both halves | **Right**, on the same lines today | READ, IA:163-168 and IA:185 |
| So N is the number of calls | **Nearly.** Also counted: a response whose request is not in the capture, and any record with no pair id | RUN, cases a4 and a8 |
| The line disagrees with the `UnattributedInteractions` line beside it | **Right**, and it would still disagree after the suggested fix, because the two are counted at different points | RUN, cases d1 and d2 |
| A real run read 1,076 on 4.6.0 and 538 on 4.26.9, with the same 1,028 records dropped in both | **Consistent, and it shows the second fault.** 538 is half of 1,076. But 48 of those 1,076 "stayed unattributed" and were not dropped, on a host that drops what its taps leave without a test | INFERRED, 2.2. The capture is not on this machine |
| The pass already knows which responses to count | **Right**, with the caveat the issue gives: it stores one `null` for a request two windows held, one no window held, and one with no timestamp | READ, IA:174-179 |
| The claims pass does not have this fault, and counts both halves | **Half right.** It counts 2 when the claim is in the URI, which both halves carry, and 1 when it is in the request's body. It can also file the two halves apart | RUN, cases b1, c1 and c2, 2.4 |

## 2. What was measured

### 2.1 The count, version by version (RUN)

One program, compiled once and run against the `Kronikol.dll` of nine published versions, with 22 cases. Each cell is the
`ExclusiveOnly` number. 4.6.0, 4.14.7 and 4.14.8 agree in every case, and so do 4.14.9, 4.26.9, 4.27.0, 5.0.0, 5.3.0 and 5.35.2.

| Case | Without a test at the end | 4.14.8 | 5.35.2 | This plan |
|---|---|---|---|---|
| a1, three calls while both tests ran | 6 | 6 | 3 | 6 |
| a2, a call answered after one of the tests ended | 2 | 1 | 1 | 2 |
| a3, a call made before any test, answered during both | 2, for another reason | 1 | none | none |
| a4, a response whose request is not in the capture | 1 | 1 | 1 | 1 |
| d1, a call its span names, merged | 0 | 2 | **1** | none |
| d3, a call seen by tap and span, named by neither, merged | 2 | 4 | 2 | 2 |
| e1, three calls, two of them dropped by the host | 6 (4 dropped, 2 left) | 6 | 3 | 6 |

4.14.8 counted merged calls too often as well (d1, d3), and it filed a2's two halves apart, so this plan does not bring its numbers
back. `results/versions/` in the harness has all 22 cases.

### 2.2 The number is taken too early (RUN, READ)

The window pass's number is printed at IP:1128-1130. The duplicate merge, where a wire record can take its span's test, runs at
IP:1141-1142. The host's drop and the unattributed line follow it (IP:1144-1148). So in case d1 the line says a record stayed
unattributed and the whole call is in test `t1`.

All three lines were counted before the merge until 3.22.3 (2026-09-21) moved it ahead of the other two. Its changelog says those two
"counts fall accordingly". It does not mention this one.

An older copy of the issue's host (READ only) turns the merge on and drops every record its two database taps leave without a
test. On such a host the line and the drop should agree, and the issue's run printed 1,076 beside 1,028.
The other 48 are most likely records that a span named in the merge (INFERRED). If so, the right number for that run is 1,028, and the
suggested fix would print 1,076 again.

### 2.3 A run shaped like the issue's, with the truth known (RUN)

102 scenarios on four workers. A Redis tap and a MongoDB tap that cannot name their test. Spans that name it for nine MongoDB calls
in ten. One long scenario that claims every worker's data. The host merges the two views and drops what is left. The truth is counted
from what the host's own predicate is asked about.

| Seed | Records | Truth | 4.6.0 | 5.35.2 | Suggested fix | This plan | Dropped |
|---|---|---|---|---|---|---|---|
| 1 | 4,128 | 944 | 1,468 | 736 | 1,472 | **944** | 944 |
| 2 | 4,214 | 880 | 1,351 | 676 | 1,352 | **880** | 880 |
| 3 | 3,936 | 794 | 1,253 | 627 | 1,254 | **794** | 794 |

"Suggested fix" is this plan's prototype with the line still taken from the pass (mutation M2). On 4.6.0 and 5.35.2 the truth for
seed 1 is 940, because four responses were filed apart from their requests (2.4). How far each number is out depends on how many
calls have a span, so these figures show the direction and are no estimate for any real suite.

### 2.4 The claims pass files a call's halves apart (RUN)

Content claims give a call to the test whose data it names. When two running tests claim a request, it is left for the window pass.
Its response is then judged by itself (IA:312-346), and can go to a test alone:

- **When the response names only one test's data** (b1).
- **When one of the two tests ends between the request and the response.** Only one claimant is then still running. Nothing about the
  data has to be unusual for this. It happened to 4 of 736, 1 of 676 and 1 of 627 contested calls in the three seeds.

The report shows the response as a lone reply in one test, and the request in another test or in none. If the host drops the request,
the response goes with it, although a claim had named its test: on 5.35.2 seed 1 dropped 944 records and only 940 had no test.

The contested line's own number is low for the same reason. Seed 1 reads 1,313 where the contested calls hold 1,472 records.

### 2.5 Who sees these numbers (READ)

The host, in `IngestResult.Diagnostics`; the data file's `diagnostics`, the report's Diagnostics tab and the labs page; and
`kronikol query`, which puts the first message of each kind above its answers. The line is of kind `Other`, so the service card does not count it
(`ServiceCardWriter.cs:73-82`). No other code in the repository reads it or `Ambiguous`.

## 3. Root cause

An ingest works out why a call has no test and then keeps only a number. Three open issues are that one gap:

- **#179:** the number is added up while the pass judges timestamps. A response that stays with its request is never judged, so it is
  never counted. The number is then not revised when a later step names the call.
- **#181:** a host's drop rule is not told why a record has no test, so it cannot tell a test's own call from start-up noise.
- **#180:** the passes' counts are not public, and the claims pass's count is thrown away.

This plan closes #179 and gives #181 what it needs to build on. #180 is a separate, additive change (section 8).

## 4. Options

| | Option | Verdict |
|---|---|---|
| A | Count the responses in the pass (the issue's first suggestion) | Fixes the halving only. Still counts calls a span names: 1,472 where 944 is right |
| B | Say "N call(s) (M records)" (its second) | Same fault, and it changes wording that hosts search for |
| C | Carry an outcome for each record out of the pass (the October draft) | Works, but needs two lists kept in step through a pass that copies records and a merge that replaces them. It also disagreed with the pass where two calls share a pair id |
| **D** | **Work it out when it is needed, from the call's time and the tests' windows** | **Chosen.** Nothing to keep in step. The line is counted like the one beside it, and #181 can ask the same question at the drop |

## 5. Design

The design is the patch: [`prototype/both.patch`](ATTRIBUTION_COUNTS_PLAN.harness/prototype/both.patch) applies to `895980fe`. This
section gives the rules it follows.

### 5.1 `TestsInFlight` (new file, internal)

Built from the capture and the tests' windows. For any record it answers how many tests were running when the record's call was made:
`Untimed`, `None`, `One` or `Several`, and which test when there was one.

- **A call is judged by its request.** A response answers as its request does, wherever the two sit in the files. A response whose
  request is not in the capture answers for itself.
- **It holds times by pair id and no records,** so a record can still be asked about after another step has copied, sorted or merged it.
- **Two requests with one pair id** each answer for themselves, and their responses for the first of them. Nothing can tell which
  response is whose.
- A window holds both its ends, as today. Each instant is worked out once.

### 5.2 The window pass and the line

- Under `ExclusiveOnly` the pass asks `TestsInFlight` for the only test running, in place of `FindExclusive`, which goes. The pass
  files every record as it does today. 400 generated captures in each mode are filed as an independent reading of the rule files
  them (RUN), and a review of the patch looked for a counterexample and found none.
- The public `Ambiguous` counts every record left without a test whose call was made while several were running. Its documentation
  says it counts records, and now it does. `InnermostWins` never leaves such a record, so it stays 0 there.
- The line is counted after the merge and before the drop: records that still need a test, whose call was made while several tests
  were running. It keeps its words and its place, after the contested line and before the dropped one.
- A merged call whose span carries a trace id that is no test's is not counted. The OTLP tap writes the trace id as the test id, so the
  span says whose call it was, and it was not lost to the overlap.

What the four lines count, afterwards:

| Line | Counts |
|---|---|
| `... matched the claims of more than one in-flight test ...` | The records of calls that two running tests claimed, when the claims pass ran |
| `WindowAttribution ExclusiveOnly: ...` | The records with no test after the merge whose call was made while several tests were running |
| `... dropped by DropUnattributed.` | What the host's rule dropped, each with its other half |
| `... could not be attributed to a test.` | What still has no test after that |

So the second is never more than the third and fourth together. It is less when some calls had no test for another reason.

### 5.3 The claims pass

A response whose request two running tests claimed stays with that request and is counted with it. The window pass then judges the call
as one. Under `ExclusiveOnly` both halves stay without a test. Under `InnermostWins` both go to the test that started last.

A response whose request **no** test claimed is still judged on its own content, as today. Whether it should be is an open question of
its own (Q8 in `PHASE_FROM_STEPS_PLAN.md`), and this plan does not answer it.

Where a claimed and an unclaimed request share one pair id, the claimed one decides for their responses. That is today's rule, and a
contested request now counts as a claimed one in it.

### 5.4 One small bug in the same code

A test id of only spaces is counted twice. The ingest reads it as no id and counts the call, and the report's check for calls under
an unknown id counts it again (RUN, g1: 2 records and 1 call). The ingest now makes such an id empty once it has counted it. (The
prototype did so as it read the file, and a host's rule then no longer saw the id as its capturer wrote it: 11.2.) The check itself stays
as it is, since an in-process run has nothing else to report such a call.

### 5.5 What does not change

The wording of every line. Every public signature. Where any record is filed, except a contested call's response. `kronikol ingest`,
which sets neither option, except for 5.4. (That is this section's own design. What the review added, 11.3, files the calls of
retried tests too, and does reach `kronikol ingest --attribute-by-window`.)

One visible effect on history: where a contested request was drawn with no response, it now has one, so the scenario's first comparison
after the upgrade can say its calls changed. That needs claims, and either `InnermostWins`, or `ExclusiveOnly` in a host that neither
folds nor drops what is left, whose unattributed calls are drawn as a scenario of their own. A test that loses a lone reply shows no
change, because history does not count one (READ, `InteractionShape.cs:349-357`; measured in section 11). `behaviourHash` in
`service.json` does move for it, once, unless the host drops what is left (11.2).

**Cost** (RUN, processor time, Release builds, 200,000 records and 2,000 tests, nearly all of it overlapping): the pass takes 1.39 s
where it took 1.23 s under `ExclusiveOnly`, and the same as before under `InnermostWins`.

### 5.6 Beside other work

- **#181** (`UNATTRIBUTED_REASON_PLAN.md`, written by another session) builds on this one, which ships first. The two
  sessions agreed the split on 2026-12-27: `TestsInFlight`, both passes and the contested and `ExclusiveOnly` lines are here; the
  drop's reasons and the wording of the dropped and unattributed lines are there, so this plan's facts read only the number from those
  two. Its own prototype already runs on this patch with no change to a name or a rule (reported by that session). It adds two things
  to these methods: the claims pass also returns which records were contested, and `TestsInFlight` is built when window attribution is
  off too. It also fixes the start-up bug in section 9, which sits in its methods.
- **#240** edits the same two files and shipped first, as 5.37.0. The patch applied on it unchanged, and section 11 has what was run
  again there. **#221** (paused) edits them too, and the patch applies on its working files (RUN, dry run).
- **Kronikol4J** has no ingest, so nothing is ported.

## 6. Tests and proofs

The facts are written: [`facts/AttributionCountsTests.cs`](ATTRIBUTION_COUNTS_PLAN.harness/facts/AttributionCountsTests.cs) goes into
`tests/Kronikol.Tests/Ingestion/` as it is, and was compiled and run there. Of its 23 facts (29 cases), 15 fail on 5.35.2, and the
other eight hold what must not change.

| Group | What it holds |
|---|---|
| The window pass | Both halves counted, whichever comes first in the file and whenever the response arrives. Not counted: a call made outside every test, or with no time. 400 generated captures against an independent reading of the rule, in both modes |
| The lines | The issue's repro reads 2 and 2. A call its span names is not counted, and one seen from both sides is counted once. The line accounts for dropped records too. 25 generated runs, merged and partly dropped, against what the host's rule was asked about. The order of the four lines |
| The claims pass | A contested call stays whole in both modes, also when one of its tests ends before the reply, and is counted whole. A reply whose request nobody claimed is judged as before. 1,500 generated captures against an independent reading |
| 5.4 | An id of only spaces is counted once, and still reported by an in-process run |

**One existing fact changes.** `Under_exclusive_only_a_response_whose_request_two_windows_held_stays_with_it`
(`IngestAttributionTests.cs:184-204`) came with 4.14.9 and asserts the wrong count, 1. It becomes 2, and its comment, which describes
4.14.8, goes.

**Results so far (RUN).**

| Build | The new facts, 29 cases | The suite's 790 ingestion facts |
|---|---|---|
| 5.35.2, unchanged | 19 fail, in 15 facts | all pass |
| With the window pass alone | 7 fail, all of the claims pass's | not run to the end |
| With the whole change | **all pass** | 789 pass. The one that fails is the fact above, which pins the wrong count |

**Mutations.** 17 wrong versions of the change, each caught by at least one fact (`mutations/`). M2 is the issue's own suggestion.

No page changes, so no new Playwright fact is needed. Section 11 has the runs of the release: the facts and the mutations again on
5.37.0, 12,000 generated ingests compared with it, the suites and the Release build.

## 7. Release and records

**One patch**, the next free number at push. Every change is a bug fix and nothing new can be called. A fix that changes a printed
number is still a patch under `CLAUDE.md`, and the changelog says so.

1. In a worktree made from `main` with LF line endings, add the facts file and run it: 15 facts fail. Change the one existing fact.
2. `git apply` the patch. All of them pass.
3. Make the documentation changes below that the patch does not hold.
4. Follow `CLAUDE.md` for the release: the suites, the version in every package, the changelog, the tag.
5. Once nuget.org has it: the wiki, the ledger, and the comment on #179.

| Where | What |
|---|---|
| `CHANGELOG.md` | The three fixes. That the number will differ from an earlier version's for the same capture: about double where no spans are merged. That from 4.14.9 to this release it counted a call once, which 4.14.9's own entry did not say. The history note in 5.5 |
| IA:18-23, IA:119-124, IA:249-257 and IA:276-282 | Documentation, in the patch |
| IP:123-130 (`WindowAttribution`) | "both halves of a call, counted once every step that can name it has run" |
| `IngestCommand.cs:923-926`; wiki `Ingesting-External-Captures.md:283`; `Integration-TcpTap-Extension.md:128` | They say a record goes to the test running "at its timestamp". A response follows its request |
| Wiki `Ingesting-External-Captures.md:519-520` | What the line counts and when, and the versions that counted otherwise |
| Wiki, same page, `:522` | A contested call stays whole |
| Kronikol4J's ledger | One line: nothing to port |
| `PLANS_STATUS.md`, `ROADMAP.md` | This plan's row, and a stage 1 row once it is green-lit |
| #179 | Closed with the comment in Appendix A |

## 8. One question for you

**Q1. Build it, as one patch release?** I recommend yes. The window pass and the claims pass could ship as two, but #181 needs both,
they edit the same methods, and each release costs a full run of the suites. **Answered: yes, 2026-12-28.**

Decided here unless you say otherwise:

- **The line counts records, not calls, and keeps its wording.** Every line beside it counts records, and hosts search for its text.
  What it says is then true of a record's call and not always of the record: a response that arrived after both tests ended is
  counted with its request, though it "fell inside" neither window itself. The contested line reads the same way for a response that
  names no claim. The wiki change says how a response is counted.
- **#180 waits for #181.** It asks for these numbers as public properties, so a host need not search message text. #181's plan proposes
  a public list of reasons, and the counts should use it. Neither plan includes #180, and nothing here depends on it.

## 9. Found on the way, left alone

- **A start-up window whose scenario id is the capturer's fallback id** has its calls dropped by a host's drop rule, though the
  documentation says they never reach it (RUN, `probes/setup-id.cs`; since 5.3.0). With no such rule they are drawn, and counted as
  unattributed (READ, IP:1146). The fix belongs in the drop, and #181's plan takes it. An earlier version of this patch refused such
  a window, which was wrong: a host with no drop rule would have lost a start-up it sees today.
- **A claim found only in a response** (case c3) can still split a call, and so can a capturer that names the test on a response and not
  on its request. The counts stay right when it happens. The first is Q8 of `PHASE_FROM_STEPS_PLAN.md`, still yours to decide.
- **A request with no timestamp** leaves its call without a test, though its response may have a time (case a5). No tap in this
  repository writes one.
- **The contested line and the `ExclusiveOnly` line overlap.** Records in the first are usually in the second as well, so the two must
  not be added up. The wiki change says so.
- **A test killed before its `end` and then retried** still has one window over both attempts (11.3).

## 10. Log

- **2026-10-19:** the first draft, at 4.27.0. It found the early count, the split call and the double count.
- **2026-12-27:** written again at 5.35.2, on "critically analyse the issue ... and create a detailed plan to fix the underlying
  problem". What changed:
  - #180 and #181 were both filed on 2026-10-19 and the draft mentions neither. Read together, the three have one cause (section 3).
  - The draft carried an outcome out of the pass and tracked it through the merge. This plan works it out at the end (option D),
    which agrees with the pass even where two calls share a pair id (the draft printed 4 where the pass counted 3).
  - The draft said only that the early count was older than 4.14.9. The line has stood there since 3.0.49, and has disagreed with the
    two beside it since 3.22.3.
  - New: the simulated run, the call split when a test ends early, the mutations run and not only listed, and the reading of the
    issue's 48 unexplained records.
  - A reviewer given the patch and the source, and none of the reasoning, found no fault in how the window pass files records or in
    what the merge keeps. What it did find is corrected: the start-up fix above, comments the patch had left untrue, a fact that proved
    less than its name, and sentences here that claimed too much.

## 11. The record

### 11.1 The checks

Built on 2026-12-28 on 5.37.0 (`870e20dd`), which had shipped #240 in the same two files that morning. The prototype's patch applied
unchanged, and 11.2 is what changed after it. Everything below is RUN on the released code. 5.37.1 to 5.37.3 went out while it was
being checked. Of its files they touch only `IngestCommand.cs`, in another place.

| Check | Result |
|---|---|
| The facts | 34, of which 24 are in `AttributionCountsTests`, 9 in `IngestAttributionTests` and 1 in `IngestAttemptTests`: 41 cases, of which 28 fail on 5.37.1's code, each at the number or the filing it names. One fact of 4.14.9 pinned the wrong count: it is corrected, and fails there too |
| The 22 cases of 2.1 and the run of 2.3 | 5.37.0 prints what 5.35.2 printed, and the release what the prototype printed |
| The mutations | 26 deliberate breaks of the released code, the plan's 17 among them. The facts catch each; one was at first caught by the comparison alone, and its fact now covers it. The control, the same build with no break on, passes both (`results/facts/mutations-release.txt`) |
| What the change leaves alone | 12,000 generated ingests, each under the same random options on 5.37.0 and on the release, retried tests and attempts that two programs wrote among them (`unchanged/`). Every difference is one this plan names |
| A second reading of the rules | Written in Python from their documentation. For the 5,958 captures that merge nothing it agrees with the release on where every record ends, which are left out, and what the four lines say; for all 12,000 on the contested number; and on the `ExclusiveOnly` number for the 10,979 where it can be told, 1,892 of which 5.37.0 has wrong |
| History (5.5) | As it says, and measured now: `behaviour changed` once on the scenario that gets its response back, nothing on the one that loses a lone reply, and nothing in a host that folds or drops what is left (`results/history/`) |
| The suites | Both before the change was put on 5.37.3. CI (pull request 271): 35 lanes green, Core Tests, Core Tests as root and the Release build among them. On Windows the core suite, 13,883 run: 35 fail and the rest pass. The 35 are the history action's facts, which make git repositories in the Temp folder, and this machine's editor opened each one, held its files and wrote in its config. CI's Windows lane runs the same facts on this code and passes |

Building it added two things to the plan. The wiki had one more place that said a record goes to the test running "at their timestamp",
the row for `--attribute-by-window` in the table of options. And a test id of white space (5.4) has one more effect: a call-tree replay
goes test by test, so the calls under such an id now stand with those under none, and not in a group of their own.

### 11.2 What the review before the release found

The reviewer had the diff, the texts and both libraries, and none of the reasoning. 12,600 random ingests of their own agreed with the
change. Each finding was checked here before it was acted on.

| Finding | What was done |
|---|---|
| **A retried test's window covers everything between its attempts** (5.37.0 too). `BuildWindows` made one window, from the first `start` to the last `end`. A Playwright serial group runs again whole when one of its tests fails, and Jest retries at the end of the file. So with `--attribute-by-window` and one worker, the calls of `a`'s second attempt went to `b`, which had failed and had started later, and were left out with `b`'s first attempt: `a`'s scenario had none. Under `ExclusiveOnly` such a call was counted as made while two tests ran, and one did | Fixed, as the number this plan is about was wrong by it (11.3) |
| The host's rule no longer saw a white-space id as it was written | Fixed (5.4) |
| `AttributeByWindow` read the records where there were no windows | Fixed |
| `behaviourHash` moves, in a host that folds too; the unattributed number can rise; four more sentences of the changelog said more than is so | Corrected, after measuring |
| The wiki's recipe for the TCP tap attributes nothing as written. The tap stamps `unknown`, and without that word `--attribute-by-window` counts only a blank id as none | Corrected (RUN: 0 records without the word, 2 with it) |
| "With one worker the two modes are identical" is not so | It was not, for a retried test. It is now but for a call made in the very instant one test ends and the next begins, and for a test killed before its `end` and then retried. The documentation says when it holds |
| Two calls that share a pair id: both their replies answer for the first | Left. Nothing says which reply is whose. The class's comment now says what the pass does with them |

### 11.3 The windows of a retried test

Each attempt has a window now, and `TestsInFlight` counts tests and not windows. The question is what opens a retry. Every `start` does
not: the reference Playwright reporter and its fixture both write one for the same attempt (#265). The first version of the fix opened one
at a `start` after an `end` by its time, and passed every fact and 12,000 generated captures. Read on the 344 tests files this
repository keeps, real Playwright and Jest runs among them (`retries/real_files.py`), it took three single attempts for two: the
reporter had written both its records by a clock behind the fixture's, so its `end` came before the fixture's `start`. No scenario
would have lost a call, but the time between the two pairs would have belonged to no test. So a retry opens at a `start` that comes after
the last `end` **by its time and in the file**, and all 344 files read right: 17 retried tests, and 96 that two programs wrote.

What that leaves as it was: a test killed before its `end` and then retried still has one window, as nothing but an attempt number
could tell its second `start` from a second writer's. A reporter that runs outside the worker can still write the `end` of a test whose
worker died, so this should be rare (INFERRED).

What is new for a reader: a call made between two attempts, while no test ran, belongs to no test. It was given to the retried test and
left out with its earlier attempts. So no scenario loses a call it had, and such a call is counted and drawn as other traffic outside
every test is.

## Appendix A. The comment that closes #179

> Fixed in 5.37.4: the `ExclusiveOnly` line counts records again, both halves of a call.
>
> Counting the responses was only half of it. The number was also taken before the wire and span views are merged, so it counted
> calls that a span then named. It is now taken from the records after the merge, as the `UnattributedInteractions` line beside
> it is, so it can never be more than what was dropped plus what was left.
>
> Your repro reads 2 and 2. On the run you quote, expect about the 1,028 that were dropped rather than 1,076, if the other 48
> are calls your spans named. For the same capture the number is not comparable with an earlier version's.
>
> The claims pass had a form of this too: a call two tests claim was counted as one or two records depending on where the claim
> was, and its response could be filed apart from its request. Such a call now stays whole. A suite that attributes by claims
> may see `behaviour changed` once, on a scenario that gets its response back.
>
> A review before the release found one more cause, for suites with retries. A retried test had one window, from its first start
> to its last end, so a call another test made between its attempts counted as made while two tests ran. Each attempt has a
> window of its own now. `kronikol ingest --attribute-by-window` files calls by the same windows, so it gains from this too.
>
> What the lines count is in the wiki, under [Attribution without a test
> id](https://github.com/lemonlion/Kronikol/wiki/Ingesting-External-Captures#attribution-without-a-test-id).
