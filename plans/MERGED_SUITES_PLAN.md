# Merged suites plan: #152

**Written:** 2026-12-27, at 5.35.2 (main at `895980fe`). **Status: green-lit in full 2026-12-28, every question of section 12 at its
recommendation. R1 shipped as 5.40.1, #152 closed; R2 as 5.44.0. Complete. The record is section 15, with what was built otherwise than planned.** An
independent review of the plan broke several rules of its first version, each by a run or in the source; the design below has its corrections, and §8 says
which of them the prototype has.

Evidence labels: **RUN** (measured here by a probe in the harness, on the published 5.35.2 or on 5.35.2's own source unless it says
prototype), **READ** (in the source, `file:line` at `895980fe`), **ISSUE** (taken from #152), **PEER** (measured by the session planning a
neighbouring issue, named), **INFERRED** (reasoned from facts, stated by none). Every CI run is simulated: the provider's variables are set
by hand. Wiki lines are at `4f39b4c`. Every RUN line has its probe and its output in
[`MERGED_SUITES_PLAN.harness/`](MERGED_SUITES_PLAN.harness/README.md).

#152 reports that `kronikol merge` keeps no suite when its inputs come from different test projects. Same-named features are folded together,
same-named scenarios share a `stableId`, and `merge --history` finds no project's runs. It suggests carrying each input's suite on its
features, and grouping, computing ids, reading history and showing the suite by it.

The issue is right and so is its suggestion, as far as it goes. It misses two things. The damage is wider than ids: the merged report gives
false verdicts, and its gate fails builds it should pass. And for projects that host their service in the test process the suggestion would
change nothing, because Kronikol finds no suite there to carry (#194). The reporter's projects are probably such: #132, about the same
repository, describes one suite of it that way (INFERRED for the other nine).

## 0. Summary

1. **The issue is valid (RUN).** All four of its points reproduce on 5.35.2, with two real xUnit projects and with simulated ones (§2.1,
   §2.2). The code is as it says, at other line numbers.
2. **The worst of it is a false all-clear (RUN).** A test breaks in one of two projects. That project's own report says `1 broke`. The merged
   report, its `Failures.md` and the job log say `nothing changed (0 runs recorded in the main stream)`.
3. **The gate over a merged report is wrong the other way (RUN).** Every failure in it reads `unknown`, which the gate counts as new. A test
   that has failed for six runs fails the merged gate and passes its own project's. So does a quarantined one: the quarantine names an id
   the merged report no longer has (§2.2).
4. **The page shows two services' tests as one (RUN).** Two tests of one name in one feature are drawn as two rows of one data-driven test,
   headed `1 failed, 1/2 passed`, with nothing to say which row is whose. The second project's feature description, endpoint and source
   file are lost (§2.3).
5. **It depends on how many projects ran (RUN).** Merge one project's report and its ids stay. Add a second project and every id in the file
   changes, so links, quarantines and `diff --baseline` stop matching. A pipeline that tests only what a change affects goes back and
   forth (§2.4).
6. **In most projects that test a service, no suite is found at all (RUN, PEER).** That is #194: under `dotnet test` every VSTest-hosted
   project that references another has `suite: null`. All the inputs then agree on "none", so the merge does not say that anything is
   missing, and it calls two projects' tests "1 scenario(s) ran in more than one shard" (§2.5).
7. **The two issues have an order.** Today those projects' merged history works by accident, since they all share one unnamed suite. Fix
   #194 alone and it goes stale (RUN): nobody records under that suite any more, so every later merge is judged by the runs from before the
   upgrade. A test that has failed for three runs reads `1 broke, passed in gh:1006:1`, on that merge and on each one after it. **#152 has to
   ship before #194 or with it, and #230 before #152 or with it** (§9). Agreed with those sessions.
8. **Root cause (§3):** a report is taken to be one run of one suite, and what is true of a suite is kept once, at the top of the file. A
   merge of several projects has several such facts and one place for them, so it writes none.
9. **The fix is one rule: what belongs to one suite says which (§5).** A feature carries its suite, in the model and in the file. Ids,
   grouping and copies go by it, and every reader reads each suite's scenarios against that suite's runs. One patch release.
10. **A prototype does it (RUN, §8).** In every case where the projects have suites, the merged report, its gate and `query history` say what
    each project's own report says, but for the one thing #230 has to bring. A merge of one project's shards keeps its data file, digest and
    log byte for byte. The first version had nine faults that an independent review found.
11. **A second release, a minor, is optional (§6):** a Suite row among the report's filters. #153 asks for it, since it would also give each
    service its own component diagram.

## 1. The report (ISSUE)

| What #152 says | Verdict |
|---|---|
| A suite is kept only when all inputs share one, and `Feature` has none | Right (READ: `MergeableReportMerger.cs:40-42`) |
| Features are grouped by display name, so two projects' same-named classes become one feature | Right (RUN; READ `:220-259`) |
| Every `stableId` is recomputed without a suite, and a failing and a passing test are listed under one id (`×2`) | Right (RUN) |
| `merge --history` builds the run under the null suite, and no project's runs are found | Right where the projects have suites (RUN). Where they have none, it finds the unnamed suite's runs, which is worse in another way (§2.5) |
| A diagnostic says so | Right, but only where the suites differ. Where none was found nothing says so |
| `SuiteName` is documented as what stops the collision in `kronikol merge` | Right (`ReportConfigurationOptions.cs:36-40`), and the wiki says so too (`Report-Configuration.md:114`). `Merging-Parallel-Reports.md:151-153` calls the opposite "the honest answer" |
| Fix: carry the suite on the features, group by suite and name, compute each id with its own suite, read history per suite, show the suite | Right (§5). It does nothing for inputs that name no suite (§5.6), and the merge is not the only reader that needs it (§5.4) |

## 2. What was measured

### 2.1 Two real projects (RUN)

Two ASP.NET Core services, each with an xUnit v2 project on the published 5.35.2 that hosts it with `WebApplicationFactory`. Both have a
class `MessageHandlerTests` with a test `Handles_the_message`. Three runs of each under one Actions run id a time. In the third, Orders'
test breaks. The first two runs are recorded, and the third is merged (`probes/two-projects`).

| | `SuiteName` set in each project | As shipped, no suite found |
|---|---|---|
| Orders' own report | `1 broke` | `1 broke`, and `this run is partial: 2 scenarios, the last full run had 4` |
| Payments' own report | `nothing changed` | `1 behaviour changed`: `new: Caller>Payments API POST /messages; gone: Caller>Orders API POST /messages`. **False**: it is compared with Orders' test |
| `history record` | One line a project | One line for both, `(no suite)  4 scenarios from 2 shards` |
| The merge | **`nothing changed (0 runs recorded in the main stream)`** | `1 broke` |
| What the merge says of the two projects | `Merged 2 reports from 2 different suites, so the merged report records none` | `1 scenario(s) ran in more than one shard with different results or timings`. **False**: they are two tests |

### 2.2 What reads a merged report of two suites (RUN)

| Reader | 5.35.2 | Each project's own report |
|---|---|---|
| `merge --history`, `Failures.md`, the History tab, the job log | `nothing changed (0 runs recorded)`, and `unknown` beside the failure | `1 broke (against 6 earlier runs on main)` |
| `history gate`, a test failing for six runs | exit 1, `new-failures 1 > 0` | exit 0, `failing since gh:1002:1, 6 runs` |
| `history gate`, a quarantined failure | exit 1, `quarantined: 0` | exit 0, `quarantined: 1` |
| `history import` | One run, `(no suite)`, that no later run of either project reads | |
| A `#sid-` link from a project's `Failures.md`, opened in the merged page | Opens nothing | Opens the scenario |
| `query summary` | One feature, `Message Handler Tests  3 passed, 1 FAILED` | One feature each |
| The merged file left in the folder beside its shards, then merged again | Every scenario twice, 8 for 4. The same over one suite: once, as documented | |

The last row was found by the session planning #154 as well, on larger shards: 34 scenarios for 17 (PEER).

### 2.3 The page (RUN)

Nine projects, each with a class of one name and two tests of the same two names, eighteen tests in all. 5.35.2 draws one feature with two
tests of nine rows each:

![The merged page on 5.35.2: nine services' tests drawn as two](MERGED_SUITES_PLAN.harness/shots/nine-5.35.2.png)

`ParameterGrouper` groups the scenarios of a feature that share a name (`ParameterGrouper.cs:68-84`). Inside one project that is right: they
are rows of one `[Theory]`. In a feature folded from nine projects they are nine tests of nine services, and nothing on the page says which
two failed. The real pair of §2.1 reads `1 failed, 1/2 passed` the same way. An outline that two projects have, of two rows each, becomes
one test of four rows (`outline`). The merged feature keeps the first project's description, endpoint and source file
(`MergeableReportMerger.cs:249-251`) and shows them above the other's scenarios.

### 2.4 The number of projects decides the ids (RUN)

| What was merged | Ids of Orders' two scenarios |
|---|---|
| Orders alone | `42edaae9eeadea72`, `67141ab787b69515`, as in its own report |
| Orders and Payments | `73c0340d1133f653` (Payments' too), `409b80309d067a3d` |

So a baseline kept from yesterday's merge of both cannot be read by today's merge of one: `Cannot match scenarios: no stableId is shared by
the two reports`, exit 2. The wiki's recipe for a baseline (`Merging-Parallel-Reports.md:251-296`) promotes the merged file.

### 2.5 Inputs without a suite (RUN, PEER)

The suite is taken from the only `*.deps.json` in the output folder (`RunSuite.cs:51-54`). A project that references another has two, and
under VSTest the fallback is `testhost`, which is no name. #194's session measured the shipped templates with one project reference
(PEER): the five that VSTest hosts (xUnit v2, NUnit, MSTest, LightBDD.xUnit2, ReqNRoll.xUnit2) record no suite, and the xUnit v3 and TUnit
families always find theirs.

- **None of the inputs has one.** The merge cannot tell two projects from two shards. Same-named features and scenarios fold as in §2.3,
  and no diagnostic says why.
- **One has and one has not.** The merged run is read under the null suite, which holds the unnamed project's runs. So Orders' failing test
  is judged against **Payments'** history: `1 broke, 2 new`, where Orders' own line happens to be `1 broke` too (`one-null`).
- **The ledger itself can lose a failure (PEER).** #194's session ran the two projects of §2.1 against one ledger that each process writes
  itself, under one CI run id. Payments' passing test was laid over Orders' failing one of the same name, as a retry that passed
  (`P`, attempt 2). No merge can put that right.
- **Suites that are found later leave the merge behind (RUN, `upgrade`; found by #194's session).** Six runs recorded with no suite, then a
  suite for each project, and a test that fails from the seventh run on. At the ninth, that project's own report says `1 always failing`. The
  merge says `1 broke (against 6 earlier runs on main)`, `passed in gh:1006:1`, and its gate fails. Where a ledger holds no unnamed lines it
  says `0 runs recorded`, as in §2.1.

### 2.6 Found on the way

- **The flag that looks like a way round makes it worse (RUN).** `query history --suite Orders.Tests` over the merged report answers `4 new
  (against 6 earlier runs on main)`, exit 0: the runs are Orders' and the ids are nobody's. A suite that does not exist is taken without a
  word.
- **A party's kind is lost the same way (RUN).** Projects that stub each other's services and declare their parties (#190) get a
  `PartyDisagreement` for each service, on every merge: Orders says `Orders API` is under test, and Payments says it is a double. Both are
  right, and the merged report says neither. #153's plan takes this one.
- **`SuiteName = ""`** is documented to give unscoped ids, and is read as "not set" (READ: `RunSuite.cs:39`). #194's plan takes it.

## 3. Root cause (READ)

`ScenarioStableId` hashes the suite with the feature and the scenario (`ScenarioStableId.cs:44-45`), and the ledger keeps its runs suite by
suite (`HistoryLedger.cs:78-83`). So a scenario is known across runs by its suite. But the suite is not on the scenario, nor on its
feature. It is one key at the root of the file, because a report was always one run of one test project.

`merge` was built for shards of one suite, and there one key is enough. When suites were added in 3.1.0, a merge of different ones had to
write something in that key, and null was chosen with a reason: "inventing one would re-key every scenario to a suite half of them never
belonged to" (`b74236e1`). That is true of one key. What was not considered is that the key is in the wrong place for such a report.

Everything else follows from the lost key. The merge does know whose each scenario is while it works: `Identity` takes
`report.Suite`, so two suites' scenarios are told apart when copies are dropped (`:322`, `:499`). It forgets when it writes.

The same shape shows elsewhere in the merge. What the inputs do not agree on is left out: the environment, the service id, the shape
templates, a party's kind. For shards of one suite a disagreement is a fault to report. For several projects it is the normal case.

## 4. Options

| | Option | For | Against |
|---|---|---|---|
| (a) | Refuse to merge different suites | Honest, and small | Takes away what teams do today, and what the issue wants |
| (b) | Put the suite's name in front of each feature's name while merging | No new key, and every reader shows it | A display name as identity is the fault itself. Ids, the ledger's `(feature, name)` pairs for renames, `--feature` and titles all change with it, and a merge of a merge does it twice |
| (c) | A page that links each project's report, and no merged report | Each report stays as its run wrote it | Not one search, one timeline, one file to query. A team can do it today |
| (d) | Carry the ids alone (#231's first release) | Small, planned, and right for links, diffs and quarantines | Features still fold, history is still read under no suite, and nobody sees whose a feature is |
| (e) | A list of suites at the root of the file, features pointing into it | A place for every per-suite fact | Two places to keep in step, for one value that is needed now. An older tool gains nothing from it |
| (f) | A tag per suite | The Tags filter works at once | A tag is the user's own. It would be in every tag count, badge and export |
| **(g)** | **The suite on each feature, written only where a report holds several** | One key where identity is, one rule for others to follow (§5.1), no change to any other report | Every reader of the root key has to look at the feature first |

The issue's own suggestion is (g). For the history alone there is another way: `merge --history` still holds its inputs, and could build each
suite's run from them, with its own CI metadata, templates and calls of no scenario. It does nothing for a reader of the merged file, the gate
first of all, so it is no substitute. #231's second release does it for both, by carrying each input's line in the file.

## 5. R1, a patch: a feature says whose it is

### 5.1 The rule, the model and the file

**What belongs to one suite says which, under the name the root uses. The root says it only when all of it agrees.** A root value stays
exactly what it is now, so a report of one suite keeps its bytes.

- `Feature.Suite`, internal, null in every report of one suite.
- `ScenarioStableId.For(suite, feature, scenario)` uses the feature's suite where there is one, else the report's. Every id in the HTML, the
  data file, the digest, the pointer, the labs page and the history goes through it. Two callers pass a feature's key as text and take the
  suite beside it: the timeline (`ReportGenerator.cs:2337`) and the data-driven tables (`:3754`, `:3935`, `:4044`, through one parameter).
- The data file: `"suite": "Orders.Api.Tests"` on a feature, right after its `name`, only where the report holds several suites. The schema
  describes it.

**A trap for whoever adds a key here:** the merge's reader keeps only the feature members it lists (`MergeableReportReader.Streaming.cs:53-56`)
and drops others without a word. The first prototype wrote the key and lost it on the next merge.

The rule is agreed with the neighbours: #153 puts the same `suite` on a component relationship, and #231's second release writes its
history lines as a list, one a suite.

### 5.2 The merge

1. **Before anything is compared**, each feature is given its report's suite, unless it names its own (a merged file's do).
2. **Copies, runtime ids and overlaps** go by the feature's suite. So a merged file is matched to its shards, and a merge of a merge counts
   each scenario once. All but a few: a duration can lose a tick each time a file is read, and a copy is known by its duration. #154's plan
   repairs that (PEER: 0.48% of durations under a second lose one between a merged file and its shard).
3. **Features are grouped by suite, then by name.** The pairing of names a lane made (`nameGenerated`, 5.18.0) stays inside a suite.
4. **Order:** by name, as every writer and the `sN` addresses sort, then by suite.
5. **At the end**, if one suite holds every feature, it goes back to the report and off the features. A merge of one suite's shards is
   written byte for byte as now.

**A merged file an older version wrote** from several suites has none, and says so in its diagnostics (`Merged N reports from M different
suites, so the merged report records none`, the same words from 3.6.0 to 5.35.2). Its scenarios are matched to the shards' without a suite,
with a margin of two ticks for what it lost, and the shards' are kept. The diagnostic is what tells such a file from a project that names no
suite, so two projects' `Health / returns 200` are never taken for one.

Where such a file held an unnamed project's scenarios too, a copy is looked for among the named and the unnamed together. A file merged by
3.1.0 to 3.5.1 lost the suites without saying so, and is still counted twice.

The diagnostic itself goes, since nothing is lost any more. The merge prints what it found, after the list of files, where the inputs are of
several suites:

```
2 suites: Orders.Api.Tests (2 scenarios), Payments.Api.Tests (2 scenarios)
```

### 5.3 Ids

They come out right by §5.1 alone, computed under each feature's own suite. If #231's first release has shipped, the reader carries each
file's ids and there is nothing left to compute. Either can go first, and the tests here hold for both.

### 5.4 History: each suite against its own runs

A report of several suites is several runs. One new internal type, `HistorySuites`, takes a report's scenarios suite by suite, has
`HistoryAnalyzer.Analyse` read each part against that suite's runs and no other's, and puts the readings together in the report's order. A
report whose features all name a suite never reads the unnamed suite's lines. The analyzer and
the ledger do not change, so what the neighbours plan inside them (#194's bridge, #246's pruning) works here unasked. #230's rule needs one
thing set for each suite, below.

| Reader | Today | With R1 |
|---|---|---|
| `merge --history`: the History tab, the labs page, `Failures.md`, the pointer | One run under no suite | A run a suite |
| `history gate` | The same | The same. A suite with too few runs holds back its own statistical verdicts and nobody else's. Behaviour verdicts stay off, as over any merged report, until #231's second release gives such a file its lines |
| `query history`, `query failures` | The same | The same. `--suite NAME` reads one suite of the report. `--run` needs it, and says so |
| `history import` | One line under no suite | A line a suite, where the file holds one run id, as on CI. A merge of several runs is refused, by #230's rule |

**A scenario's reading is asked for by its row in the report,** and only `HistorySuites` answers. Today's callers look at a position first and
at the first holder of the id after that. Over one suite out of several the positions are not the report's, and an id that two rows share
then answers for the wrong one: a gate passed a new failure (RUN, review), and `query history sN --calls` listed another project's calls.
So a reading of one suite keeps the report's addresses, and a row's run, position and calls come from its own suite.

**Whose line is the run's own: #230's rule, a suite at a time.** The file's `runIds` hold every input's id, and a suite's own lines are those of
that suite with one of them. One thing R1 sets itself, for each suite: its history ends at the newest of the ids **that suite** has a line of,
found by walking `runIds` from the end. The newest id of all can be another suite's, off CI, and would end nothing. A suite with a line of none
takes the newest. R1 cannot do without the rule. Where a project's line is already recorded under another id than the merge works out
(off CI at the defaults, where each process records its own; with a `HistoryRunId`; after an Actions job was run again), the merge would take
the run for its own past: `1 still failing` of a test that has just broken, and a gate that exits 0. 5.35.2 exits 1 there, because it finds
no history at all (RUN, review).

**`--suite`** names one suite of the report. A suite the report does not hold is refused, exit 2, with those it does, also where the report is of
one suite: today `--suite Orders.Tests` over a merge that happens to hold Payments alone judges Payments' scenarios by Orders' runs. Only a
report that names no suite takes the flag as the suite to look under, which is what its help says.

**The reading of the whole:** counts are added up. The one line says `1 broke (2 suites, each against 6 earlier runs on main)`, or `against 0
to 50 earlier runs each`. Below it come the suites, a line each, as each suite's own report says it. The trend charts sum the suites'
runs that share an id, as the jobs of one CI run do. A run is drawn as partial where a suite that had been recorded before it is missing: a
tenth project does not dim the fifty runs from before it existed. What counts is the suites, not the lines, since a ledger merged by git can
hold a line twice. Where no two suites share an id, as off CI, there is no run of the whole to draw and no chart.

What is said of a whole run is said of the suite it is true of: that it is partial and of how many, that the machine had a bad day
(`degraded`), and the hint for the next command, which carries `--suite` where it carries `--run`.

**Calls of no scenario** cannot be given to a suite after a merge, so they are in no suite's run. A run's own line counts the services seen
only in them, so a merge can miss a new dependency there. It cannot invent one.

### 5.5 What a reader sees

Only in a report of several suites. The one exception is a `--json` row, which carries `suite` in every report, so that a program need not
know which kind it reads.

| Where | What |
|---|---|
| A feature's heading, its row in the Summary table, the failure clusters, search results | The suite, muted, beside the name |
| The search box's own lists (`report-search-ui-script.js:87`) | "Jump to" and the `feature:` words name the suite, or nine projects give three identical rows. "Search in this feature" searches that one |
| The timeline | The feature and suite in the tooltip, where the scenario's name is |
| The History tab and the labs page | A table of the suites, and the suite beside each scenario |
| Export as CSV | A `Suite` column |
| `Failures.md`, the pointer, `CiSummary.md` | `Message Handler Tests › Handles the message (Orders.Api.Tests)` |
| `Failures.jsonl`, `query … --json` | A `suite` member on each row |
| `query summary`, `scenarios`, `failures`, `steps`, `history`, `sizes`, `grep`; the gate's lists; `diff`'s rows; the lists a command prints when an address fits several scenarios | `[Orders.Api.Tests]` after the name. `summary` lists a feature once a suite |
| `kronikol ctrf` | `suite` is `Message Handler Tests (Orders.Api.Tests)`. It is the feature's name today, so a CTRF viewer would put two projects' tests together |
| The skill's `query.py` | The rows the tool prints |
| `query diff` | Where a whole suite of the old report is not in the new one, a line says so before the list of what is gone. The refusal of a pair that cannot be matched is made suite by suite (§5.7) |

**The search box does not look in the label.** `orders` would then find every scenario of `Orders.Api.Tests`, whatever it is about. R2 has a
word for it.

The styles are a sheet of their own, sent with such a report alone, as the warm-up's are. The CSV, the search results and the search box's
lists are written by scripts every page carries, so those three gain a few lines in every page. Nothing a reader of one suite's report sees
changes, and its data file, digest and text outputs keep their bytes.

The nine projects of §2.3 with the prototype, the features and the History tab:

![The features of the same merge with the prototype](MERGED_SUITES_PLAN.harness/shots/nine-prototype.png)

![Its History tab](MERGED_SUITES_PLAN.harness/shots/nine-prototype-history.png)

### 5.6 Inputs that name no suite

The merge cannot know what a file does not say, and it does not guess. A folder's name would be the only clue, and a sharded run's folders
have names too. What changes is that it says so:

- **Some name one and some do not:** the unnamed ones are one unnamed suite. Their ids stay unscoped, and they are read against the runs
  recorded without a suite, and no longer mixed with a named project's. A diagnostic names the reports and `SuiteName`, each by its
  place among those given. (Today's diagnostics number what is left once a report supplied twice has been dropped.)
- **None does, and two of them hold the same scenario:** with different results, the diagnostic for overlapping shards adds the other reading,
  that they are different projects. With the same result and no time, as two skipped tests of one name have, the second is dropped as a copy,
  today as after R1, and that diagnostic adds it too.

The real answer is #194, which finds the suite. Until then one line in each project does it (§13).

**What does not change for them:** two unnamed projects still fold into one another, in the report and in the ledger. And a project that is
still unnamed is read against every unnamed line, those from when its neighbours were unnamed too included: in `upgrade-mixed` Payments' test,
which never failed, is said to have failed 4 times of 9, which were Orders'. Its own report says the same (RUN). R1 cannot fix either, and its
changelog says so. #194 cannot fix the second for a project that stays unnamed, as one on an older package does, and lists it as a limit too.

### 5.7 Files and tools of other versions

| | |
|---|---|
| 5.35.2's shards, this release's tool | Right: a shard has its suite at the root |
| 5.35.2's merged file among its shards, this release's tool | Counted once (§5.2) |
| This release's merged file, 5.35.2's `query` and gate | Lists it, with the right ids. Its history verbs read no suite, as they do now |
| This release's merged file, 5.35.2's `merge` | Ignores the key and computes unscoped ids, as it does now, so a shard given beside it is counted twice |
| A merged baseline from before the upgrade | Its ids are the old ones, so the first `diff` against it exits 2, once, naming the suites of the new one. Where one project named no suite its ids still match, and a refusal for the whole pair would not come: the named project's regression would stand under New (RUN, review). So the refusal is made for each suite whose names match and whose ids do not |
| An id quarantined from a merged report | Was an unscoped one. It has to be quarantined again, by the project's own id |

## 6. R2, a minor: a filter by suite

A label tells a reader whose a feature is. It does not let them see one service's tests, and in a report of nine projects sorted by name
that is the next thing they want. The filter card gets a **Suite** row, only where the report holds several.

- **Chips, one a suite,** with its number of scenarios. A click shows that suite, and a second chip adds another. A scenario has one suite,
  so the row needs none of the Tags row's ANY/ALL, nor a third state.
- **In the address** as `suites=`, so a filtered view can be linked, and Back works as for the other rows.
- **In the search box,** `suite:orders`, beside `feature:` and `tag:`.
- **In the Features tab's Sort,** `Suite`, which puts each project's features together.
- **`--suite NAME`** on the query verbs that list scenarios, as `--feature` is now.

It also answers #153's first wish, a diagram per project. Since 5.0.0 the Components tab's Filtered view draws only the connections the shown
scenarios made. #153's session tried it on 5.35.2 with a tag per project in place of the suite: one chip draws that project's own 5
components and 4 connections (PEER). The counts on the connections stay the whole run's, and the page says so.

It is new for a reader to use, so it is a minor. R1 is complete without it.

## 7. What stays as it is

- **The component diagram, and the outputs a merge does not write.** #153.
- **Which files a folder sweep takes in.** #154.
- **Two projects given one `SuiteName`** are one suite, and fold. A shared options class that sets a constant does this by accident; the docs
  will say so.
- **One project's shards that were given a suite each,** as `SuiteName`'s own documentation offers for jobs "that should stay distinguishable",
  stay apart: a class split over two of them is one card today and two after R1 (RUN, review). That is what was asked for, and the
  documentation will say what it costs in a merge.
- **One suite run on two systems or frameworks** is one suite with overlapping shards. #231 and #246 plan what tells its legs apart.
- **Two classes of one name in one project,** in different namespaces, are one feature, as `Feature.SourceFile`'s remarks say. The same root
  cause one level down, and a change to every report rather than to merged ones. Not planned here.
- **The environment, service id and shape templates** are left out where the suites differ, as now. The history does not need them: a run is
  bridged to the rules of the window it is read against (5.19.0).
- **A party's kind** where one project tests what another stubs (§2.6). #153 carries it.

## 8. The prototype

`prototype/r1.diff` in the harness, on `895980fe`, never in `src/`.

| Measured (RUN) | 5.35.2 | Prototype |
|---|---|---|
| The two real projects of §2.1, with a suite each | One feature of four scenarios; `nothing changed` | Two features; `1 broke (2 suites, each against 2 earlier runs on main)`. In Chromium each project's own link opens its own test |
| A test failing for six runs, a quarantined one: the merged gate (`standing`, `quarantine`) | exit 1, exit 1 | exit 0, exit 0, as each project's gate |
| Nine projects, seven runs: one test breaks, one has failed for five runs, one project is new (`nine`) | `nothing changed (0 runs recorded)`; the gate trips on two | `1 broke, 1 still failing (9 suites, against 2 to 6 earlier runs each on main)`; the gate trips on the new one alone and names its suite |
| Another call in one project (`behaviour`) | Not seen | `1 behaviour changed`, as its own report |
| A project's own route templates beside one without (`templates`) | Not read | No false change |
| Each suite in two shards (`shards`); off CI (`off-ci`); merged after the run was recorded (`after-record`) | `nothing changed` in each | `1 broke` in each |
| One project named, one not (`one-null`) | Orders judged by Payments' runs, `1 broke, 2 new` | Each by its own, `1 broke` |
| Six runs with no suite, then one each; a test fails for the third time (`upgrade`) | `1 broke, passed in gh:1006:1`; the gate exits 1 | `1 always failing (2 suites, each against 2 earlier runs on main)`; the gate exits 0, as the project's own |
| A merged file beside its shards (`remerge`), also one that 5.35.2 wrote, given first or last (`old-merge`) | 8 scenarios for 4 | 4 |
| One project merged alone and with another (`one-more`) | Other ids; `diff` refuses, exit 2 | The same ids; `diff` answers and names the suite that is missing |
| Description, endpoint, source file, tags (`fields`) | The first project's | Each its own |
| An outline of two rows in each project (`outline`) | One test of four rows | Two tests of two rows |
| `history import` of a merged file (`import`) | One line, `(no suite)` | A line a project |
| No project named (`null-suites`) | §2.5 | The same, and the diagnostic gives both readings |
| A merge of one project's shards, and of a shard given twice (`one-suite-bytes.txt`) | | The data file, `Failures.md`, `Failures.jsonl`, `CiSummary.md`, `service.json`, the instruction files and the job log: the same bytes. The page: ten lines, in two of the scripts of §5.5. The schema: its new key |
| Files and tools of the two versions (`versions.txt`) | | §5.7, each row run |
| The repository's core suite, on the prototype before its last round (`repository-suite-prototype.txt`) | | 12,753 run, 4 failed: two on purpose (§10), and two slips of the prototype, changed since and not run again. 65 skipped, most because the copy it ran in is no git checkout |

**What the review found, on the prototype's last round** (`results/review-*.txt`, its cases in `probes/review`):

| Fault of the first version | Now |
|---|---|
| `gate --suite` passed a new failure where two rows share an id | exit 1, as the whole gate |
| `history sN --calls` listed another project's calls | The scenario's own |
| `--suite Orders.Tests` over a merge of Payments alone judged Payments by Orders' runs | Refused, exit 2 |
| An old baseline with an unnamed project in it: a regression listed under New, exit 0 | Refused, exit 2, naming the suite |
| An old merge with a skipped test in a named and an unnamed project: 5 scenarios for 4 | 4, given first or last |
| `partial` and `degraded` said of the whole, or lost | Said of the suite |
| Where the run was recorded under another id: `1 still failing`, the gate exits 0 | **The same.** This is #230's rule, and why it goes first (§9) |

**Where it falls short of this design:** no tests and no documentation of its own. It has no own-line rule (#230). Not said yet: the suite in the
search box's lists, in `diff`'s rows, in the lists for an ambiguous address and in `query.py`; `--suite` in the `next: history --run` hint; the
second reading of a copy that two unnamed projects make; and `query history s0 --suite X`, where `s0` is another suite's, answers as if the ledger
were wrong.

## 9. Releases

| | Steps | Bump |
|---|---|---|
| **R1** | S1 the rule, the model, the reader and the writer (§5.1). S2 the merge (§5.2). S3 history by suite, for all five readers (§5.4). S4 what a reader sees (§5.5), the page first. S5 the records of §11 | Patch |
| **R2** | S1 the row, its key and its search word. S2 the sort. S3 `--suite` on the listing verbs. S4 records | Minor |

R1 is a patch because it repairs what `SuiteName` was documented to do, and there is nothing new to call. The data file gains one key, as it
did in the patches 5.2.6 (`notATest`), 5.4.3 (`keyedByOutline`) and 5.9.1 (`stableIdName`).

**Order with the neighbours: #230, then R1, then #194,** or any of them together.

- **#230 before R1,** because R1 gives a merge of several suites a history, and without #230's rule that history can hold the run itself (§5.4).
  #230 is green-lit and being built.
- **R1 before #194,** because #194 gives projects that share the unnamed suite one each, and without R1 a merge of them goes on reading the
  lines they no longer write (§0.7). #194's plan calls it a hard precondition.
- #231's first release starts to merge another project's report left in the same folder, and so makes such merges more common. #153 builds on
  R1's key.

**What R1's changelog calls out:**

- Ids in a merged report of several suites change once, to the ids each project's own report has. A diff against an older merged baseline is
  refused once, and an id quarantined from a merged report has to be quarantined again.
- `history gate` over such a report can change its answer. It passes a failure that is not new, and with `--fail-on` it can now trip on a
  flaky test or a slower one, which it never could.
- Two projects' same-named features are two, so the report's feature count can go up. So are the halves of a feature split over shards that
  were each given a `SuiteName` of their own.
- `--suite` with a suite the report does not hold is refused, where it was taken without a word.

## 10. Tests (red first, on 5.35.2)

Those marked * pass today and must go on passing. Merge facts use shards written by the library, as `MergedRunHistoryTests` and
`ShardPartialTests` do. UI facts are Playwright, on files on disk.

| # | Fact | Holds |
|---|---|---|
| T1 | Two suites with one feature and one scenario name: two features, each with its suite, and each scenario has the id its own report has, in the data file, the HTML, `Failures.md`, `Failures.jsonl`, the pointer and the labs page | §5.1 |
| T2 | *Two shards of one suite, with and without a suite: every file of the merge is byte for byte 5.35.2's, but for the version, the schema's new key and the scripts of §5.5. An ordinary run's files too | §5.2, §5.5 |
| T3 | The key is written and read: a merge of a merge and a shard equals a merge of the three; the merge's output left among its shards changes nothing, in either order | §5.1, §5.2 |
| T4 | Each suite in two shards: a feature split over its shards is one, and the other suite's is another | §5.2 |
| T5 | A merged file written by 5.35.2 (a checked-in fixture, with a duration that lost its ticks), beside its shards, given first and last: counted once, also where it holds an unnamed project with a skipped test of the same name. One whose results differ from its shards': both kept. A project that names no suite with a scenario equal in name, result and duration to a named one's: both kept | §5.2 |
| T6 | Description, endpoint, source file and tags stay with their own feature. `nameGenerated` pairs names inside a suite and never across | §5.2 |
| T7 | A plain test of one name in each project is two cards, and an outline each has is two tables | §2.3 |
| T8 | One feature order for all: the page, the data file, the digest and the history agree on every `sN`, with suites given in either order | §5.2 |
| T9 | The merge's line for each suite is that suite's own line: broke, fixed, failing, flaky, slower, behaviour changed, absent, new, and a new dependency (a theory over the verdicts, each in one suite while the other is quiet) | §5.4 |
| T10 | The gate: passes a standing and a quarantined failure, trips on a new one and names its suite; a cold suite holds back only its own flaky and slower; `--suite` judges one, its pass rate included, and gives each of its rows the verdict the whole gate gives it, with an id two rows share, of which the second fails, and with the suite standing second in the report | §5.4 |
| T11 | `query history` and `query failures` as T9. `--suite` of the report, `--suite` of nobody (exit 2, naming those there are), `--run` without `--suite` (exit 2), and every `next:` hint runs as printed. `--calls` lists the scenario's own calls. Over a report of one suite, `--suite` of another: exit 2 | §5.4 |
| T12 | `history import`: a line a suite, and a second import finds each there. Several run ids: refused, naming them | §5.4 |
| T13 | The merge, the gate and the query, read after the run was recorded, read as before it: on Actions, off CI with each process recording its own line, with a `HistoryRunId`, and with one project's job run again as attempt 2, in both orders of the files | §5.4 |
| T14 | Suites with different `HistoryShapeTemplates`: neither reads a change that is only a template's | §5.4 |
| T15 | The trend: runs that share an id are summed; one without a suite that was recorded before it is partial, also where another suite's line is there twice; the runs before a new suite's first are whole; off CI no chart | §5.4 |
| T23 | One suite partial and the other whole, one degraded and the other not: each line names the suite it is about | §5.4 |
| T16 | One input names no suite: it is read against the unnamed runs alone, the named one against its own, and the diagnostic names the report by its place among those given, after a copy was dropped too. All unnamed, with a scenario in two: the diagnostic gives both readings. The unnamed part reads as that project's own report does. *All unnamed shards that partition: no diagnostic | §5.6 |
| T24 | A ledger whose older runs name no suite and whose newer ones do: a merge of named projects reads the newer ones alone, in the merge, the gate, the query and the import | §5.4 |
| T17 | A page of several suites: heading, Summary row, cluster, timeline tooltip, search result, the search box's "Jump to" and `feature:` lists, "Search in this feature", History table and rows, labs page. *A page of one suite has none of it (Playwright) | §5.5 |
| T18 | A `#sid-` link from each project's own report opens that project's scenario in the merged page, for two scenarios of one name (Playwright) | §2.2 |
| T19 | The CSV has a `Suite` column with several suites. *Without, its bytes are as now. A word that is only in a suite's name finds nothing in the search box (Playwright) | §5.5 |
| T20 | Every query row that names a feature names its suite; `summary` lists a feature once a suite; `--json` rows carry `suite`; `kronikol ctrf` and the skill's `query.py` say it too. *In a report of one suite the text is as now | §5.5 |
| T21 | `diff`: a merged baseline of two suites against a merge of one, and against one project's own report: matched, and the missing suite is said. A baseline from before the upgrade, of a named and an unnamed project: refused, naming the suite | §2.4, §5.7 |
| T22 | The schema accepts the key and a file without it. 5.35.2's published tool reads this release's files, and the other way round | §5.7 |

**Mutations,** each to be caught: write the suite at the root as well; drop it from the reader's list; group by name alone; sort by suite
first; leave the suite on the features of a one-suite merge; compute an id from the root's suite in the timeline, or in the tables; build
one run for all suites; give every suite all the calls; read the unnamed part under a named suite; hold every suite back for one cold one;
match an old merge by name alone; match an unnamed project as if it were an old merge; number a one-suite reading from its own first row;
take a row's calls from the first suite; ask for own lines by the merge's id alone; end every suite's history at the newest id of all; fall
back to the unnamed suite's lines for a suite that has few; add up runs that share no id; keep the old diagnostic.

**Then:** the core suite whole, the end-to-end suite, the Release build of `release.slnf`, the harness again on the release build with the two
real projects, and a fresh review before the tag.

**Facts that change on purpose** (RUN, §8): `MergeSaysWhatItLostTests.Shards_from_different_suites_say_that_the_ids_are_no_longer_comparable`
becomes T1's opposite. `SkillDriftTests.Every_banner_the_tool_can_print_is_explained_in_the_skill` wants `diff`'s new line explained.
`QueryTestIdTests.Every_fact_the_engine_holds_about_a_scenario_reaches_its_row_or_is_excluded_for_a_reason` holds the `--json` row to carry the
suite.

## 11. Records

- **Wiki, `Merging-Parallel-Reports`.** The overview speaks of one suite on several runners; a section on several test projects joins it, with a
  recipe. "How merging works" (`:131`, `:139`), "`stableId` across the merge" (`:143-160`) and its "honest answer" (`:151-156`) are
  rewritten.
- **Wiki, others.** `Report-Configuration` (`:114`): what `SuiteName` does in a merge becomes true, and what a shared constant does.
  `Generated-Reports` (`:379`, `:395`): the feature's `suite`. `Cross-Run-History` (`:762-770`): a merge of several suites. `Querying-Reports`
  (`:225-229`, `:1316-1325`, `:1533`): the rows, `--suite`, and the diff that no longer refuses. `CI-Summary-Integration` if it shows a
  merged heading.
- **The skill, both copies:** `--suite` (`commands.md:76`), the refusal in `diff` (`SKILL.md:249-251`, `commands.md:559`). `SkillDriftTests`
  holds them to the tool. `VerbTable.cs:109` has the flag's help.
- **`ReportConfigurationOptions.SuiteName`**, `MergeableReport.Suite` and `Merge`'s own comments, which give the old reason.
- **`CHANGELOG.md`,** with the version, why it is a patch, and §9's call-outs. `PLANS_STATUS.md`, and `ROADMAP.md` when a place is given.
- **Kronikol4J:** its divergence ledger gets a line, for the scripts of §5.5 and for its own merge. (This said that it has no merge. It has one, with the
  same fault: `kronikol4j merge` groups features by name alone, and a fragment names no suite. It writes no history ledger.)
- **`README.md`** (`:168`), which tells only of one suite split over runners.
- **#152** closed with what it did not say, and #194 named as the other half for projects that host their service.

## 12. Questions for the owner

| | Question | Recommended |
|---|---|---|
| **Q1** | The order: #230, then R1, then #194? | **Yes,** or together. Without #230, R1 lets a merged gate pass a test that has just broken, where the run was recorded under another id. Without R1, #194 leaves every monorepo that merges and hosts its services in process with merges judged by the runs from before the upgrade |
| **Q2** | Are the merged report's features sorted by name (a), or suite by suite and then by name (b)? | **(a) for R1.** Every writer and every `sN` address sorts by name, and the label says whose each is. R2's sort then offers (b) to whoever wants it |
| **Q3** | R2: is the Suite filter wanted? | **Yes, after R1.** Without it a merged report of nine projects can show whose a test is and not show one project's tests. It gives #153 its per-service diagram too |
| **Q4** | May the wiki say today that a project that hosts its service in process needs `SuiteName` set for a merge or a shared ledger? | **Yes.** It is true of 5.35.2, needs no release, and stops the false verdicts of §2.1 for whoever reads it. The text is ready in #194's harness (`wiki-now.diff`), and one of the two sessions publishes it |

**Decided here, unless you say otherwise:** the suite is on the feature and not in a list at the root; it is not public API; it is shown only
where there are several; the merge does not guess a suite from a folder's name.

## 13. Meanwhile

- **Give each project its own suite name,** in the class that sets its options:
  `SuiteName = typeof(TestRun).Assembly.GetName().Name`. It has to be the project's own class: a constant in a shared one makes all projects
  one suite. It starts a new history for that suite, once.
- **Read history and gate each project's own report,** not the merged one.
- **Do not leave a merged file among the shards** that are merged again.

## 14. The neighbours

- **#194** (`SUITE_OF_A_RUN_PLAN.md`, on `plan/194-suite-of-a-run`): finds the suite, and ships with a bridge from the runs recorded without one. Agreed: R1 first or
  together. The bridge goes where the analyzer reads one suite's runs, which is how §5.4 asks, so R1 needs nothing for it. A merge gets it once
  the first run with a suite is recorded, and reads as a first run until then.
- **#231** (`HISTORY_READING_PLAN.md`): its first release carries each file's ids, the first half of this one. Its second writes `historyRuns`, a
  list with a suite and its settings in each, in place of the single line it had. Agreed.
- **#153** (`MERGE_AS_ONE_RUN_PLAN.md`, on `plan/153-merge-component-diagrams`): owns the options a merge draws with, relationships, parties and
  the extra files. Agreed: the same `suite` key on a relationship. If its merge writes the Specifications files, whichever of the two ships
  second puts the suite under a feature there.
- **#154** (`MERGE_INPUTS_PLAN.md`): owns which files are read, and the tick a duration loses each time a file is read, which makes a copy look
  like a second run. Its first release changes how `Identity` reads a duration, and R1 how it reads the suite.
- **#230** (`RUN_IDENTITY_PLAN.md`, green-lit): which ledger lines are a report's own. R1 asks it once a suite, with the file's whole `runIds`, and
  needs it first (§5.4, §9).

## 15. Execution record

Green-lit in full by the owner on 2026-12-28 ("Go with your recommendations and implement the plan in full"), every question of §12 at its
recommendation.

### 15.1 R1, shipped as 5.40.1 (2026-12-28)

Built as §5 says, on a main that has #230. The prototype was a guide, and none of it was kept as it stood. What differs from §5, and why:

| Where | What was built |
|---|---|
| The file (§5.1) | One more key, at the root of a merge of several suites: `suites`, with an entry for each that has the run ids, the CI run, the start and the end that the root says of a report of one. §5.4 gave each suite the ids of all the runs and had it look for its own among them. The review of the code broke that (below), and with the key there is nothing to look for: each suite is read exactly as its own report is, and #230's rule and the ledger are as they were |
| The page (§5.5) | A feature of a report of several suites has its suite in `data-suite`, which the scripts read, so no script reads it out of a label. A feature whose report named none is labelled `no suite`: an empty place looked like a fault. A suite's name goes on to the next line after a dot, where a table on a phone cut it at any letter. The Summary table is sorted by the feature's name alone |
| `--suite` (§5.4) | Lists write `(no suite)`, and `--suite "(no suite)"` reads that part. The first build listed a name it then refused, and `query history` over a ledger alone did so in 5.37.0 too, as `(unnamed)`. One rule now names it and takes it back (`HistorySuites.Name`, `Asked`). A hint that names an earlier run names the suite with it |
| A merge an older version wrote (§5.2) | Compared after every other input, wherever it was given. Given first, it was the file the shards were copies of, and the shards' suites went with them. The margin of two ticks went when #154 brought one rule for a duration that had lost one |
| The reading of the whole (§5.4) | The trend goes back no further than the oldest run that every suite's window holds: a suite with two runs a day beside one with ten drew runs that had half the tests. Where no suite has the runs that flakiness and duration verdicts need, the line says so, as a report of one does |
| `query history --json` | A list `history.suites`, each with the members the whole has. A program had no way to read what the text says of each |
| Import (§5.4) | A merge made off CI is a run for each project, each under its own id. §5.4 refused it as a merge of several runs, which it no longer is. A project whose own part is of several runs is refused, by its name |
| `diff` (§5.7) | Where each side has a suite the other lacks and their tests have the same names, a line says that it may be one project whose `SuiteName` changed, since a test of it that broke is then listed as new. It cannot be told from two projects, so it is not refused |
| The CSV (§5.5) | `Suite` is the last column. Beside `Feature` it moved the columns a script reads by place |
| `service.json` | A scenario has its suite, for the reason the digest's records do. §5.5 had missed it |

**What the checks found.** Two reviews by agents that had not seen the work, one of the code and one of the texts, each against the built tool.

- **The code.** The gate over a merge could pass a test that had just broken: Orders' report from run 100 and Payments' from run 101, as a pipeline
  merges them that tests only what a change affects. Payments had run in 100 too, and passed, but 100 was one of the report's runs, so it was left
  out of Payments' past, and what was left was a failure two runs back. No fact of §10 merged the reports of two runs. The reviewer's 24 random worlds
  of that kind had 29 of 71 readings wrong, and have none wrong now, before recording and after. The same key ended two more faults: a second
  attempt read from the first's line, with the first's calls and times, and a project read on another's branch. Also found and fixed: an
  older merge beside a project without a suite lost a scenario, and hints that were refused.
- **The code again, after that rework.** 126 random worlds, 6,390 answers and no difference, and one more way through: a project whose filter left it no
  test is in the merge with its run and nothing else, one suite is then left, and the root had both runs. A report now speaks for its own suite alone.
  `query diff` of two merges of 10,000 scenarios took 39 s for 3; it asks for the suites once now.
- **The texts.** Seven statements would have led a reader wrong, among them the advice to set `SuiteName` without what it costs, and what a `!` line
  of `diff` means. The wiki section now says how to set a repository of several projects up, which it had left out.
- **Deliberate breaks.** 121 in the end, each caught. The first round left 23 that no fact noticed, the second two and the third three. The last five: the readings laid
  in the order of the suites and not of the report, the place of `suite` in the file, a project without a test listed in `suites`, two features of one name
  sharing what the search has unfolded, and a suggestion ranked by its suite's name. Each has a fact since. The random worlds found what no break had: a break
  is made of a rule somebody has thought of.
- **Looking at it.** The pages were looked at in light, dark and at a phone's width, which no fact had asked for: the names cut at any letter were found there.

**Tests.**

- 197 cases in six new classes of core facts. Of the 150 there were before the reviews, 130 fail on 5.37.0's code. 22 cases of the search's own tests, and 13 facts in the browser.
- 121 deliberate breaks of the code and the page's scripts, each caught.
- Projects, runs, re-runs and merges made at random. What the merge, its gate and its queries say of each project is held against what the last release says of
  that project's own report: 90 worlds and 120 merges against 5.38.1, and 160 and 320 against 5.37.0 on the way, without a difference.
- An independent review of the code, repeated on what it led to, and one of the texts. The code's found that the gate over a merge could pass a test that
  had just broken, where the projects' reports were of two runs or one of them held no test. That and what else they found is fixed, each fault with its fact.

### 15.2 R2, shipped as 5.44.0 (2026-12-29)

Built as §6 says. What differs, and why:

| Where | What was built |
|---|---|
| `suite:` | A project's whole name is that project alone, and anything else a part of a name. §6 had it like `feature:`, a part of a name always: over `Shop.Tests`, `Shop.Tests.EndToEnd` and `Shop.Tests.SearchEngine`, which is how a repository names its test projects, there was then no way to ask for the first but to leave every other out by name, and the sidebar said 9, 4 and 2 of 9 results. It could not have waited for a later release: a link keeps its `suite:`, and would have meant something else |
| A comma | A comma in the whole name of a feature or a project there is separates nothing. The query builder writes a name as it stands, and `feature:"Runs, then stops"` had asked for two since 5.11.0 |
| A link to a project the report does not hold | Shows none, and a chip that names it. A link kept from a merge of all the projects, opened on one of some of them, showed the others' tests under its filter. Tags and dependencies are read as before: one that is not here chooses nothing |
| `--suite` | On `repro` and `assertions` too, which list scenarios as the two that §6 means do. An `id:` beside it is that project's, as a host that counts its tests gives every project a `0-1001` |
| The row | A name goes on to the next line after a dot, in the chips, the sidebar and the suggestions: names that begin alike were cut to the same text |

**What the review found.** One reviewer that had not seen the work, against the built tool, with worlds of its own (names with commas, quotes, brackets, names inside
names, forty projects): the two rows on `suite:` and the comma, which would have held the release, and smaller faults. Those that are older than the row, as
Next Failure going through failures that a filter hid, are under Fixed in the changelog. 180 random filters, 158 random steps of Back and Forward and 35,000 random queries had no fault.
Its measure of the sidebar's counts (97 ms a drawing with 40 projects) led to a worse one on the page of one project: whether there were several was asked by
walking the document, 1,644 times in a search of 2,000 tests with 400 tags, 380 ms. The page is read once for it now.

Read again with what it had found put right, it found faults of the fixes: *Next Failure* forgot its place when a filter hid the failure it stood on, or a link
went to a hidden one, and began again; its count was of tests in the page as written and of cards after any filter; and `feature:` with a pasted list of 1,200 words held
the page for ten seconds, as every way of joining them was tried for a name with commas. Reading what was written for those found three more, older than the row: *Next
Failure* went to what is no test, left a failure in a closed rule where nobody saw it, and a tag called `constructor` had no count. And random walks of *Next
Failure* found a fourth: a sort moves the failure the count stands on, and the count stood still. A third reading had nothing to hold the release: a failed row far down
a long table was chosen and out of sight, as it was for a link to it; the sidebar, told to make one row of two names that are one to a query, did so for two tags that
were not, as a tag with a double quote in its name could not be asked for at all; and a data-driven group of what is no test was a failure to go to.

**Left as they are.** The Summary table is no list the filters touch, on any page. The count of a chip has the scenarios that are no tests in it, as a tag's has. Where a
project is called `no suite`, `--suite "no suite"` gives those that name none; and the link the "No suite" chip writes opens a project called `__none__` in a report that holds
one. Two rows of a data-driven test with the same values share
one id, so the address after a press can name the first of them, which passed, as such a link does everywhere. The search's files weigh 1.1 KB more as written and
0.4 KB compressed, under both of their ceilings still, the first by a few bytes: whoever adds to them next has that to choose.

**Deliberate breaks.** 91, each caught, each run with a copy of the test programs to itself. Two runs of one class in one folder write the same files, and one that failed for that
had been taken for a break that is caught. Looked at again, three had a fact written for them: the chip for the projects without a name was not known as one, `suite:`
was among the builder's keys on every page, and a row of the sidebar could go on inside a word.

**Tests.**

- 31 cases in the browser, 44 of the search's own tests, and 19 of the page's markup, the verbs and the skill's script. Those for what the review and
  the random checks found failed first.
- 91 deliberate breaks, each caught.
- Random checks of the page: chips, statuses, `suite:` queries and links over 12 merges of three to nine projects, what shows held against the data file, 540 of
  them; 240 steps of Back and Forward through random changes of the filters, the search and the tab; and 510 steps of *Next Failure* over 16 merges, through
  filters, sorts, links, tabs, Back, closed rules and long tables, 180 of them presses. None wrong.
- An independent review of the built release, three times over. It found that `suite:` could not ask for a project whose name begins another's, which is how
  most repositories name their test projects, and most of what is under Fixed.

## Appendix A. Harness

[`MERGED_SUITES_PLAN.harness/README.md`](MERGED_SUITES_PLAN.harness/README.md): the probes, the prototype, and every result quoted here.

## Appendix B. What R1 touches

From the prototype, which is `prototype/r1.diff`. Paths are under `src/`.

| File | Change |
|---|---|
| `Kronikol/Reports/Feature.cs` | `Suite`, internal |
| `Kronikol/Reports/ScenarioStableId.cs` | `For(suite, feature, scenario)` takes the feature's suite first; `SuiteOf` for whoever needs the suite itself |
| `Kronikol/Reports/Merge/MergeableReportMerger.cs` | The suite put on the features and taken off again (§5.2), grouping by suite, the match for an older version's merge, the two diagnostics |
| `Kronikol/Reports/Merge/MergeableReportReader.Streaming.cs` | The member read, and its name in `FeatureFields` |
| `Kronikol/Reports/ReportGenerator.cs` | The member and its schema entry; the label on the heading, the Summary row and the clusters; the timeline's id and tooltip; the suite for the data-driven tables |
| `Kronikol/Reports/suites-styles.css`, `Kronikol/Constants/Stylesheets.cs`, `Kronikol/Kronikol.csproj` | The sheet, embedded, sent with a report of several suites |
| `Kronikol/Reports/report-export-function.js`, `Kronikol/Reports/report-search-results-script.js` | The CSV's column, and the suite in a search result's feature |
| `Kronikol/Reports/FailuresDigestGenerator.cs`, `CiSummaryGenerator.cs`, `RunSummaryConsoleWriter.cs`, `LabsReportGenerator.cs` | The suite after the feature's name; the member in `Failures.jsonl` |
| `Kronikol/History/HistorySuites.cs` (new) | One analysis a suite, put together (§5.4) |
| `Kronikol/History/HistoryVerdicts.cs`, `HistoryRunContext.cs` (`HistorySummary`), `HistoryHtml.cs` | The suites' own readings on the whole's, an entry found by its row in the report and knowing its own run, all internal; the one line; the table and the labels |
| `Kronikol/Query/ReportIndex.cs`, `ReportScanner.cs` | The suite on a scenario, read from its feature |
| `Kronikol/Query/QueryCommand.History.cs` | `TryBuildEach`, a run a suite; `query history`, `query failures`, the `--json` envelope |
| `Kronikol/Query/QueryCommand.Overview.cs`, `Narrative.cs`, `Search.cs`, `Sizes.cs` | The suite in each row, `summary`'s grouping, the diff's line and its refusal |
| `Kronikol.Tool/MergeCommand.cs` | A run a suite, and the line that names the suites |
| `Kronikol.Tool/HistoryCommand.Maintenance.cs` | The gate and the import |
| `Kronikol.Tool/CtrfCommand.cs` | The suite beside the feature's name |
| Not in the prototype: `Kronikol/Reports/report-search-ui-script.js`, `QueryCommand.Narrative.cs:1006` and `:1047`, `diff`'s rows, the skill's `query.py`, `SKILL.md` and `commands.md` | §5.5, §11 |
