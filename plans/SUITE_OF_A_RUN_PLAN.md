# Suite of a run plan: #194

**Written:** 2026-12-27, at 5.35.2 (main at `895980fe`). **Status: green-lit 2026-12-28** ("Go with your recommendations and implement the plan in
full", so section 11 is answered as recommended) **and released as 5.43.1 on 2026-12-29.** Built on 5.37.0. Sections 1 to 4 are as they were written. Section 5 is the design as it was
built, which is simpler than the prototype's in one place and stricter in two; section 14 says what changed on the way and why.

Evidence labels: **RUN** (measured here by a probe in the harness, on the published 5.35.2 unless it says prototype), **READ** (in the
source, `file:line` at `895980fe`, or in the named project's own source), **ISSUE** (taken from #194), **PEER** (measured by the session
planning a neighbouring issue, named), **INFERRED** (reasoned, not run). CI runs are simulated by setting the provider's variables. Every RUN
line has its probe and its output in [`SUITE_OF_A_RUN_PLAN.harness/`](SUITE_OF_A_RUN_PLAN.harness/README.md).

#194 reports that a test project which hosts its service with `WebApplicationFactory` never gets a suite: its output folder holds a
`deps.json` for every project it references, `RunSuite` wants exactly one, and its fallback is `testhost`. It suggests taking the
`deps.json` the test host was started with.

## 0. Summary

1. **The issue is valid, and wider than its title (RUN).** On 5.35.2 the five adapters that VSTest hosts (xUnit v2, NUnit, MSTest, LightBDD
   and Reqnroll on xUnit v2) lose their suite as soon as the test project references **any** other project, a class library included. The
   seven that run themselves (the xUnit v3 and TUnit families) always find it (§2.1).
2. **Kronikol causes it itself (RUN).** One class library referenced: one `deps.json` without Kronikol, two with it. Its package hands
   `Microsoft.AspNetCore.Mvc.Testing`'s build targets on to every consumer, and they copy a `deps.json` for each reference (§2.2).
3. **The cost is not "ids are unscoped". It is false history (RUN).** Runs without a suite share one key in the ledger, so two projects of
   one repository read as one. In five runs of two projects, on the published packages:
   - on CI, a test that failed twice was recorded as `P (attempt 2)` both times. The other project's passing test of the same name was taken
     for its retry. **The failures are not in the ledger**;
   - off CI, where every repository has a ledger by default, a project that never failed was called `fixed` and then
     `flaky: failed 2 of the last 8 runs` (§2.3).
4. **Fixing only the probe would break builds (RUN).** The suite is the key of a ledger line and part of every scenario's id. Finding it
   moves both at once: on the first run after such a fix `history gate` goes from exit 0 to **exit 1** over a test that has failed for four
   runs, and over a quarantined one, and `query diff` refuses the pair (§2.4).
5. **Root cause (§3):** the suite is guessed from what lies in a folder, a guess that fails silently, and "not found" is then used as if it
   were a name that every project shares.
6. **The suggestion is right, with three guards (§5.1).** The .NET host's own list, `APP_CONTEXT_DEPS_FILES`, names the test project first
   in 39 of 42 host shapes measured. The other three would each have given a wrong name, one of them `Microsoft.AspNetCore.App`.
   Its fallback, "the assembly that references an adapter", is a guess where a shared test library references one too, and is not taken.
7. **The other half is a bridge (§5.2 to §5.4):** a suite that is newly found reads the runs its own project recorded without one, keeps its
   quarantines and its renames, and can be compared with an older report. Nothing in the ledger is rewritten, and the bridge ends by itself
   once those runs leave the window.
8. **A prototype does it (RUN, §8).** Over the 42 hosts it names the test project every time, where 5.35.2 does in 21. On the ledger and the
   quarantine the published 5.35.2 wrote, the upgrade keeps the gate at exit 0 and the diff working, and a later run reads `fixed  PFFFFFP`, across
   the lines from before and after.
9. **#152 has to ship first, or with it (§10).** With this fix every project has its own suite, and `merge` drops the suite when its inputs differ.
   It would then read the unnamed lines from before the upgrade, for ever, and call an old failure new. Both sessions agree.
10. **One patch release (§7).** Before it, one paragraph in the wiki can help every reader of 5.35.2 today, at the owner's word (Q1).

## 1. The report, claim by claim

| What #194 says | Verdict |
|---|---|
| `Probe` takes the only `*.deps.json` in the base directory, else the entry assembly | Right, and unchanged since (READ: `RunSuite.cs:44-63`) |
| The build copies each referenced project's `deps.json` beside the tests | Right (RUN). Two mechanisms do it: Mvc.Testing's `_MvcCopyDependencyFiles`, for every reference, and the SDK's `AddDepsJsonAndRuntimeConfigToCopyItemsForReferencingProjects`, for a referenced executable |
| "Mvc.Testing needs the host's", so this is `WebApplicationFactory`'s setup | Too narrow. Kronikol's own package brings the targets, so a project with no web host at all is hit (RUN, §2.2) |
| "The suite is **never** found for a `WebApplicationFactory` suite" | True under VSTest. The xUnit v3 and TUnit families find it by their entry assembly (RUN) |
| The run and roster carry `"suite": null` and every stable id is unscoped | Right (RUN) |
| "Likely the common case rather than the exception" | Right for VSTest-hosted projects. #78's plan met it independently (its F25 and Q17, 2026-10-14: 13 such files in one output) |
| Fix: `APP_CONTEXT_DEPS_FILES`, "worth checking on each runner" | Checked (RUN, §2.5). Right, with guards |
| Failing that, the `deps.json` whose assembly references an adapter | Not taken: ambiguous wherever a shared test library references one. The reporter's own list holds a `Testing.Utilities` |
| Until then set `SuiteName` to the assembly's name | Right, and it stays right: the fix finds the same name, so whoever did it changes no id twice (§6) |
| What the issue does not say | What a shared missing suite does to history (§2.3), and what finding it does to an existing one (§2.4) |

## 2. What was measured

### 2.1 Who loses the suite (RUN)

The twelve shipped templates on the published 5.35.2, each with one reference to an API that references a library
(`hosts/`, `results/hosts-*.txt`).

| Adapters | Host | `deps.json` files, with the reference | Suite, no reference | Suite, one reference |
|---|---|---|---|---|
| xUnit2, NUnit4, MSTest, LightBDD.xUnit2, ReqNRoll.xUnit2 | `testhost`, under `dotnet test`, `dotnet vstest` and Visual Studio's `vstest.console` | 3 | found | **null** |
| xUnit3, BDDfy.xUnit3, LightBDD.xUnit3, ReqNRoll.xUnit3 | the project's own program, also under `dotnet test` | 3 | found | found |
| TUnit, LightBDD.TUnit, ReqNRoll.TUnit | the project's own program | 3 | not run | found |

So adding or removing a project reference turns the suite on or off, and every id of the project with it.

Kronikol's own CI could not see it: its history lane runs four xUnit v3 projects (1,952 run lines, none without a suite), and
`ReportContractShapeTests.cs:100-111` accepts a null suite on purpose.

It can also find a **wrong** one. A TUnit project published as a single file has one `deps.json` beside it, its API's, and 5.35.2 records
`"suite": "Shop.Lone.Api"`: the service, not the tests.

### 2.2 Why the files are there (RUN)

| An NUnit project that references one class library | `*.deps.json` beside it |
|---|---|
| without Kronikol | its own |
| with `Kronikol.NUnit4` 5.35.2 and nothing else | its own and the library's |

Neither references Mvc.Testing itself (`results/class-library.txt`).

`Kronikol.csproj:163` references `Microsoft.AspNetCore.Mvc.Testing`, and the package names it with `exclude="Build,Analyzers"`, which leaves
`buildTransitive` in. Taking the targets out would not help: a `WebApplicationFactory` project needs them, and the SDK copies a referenced
executable's file by itself.

### 2.3 What a missing suite does to history (RUN)

Two real xUnit v2 projects, Orders and Payments, each hosting its own API, with one test name in common, `Handles the message`. Five runs of
each, one after the other, as `dotnet test` on a solution runs them. Orders' test breaks in runs 3 and 4. Payments' never does
(`two-projects/sequence.py`).

| | Suite set by hand | As shipped |
|---|---|---|
| **On CI**, both appending to the ledger `KRONIKOL_HISTORY` names | | |
| Orders, run 4 | `failing since gh:9003:1, 2 runs` | `1 broke … passed in gh:9003:1`. **False** |
| Orders, run 5 | `1 fixed` | `1 behaviour changed`. **False** |
| The ledger, runs 3 and 4 | `Handles the message=F` | `Handles the message=P (attempt 2)`. **The failure is gone** |
| Lines after five runs | 10, all whole | 5, four of them `partial` |
| **Off CI**, in the repository's `.kronikol/` | | |
| Payments, run 3 | `nothing changed` | `1 fixed`. **It never failed** |
| Payments, run 4 | `nothing changed` | `1 flaky: failed 2 of the last 8 runs`. **False** |
| Orders, run 4 | `1 still failing` | `1 flaky` |

- **The published tool, asked about CI's run 4,** in which Orders' test failed for the second time: `flaky  PPPP  failed 0 of the last 4 runs with a
  verdict, passed on retry 2 in this run`. With the suites set: `failing  PPFF  failing since gh:9003:1, 2 runs` (`results/ledgers-read-by-5.35.2.txt`).
- **Why the failure goes.** On CI every project of a job has one run id. A line with the same suite and id that another process wrote is taken
  for an earlier attempt of the same run and overlaid (`HistoryRunContext.cs:274-277`, `HistoryLedgerWriter.Amend`, since 3.27.0). "The same
  suite" is `null == null` (`:301-302`).
- **`history record` keeps the failure** and still misreads: it folds the projects as shards of one run, `(no suite)  4 scenarios from 2 shards`
  (PEER, #152), so each project then reads as partial, and Payments as `behaviour changed`, against Orders' calls.
- The documented lane does both. The history action's `read` step sets `KRONIKOL_HISTORY`, so each project of a job appends to that copy,
  and the next one reads it.
- The action's job summary leaves such runs out altogether: `[ "$suite" != "(no suite)" ] || continue` (`record.sh:168`).
- **Nothing says what it does.** `record` prints `(no suite)` and `history doctor` names it a problem of ids. The history plan foresaw a null suite as "residual" and promised two
  safeguards, a recommendation of `SuiteName` in the wiki's history page and a doctor's check for a suite that "stopped resolving"
  (`CROSS_RUN_HISTORY_PLAN.md` §3.2). Neither exists (READ).

### 2.4 What finding it does, with nothing else changed (RUN)

One project, four runs on 5.35.2, its test failing since run 2. Run 5 fails it again, once with no suite and once with the suite a fixed
probe would find (`two-projects/upgrade.py`).

| Run 5 | No suite | Suite found, not bridged |
|---|---|---|
| The run's own line | `1 still failing (4 runs recorded)` | `nothing changed (0 runs recorded)` |
| `history gate` | exit 0, `already-failing: 1` | **exit 1**, `new-failures: 1` |
| `history gate`, the test quarantined | exit 0, `quarantined: 1` | **exit 1**, `quarantined: 0` |
| `query diff` against run 4's report | exit 0 | exit 2, `Cannot match scenarios` |

A repository with one test project gains nothing from the fix today, since nobody shares its missing suite. Unbridged, it would pay for it with
a red build and its history.

### 2.5 What the host says (RUN, READ)

`APP_CONTEXT_DEPS_FILES` is documented as "Path to the `deps.json` file for the application" (`dotnet/runtime`,
`host-runtime-information.md`), and `Microsoft.Extensions.DependencyModel` splits it on `;` on every OS and takes the first entry as the
application's (`DependencyContextPaths.cs`). VSTest starts each .NET test assembly in a host of its own, with
`--depsfile <test assembly>.deps.json` whenever that file exists (`DotnetTestHostManager.cs:305-329`). With `--depsfile` the .NET host makes that file's
folder the base directory (`hostpolicy/args.cpp:130-133`), so the file is always one of those the probe sees.

42 host shapes were captured (`results/host-facts.json`). The first entry is the test project's own file in 39.

| The other three | First entry | Guard |
|---|---|---|
| `dotnet vstest shop.tests.nunit4.DLL`, typed in lower case on Windows | `shop.tests.nunit4`, a second suite with ids of its own | The name on disk, not the name typed |
| A single-file program, TUnit | `Microsoft.AspNetCore.App`: the host leaves out a bundled program's own file (`deps_resolver.cpp:730-750`) | Only a file that lies beside the tests |
| A single-file program, xUnit v3 (which cannot run its tests so) | the same | the same |

Two test projects built into one folder are told apart (RUN), which no reading of the folder can do.

- **Linux.** The .NET host was run there with a `--depsfile` beside two others: it lists that file first, makes its folder the base directory, and
  separates with `;` where the system's own path separator is `:` (RUN, `results/linux-host.txt`). VSTest itself was not run there. The launch it uses
  on Linux, `dotnet exec … --depsfile … testhost.dll`, was forced on Windows and reads the same (RUN). R1's facts settle it on CI (§9, T3).
- **Rider and NCrunch** were not run and their launch is not documented. Where the host says nothing better, the answer is today's.

## 3. Root cause

Three things, and the issue names the first.

1. **The suite is inferred from the wrong fact.** The probe asks "what lies in this folder?" to answer "which test assembly is this process
   running?". The two agreed only while a test project referenced nothing.
2. **"Not found" is used as a name.** The probe's comment says a missing suite "costs only the cross-suite discrimination that was never there".
   That was true of ids in 3.1.0. Since 3.9.0 the suite is also the ledger's key, and since 3.27.0 what decides whether a second process is a
   retry. There null means "the same suite as every other null", which is a wrong answer and not an absent one.
3. **It is silent.** A run without a suite looks healthy in every file it writes.

## 4. Options

| | Option | Verdict |
|---|---|---|
| A | **The file the host was started with, among those beside the tests** | **Taken.** One place, no adapter changes, right on every host measured |
| B | Each adapter names its test assembly (#78's plan, Q17) | Not needed for any host measured. Twelve adapters and eighteen entry points to change and prove. Kept as the way out if a runner is found where A says nothing. #78 still wants Reqnroll's own answer for its join, and this plan does not get in its way |
| C | The `deps.json` whose assembly references an adapter (ISSUE) | A guess with a shared test library |
| D | Keep Mvc.Testing's targets out of the package | Breaks `WebApplicationFactory` consumers, and the SDK still copies an executable's file |
| E | Find the suite for the ledger only, and leave ids as they were | No id moves, but the data file's `suite` would no longer say what its ids were computed from, and a merge, which computes them again, would need to know which files are which, for ever |
| F | Rewrite the old lines of the ledger | The ledger is append-only and merged by `merge=union`. A renamed scenario is already read through an alias and never rewritten |
| G | Documentation only | Leaves the default wrong, and the reader who needs it does not know it |

## 5. The design

### 5.1 Finding it

`RunSuite.Find`, in this order (READ of the prototype, `prototype.diff`):

1. **The first file of the host's list, when it is one of the files beside the tests**, by its name there: exact case first, then any case.
2. **A program published as one file is its own suite.** Its entry assembly has no path. What lies beside it belongs to what it references.
3. **Today's rule, unchanged:** the only file there, else the entry assembly.

Runners and `Kronikol.Tool` stay rejected by name at every step. The old rule is kept as `FindAsOf5352`, for step 3 and for §5.2. Of the 42
shapes, every one that 5.35.2 named rightly keeps its name (RUN: it moves one name, the single-file program's).

### 5.2 The ids and the runs from before

A run whose suite is the one found here, where 5.35.2 would have found none and nobody set `SuiteName`, writes each scenario's old id beside its
new one. The member exists: `aliases`, on the run line since 5.17.0 for this purpose, "a change to what an id is computed from does not cut a
scenario's history" (`ScenarioStableId.cs:106-113`). What is missing is the other half, since every lookup starts from the suite.

So a run is given **its own reading of the ledger**, `HistoryLedger.For` (`HistoryLedger.FoundSuite.cs`): the lines of its suite and, **among them by their
place in the file**, the lines its project recorded with no suite, under the ids their scenarios have now. Nothing in the file is rewritten, and every
lookup #230 made (the runs before this one, its own lines, the attempts before it, the rules it has to bridge) is asked of that reading as it would be of
any ledger. A line without a suite counts when all of these hold:

- **Permission.** The run, its own line or another line of its suite says what the old ids were. A suite that always had a name says nothing, and
  reads its own runs alone.
- **An older Kronikol wrote it.** Its `generator` is from before this release (`HistoryFormat.SuitesFoundSince`), or absent. What a fixed Kronikol records
  without a suite has none to find: an ingest, an unknown runner. `record` folds such an ingest into one line with the run of a project that is on the
  earlier package still, and the line's `generator` is that of whichever ended last, so the oldest version the line names is asked (`oldestGenerator`, 5.38.0).
- **No line of the suite is of the same run,** nor is it the run being read. On CI that one is another project's, still on the old version.
- **It is this project's:**
  - **off CI, by the folder it was recorded in.** The id of a run off CI ends in a hash of its machine and output folder, and what is built into a
    folder is one project. So a folder's lines are one project's, all of them. It is this one's when this run or a line of its suite came from
    there, and another's when a line of another suite did. A folder neither has run in since, as a teammate's in a ledger a team commits, is this project's when
    nine tenths of what its last whole run held are known to be this project's and they are more than half as many as it has: one test that two projects have
    says nothing. Where no folder is known so and this one has no runs from before, the folder that holds most of what the project has and little else is, as where
    the framework and so the folder changed with the upgrade; or else the one that holds all that is known of it, as in a new clone where a few tests are run. Either
    only if every folder that does is one project's. Two projects built into one folder show it: a
    line of the other's suite, or runs of mostly other tests, as large as this project's, after one that is like it. There each line is told by the same nine tenths.
    On a CI that Kronikol does not know, which gives every job a machine, the ids look like those off CI and no folder ever comes again: where nearly every run
    without a suite is from a folder of its own, and none from this project's, a line is told as on CI;
  - **on CI, or under an id the host gave:** when it holds more than half of the project's scenarios, or next to nothing but some of them, as a re-run
    of the jobs that failed does, and then only this project's scenarios of it, since `record` folds projects into one line.
- **No other suite has as good a claim to it.** Two projects can have the same tests, one against each database, and then nothing in a line says whose it
  is. Once both have run on this release their own lines do: each says which old ids were its scenarios'. A line of one project that another suite had
  as many of the scenarios of, and that is most of what that one had, is neither's. In a line of several a test two of them had has a result only where the line
  says one for each. So another workflow's smoke test, of one name both have, is not taken for a small run of this project, and is that project's own.
- **The suite did not have its name then.** A line behind which stands one that an earlier Kronikol recorded under the suite's name, with a test of it, is another project's:
  a project that always had a name says that its ids were others too, from its first project reference on.
- **The suite did not run under its name on that commit** (since the patch after 5.43.1), in the run that reads or in a line that a Kronikol wrote which finds it. A commit has one version of a package, so
  none of the project's runs there is without its name, and a line without one is a neighbour's. But for a line that holds just what the project has: where the version floats, one commit has runs of both kinds.
- **No other run without a suite of that commit is a better one.** A line that holds others' tests too is another project's where a run of the same commit, in another run of CI, holds more of this project's tests, or
  as many and less else: the project ran there, in a workflow of its own.

**Another project was on a line** when the line holds most of what it alone had, or, of one that had nothing alone, most of what it had and as much as this project's;
or when one of this project's tests that it had too is there once more than this project explains. A test or two of its says nothing: two projects
have a test of one name, and this project may have deleted its own since.

**A project made since the upgrade has no runs from before,** whatever its tests are called. One made from a template has the names of a few of another's. One copied from another has them all, and is
told from one that was always there by its first run on the branch: that stands behind the other's first, is of another commit, and no run like it went without a suite after that one,
nor did two of one commit before it. Nor does a run like it stand beside one of the other's that has its name, in one run of CI or on one commit; and where the other has more tests than it, several runs that hold
just its own say that it was there, as they are no whole ones of the other's. Such a project does not say that its tests had the old ids. A line that says so is believed, so it would take the other's runs away,
and its quarantines on.

**A suite that ran elsewhere has no claim to a line that holds just this project's tests,** each no more often than it has them: under its name in that run of CI or on that commit, or without one in another run of the
commit that holds more of its tests. To a line that holds others' tests as well it keeps its claim. What else is there may be of a project nobody has heard of yet, which has these names too: random
repositories showed its results read for this one's as soon as the claim was dropped there.

**Where it cannot tell, it reads nothing.** A history that lacks some runs is a shorter one. A history with another project's results in it says
what is not so, which is what #194 is about.

**Which scenario an old id was is said by the project's own runs.** The renames in `aliases.json` may lead the same id elsewhere: one made while no suite
was found is of the id that every project's test of that name had. It is followed for as long as it leads to a scenario of this project, and never to an id
the line holds itself. So another project's rename takes no history away, and a line folded after a rename says whose each of
the two tests is.

**A folded line can hold a test more than once:** each leg of a job runs it, on another system or framework; a test with rows that print alike has one for each;
and another project may have a test of that name. The copies are this project's where no other suite says that it had the test, and either most of this
project's own tests are there that many times over, or everything in the line is this project's. Beside another project whose word accounts for the rest, one copy more than there is now is
a row taken away only where the test has several still; of any other test it may be the one that project deleted. Copies that are this project's are read as on a line with a
suite. Otherwise nothing says which copy is whose. Where all of them passed, or all failed, this project's did, and that is read; where they differ the
result is unknown, and durations and calls, being one project's, are left out.

What is taken is read under the ids the scenarios have now, as lines in memory. Whether each was partial is judged again, in order and by the
suite's own threshold, where it may have been judged against another project's run. In a file that holds one project's runs and no other what was said stands, the host's own word
(`HistoryPartialRun`) with it, but for a run called partial that holds as many tests as any in the window. That one is judged again too, as the whole run it was held
against may have been one of more projects, further back. A line is judged only when a reader would otherwise read it, so a suite with
a window of runs of its own judges none, and a repository of six projects is read a whole window back. The analyzer, the gate, `record`, `import` and
`merge --history` go through that one reading. `query history` needs two changes more: with no report it takes the one named suite where the unnamed
lines are all its project's, instead of asking which (exit 2), and `--run` finds those runs too.

**`prune` keeps the last runs of each suite and branch** (5.42.0), those without a suite by a window of their own, and a ledger held to a size (`--max-size`) lets the oldest of the heaviest go. A project that is
not upgraded may have no other lines than those without a suite, whatever its tests are called, so they go by nobody else's window. A suite's own runs can then be gone from behind them: a hole, and a break in front of it is one that the ledger
had known. So whatever takes runs out writes one line behind the header, `{"t":"pruned","suites":[{"suite":…,"from":{"main":…},"aliases":{…}}]}`: with which run a suite's history begins on each branch it lost some of,
before which nothing without a suite is its there, and what the lines that went said its ids were. Without that a quarantined test tripped the gate, a released one stayed quarantined, and another project read
the shared lines as its own. An older Kronikol reads past a line of a kind it does not know, and a prune of 5.17.0 or later keeps it.

**A report read without its `History.run.json`,** by a gate, a merge or an import, says for itself that its suite is newly found: `suiteFoundSince`, with the
release that is the first to find it, at the root of the data file and in each project's part of a merge. The ids of before are then computed from the
file, each only where the scenario's own id, computed again *with* the suite, is the file's. Such a report used to be judged by what the ledger holds, which was
wrong wherever that held anything else (§14, the second review). A suite that somebody set says nothing, whoever reads it: its history starts there.

**A run that still has no suite,** an ingest's or one of a project on an earlier package, goes on reading the lines without one, but for what has become
another project's. `record` folds such an ingest into one line
with the projects beside it for as long as none has a suite. Once those have theirs its runs are a fraction of the last whole one, so without this they would be partial for a window
of runs, with no verdict on a duration and the projects' failures listed as its own. Of a line that holds a scenario which a suite says was its and this run does not hold, what is read is what is known to be this
run's project's: the scenarios it holds, and those of the lines without a suite that no such scenario is on. What the suites do not say they had, as they deleted it with the upgrade, is so
nobody's. A suite that had nearly all of the run's scenarios takes nothing away: that is its own project, on a branch that has the upgrade already, or before the upgrade was taken back. It is
not where the two ran side by side in one run of CI.

### 5.3 What it costs the ledger

A fragment always carries the old ids, about 46 bytes a scenario as it is indented. A ledger line carries the ids that a run some reader still looks at
was recorded under, on whichever branch, or that a rename leads one of those to, and that no line of its suite says yet (`HistoryBridges.WithIdsFor`). So they are
written **once in a ledger**, on the suite's first line there, not on each line, not for a scenario made since, and never where every run had a suite. That line is 38 bytes a scenario
longer: 7 KB at 200 scenarios, 186 KB at 5,000 (RUN). The rule reads the rosters, so it also keeps the ids some later change of rule will write (#192).

`HistoryAliases.AllIdsOf` reads every alias for every scenario (`HistoryQuarantine.cs:134-152`). That was nothing for a handful of renames and is
quadratic for a whole suite, so it gets an index.

### 5.4 Quarantine, renames and diff

- **A quarantine made under an id without a suite holds,** for the scenario that the run, its report or the project's own lines say had it. One made under the id
  of today decides instead, once it has lapsed too. `history doctor` names each entry from before with the id it has now in every suite that had it, and
  `quarantine --release` takes the id every report shows: it removes the entry, and leaves it to the other projects' tests of that name under the ids theirs have now. For a project that
  has no suite yet the entry stays as it is, and names the ids it is of no more (`releasedFor`). Where nothing was released it names the entries whose scenario the ledger does not know.
- **A quarantine does not follow a rename,** as it never did (READ `HistoryAnalyzer.cs:769`, RUN on 5.35.2, `results/quarantine-lost-by-rename.txt`). Following it
  was built and taken out: the name a test gave up may be another test's by now, and in a run without that one the entry hid the break of the renamed
  one. `history rename` says so where the scenario is quarantined, and how to move the entry.
- **`aliases.json` goes on working.** Its entries are in old ids, and the chain from there to the new one is followed as today.
- **`query diff` pairs a report that names no suite with one that does,** by the ids the second has without its suite, and says so in one line. It
  computes them from what the data file holds, for each scenario whose own id comes out *with* the suite; any other is paired with none. Where
  no more than half of the smaller report's scenarios match, it refuses as today. In a merge of several projects that is asked of each one that the other report does not name. `diff --body` has a pairing of its own
  (`QueryCommand.Diff.cs:124-127`) and shares this one. So a baseline kept from the release before goes on working. Two guards of the core suite want their part: a reason in
  `QueryTestIdTests.NotOnTheRow` for each of the six fields the scanner now reads, and a rule in the agent skill for the new `!` line (both copies of
  `SKILL.md`).

### 5.5 Saying it

- **A run with history and no suite records a diagnostic**: why none was found, that its history is shared with every other run recorded without
  one, and what to set. It is of kind `Other`, so no new public member. An ingest has none by design and says nothing.
- **`history doctor`** stops calling old lines a problem that `SuiteName` solves. It counts one only when a Kronikol with this fix recorded it
  (a line names its `generator`), and calls the rest what they are: runs from before, read as their suite's until they leave the window.
- **The comments of `RunSuite` and `SuiteName`** say what is true now. The first claims "exactly one `*.deps.json` sits there".

### 5.6 What is not changed

- **A run that still has no suite** shares its history with the others that have none: an ingest without `--suite`, an unknown runner. The wiki tells
  both to name one. Making "no suite" its own key for each project would need a name for the project, which is what is missing.
- **`#sid-` links.** A link into a report that was kept still works, as nobody rewrites it. A link to a "latest report" address, by an old id,
  opens the page without finding its scenario, once. 3.1.0 did the same to every project.
- **Failures the ledger has already lost** (§2.3) are not in it to be found.
- **Two projects with one assembly name** (`Tests` in two folders) are one suite, as they are today under xUnit v3. `SuiteName` tells them apart.
- **On CI, a line folded from several projects does not say which of its other scenarios are this project's.** So a filtered first run on the new
  version reads as a whole one, and a test deleted in the same commit is not reported `absent`.
  Nor is a line of several read in which the project had half of today's tests or fewer: it could be another's that has a few of the same names. It is the same for
  a run that still has no suite, of the lines another project was on, until it has one of its own there. Of a test that both have by one name such a run goes on reading
  both results, as it did: to call them unknown would turn a gate red over a known failure in a project that changed nothing. So the other's is `absent` once.
- **Until another project has run on the new version, its runs can look like this one's** where nearly all of its tests are this one's too. So the first run of one of
  two projects with the same tests, the first runs of a project made from another's template, and those beside a smoke project of one shared test in a workflow of its own
  can read the other's, and take a real break for a flaky test: of runs from before this project had its name, or of commits it did not run on. After that its own lines claim them. A line of a project that
  writes the ledger itself on CI, laid over by another's, is the same for the tests both have. A project with nearly the same tests as another, in a workflow of its own, that first runs a commit or more
  after that one was upgraded, and never ran on one commit with it, passes for one copied since: the other reads its runs too.
- **A test two projects of one job have by one name** has a result in the lines from before only where all copies agree. A failure of it that the ledger knew, and that the other project's did not
  share, reads as a new one in the first run on the new version, and trips the gate, once: the suite's own lines have it from then on. A flaky one can do so again, each time it fails until the suite's own lines
  show that it is: what is not known of it does not count. A break is not hidden by it.
- **A test that two projects of one job had, and one of them deleted or renamed in the commit of the upgrade,** has a result in their lines only where both copies agree: nobody says any more that the other had it.
  The same holds for a failure of the one that is left.
- **A run that was called partial, and holds as many tests as any that is left,** is taken for a whole one where a prune has taken out what it was held against.
- **A folder the project has not run in since the upgrade is told by what it last held.** Where more than half of that is gone, its runs are read again
  once the project runs there, and where more than a tenth is and another folder is known to be the project's, too.
- **`aliases.json` keeps one new id for an old one.** Where two projects without a suite each renamed their test of one name, the last rename stands, as
  it did.
- **A quarantine under an id without a suite is every such project's test of that name,** as it was. `history doctor` names each, so it can be made again for one.
  A run and its report always know whose it is. The ledger alone, `query history` with no report and the doctor, knows until `prune` drops the line that says so.
- **A result another project wrote over** (§2.3) is read as it stands, as 5.35.2 reads it, until that project has run on the new version too, and is unknown
  after that. It can give one false `behaviour changed` on the first run.
- **Two projects with the same tests in one job** look like two legs of one, until one of them has run on this version and says so.
- **A test that is new in the commit of the upgrade, with the name of one of another project's,** reads that one's results from their common lines, until that project has
  run on this version too. So does a test with fewer rows of one name than before, beside a project nobody has heard of yet: what its rows disagreed on is unknown.
- **What a run of several projects says as a whole** is all of theirs: a dependency that is new to one is not told while a line in the window has it from another.
- **Two projects built into one folder off CI,** one of them less than half of the other: the small one reads the large one's runs until that has run on the new
  version. So does the first run in a folder that is new, as after a change of framework, when it is of a few tests that another project's runs all
  have. And a project that one CI run held twice before the upgrade, under `dotnet test` without a suite and under `dotnet run` with one, reads only the second.
- **A project still on an older package** reads the shared lines as that package does. The tool, and an ingest of this release, leave out what has become
  another suite's (§5.2), from that suite's first run on.

## 6. What an upgrade does, by reader

| Who | What changes |
|---|---|
| xUnit v3, BDDfy, TUnit, and any project with `SuiteName` set, to whatever name | Nothing |
| VSTest-hosted, no project reference | Nothing |
| VSTest-hosted with references, `SuiteName` not set | The report names its suite and every `stableId` changes once. History, quarantines, renames and diffs carry over (§5) |
| The same, with several such projects in one repository | As above, and each project has its own history from then on. The first readings start from what the shared lines still say |
| An ingest without `--suite`, recorded beside such projects | Its history goes on, without their scenarios once each has run on this version (§5.2). Until then its run, alone in its line now, can read as a partial one |
| An ingest run from code inside a VSTest-hosted project | It takes that project's name, as it already does inside an xUnit v3 one |
| Reports merged from several projects | Each input now has its own suite: §10, #152 |
| A ledger fed by `history import --from-ctrf` | `extra.stableId` moves (`CtrfReportGenerator.cs:190`) and the document has no old id, so those histories start again, once |
| A gate or `record` run by an **older tool** than the package | The gate has no bridge and reads the first run as a new suite, exit 1 over a known failure, and `record` puts the old ids on every line. The changelog's first line says: move the tool, or the action folder's `VERSION`, with the package |
| An indexer of service cards | The card's `behaviour` part lists each scenario's `sid` (`ServiceCardWriter.cs:197`), so `behaviourHash` changes once, over the same operations |
| A tool outside Kronikol that stores `stableId` | Its ids change once. This is the one cost that cannot be bridged from here (Q4) |

## 7. Releases

- **Step 0, no release, at the owner's word (Q1).** One paragraph in the wiki, true of 5.35.2 and ready in the harness (`wiki-now.diff`): which
  projects have no suite, what it does to a shared ledger, and to set `SuiteName` to the test assembly's name. #152's plan asks for the same
  sentence (its Q4); one of the two publishes it.
- **R1, a patch: all of section 5.** Nothing new to call: every new member is internal, the file formats keep their versions, `aliases` is an
  existing member. The behaviour change is called out, per CLAUDE.md. The parts belong together: the probe without the bridge breaks builds
  (§2.4), and the bridge without the probe does nothing.
- **After or with #152's R1** (§10).

## 8. The prototype

This section is of the prototype the plan was written with; section 14 is of what was built.
`prototype.diff` (17 files, 444 lines added and 51 removed in `src/`, on `895980fe`) does all of section 5 but the doctor, the ids of a report without its fragment and the
gate's line about an older tool. It was applied, measured and taken out again.

| What was run (RUN, prototype) | Result |
|---|---|
| `Find` over the 42 captured hosts | The test project in all 42. 5.35.2 names it in 21, finds none in 20 and names another in one (`results/facts-prototype.txt`) |
| §2.4's upgrade, on the ledger and the quarantine that the published 5.35.2 wrote (`results/upgrade-bridged-prototype.txt`) | Run 5: `1 still failing, 1 quarantined (4 runs recorded)`. The gate exits 0, with the quarantine and without it. The diff exits 0 and says in one line how it matched. Run 7 passes and reads `fixed  PFFFFFP`, across both kinds of line. `history verify` finds nothing, the old lines are byte for byte as they were, and the old ids are on one line of three |
| §2.3's two projects upgraded in place, off CI (`results/mixed-local-prototype.txt`) | Untangled. Payments, which 5.35.2 called flaky, reads `passed in every one of the last 6 runs`, and Orders reads its own five |
| The same on CI (`results/mixed-ci-prototype.txt`) | None partial, each against five earlier runs. The shared test, whose calls 5.35.2 wrote over, reads `behaviour changed` once in Orders (§5.6). Orders' failures of runs 3 and 4 stay lost |
| §2.3's five runs, on the prototype from the start (`results/sequence-*-prototype.txt`) | `SuiteName` not set, and line for line what 5.35.2 says with it set by hand, on CI and off: ten whole lines, the failures in the ledger, `failing since`, `fixed`. No line carries an old id |
| The core suite | 12,796 facts, whole: 5.35.2's 12,753 and 43 of the prototype's. Two fail, the guards of §5.4 that want their part, and two are skipped as before. No pinned report or history output moves |
| The cost (`results/bridge-cost-prototype.txt`), on a shared machine | 5,000 scenarios and 50 runs without a suite: 0.88 s, against 0.63 s for 50 runs of its own. Six projects of 200: 28 ms against 19 ms |

It was wrong three times in the author's hands, and each fault is a fact now: a single test run alone after the upgrade was taken for a whole run; two
projects that share most of their names could not be told apart off CI; and a shared name in a folded line was left out, which made it read as `new`.

**Then the review found 17 more,** by running the prototype's tool and 5.35.2's on ledgers made to break it. Three gave a wrong gate in an ordinary set-up: a
project that had a name before its first reference lost everything after its first named line; a developer lost a teammate's runs in a committed
ledger; and a quarantine under an old id could hide another test's break. `query history` with no report, which every reports folder tells an agent
to run, stopped with exit 2. These are fixed in `prototype.diff`, and most have a fact. The review's cases were run again: all the wrong verdicts it found now read as
5.35.2 reads them or better, but for the report without its fragment (§5.2) and the CTRF import (§6). The rest of its list is in §5.6. The merge of several
projects waits for #152 (§10).

## 9. Tests (red first)

| # | Fact | Section |
|---|---|---|
| T1 | `RunSuite.Find` over the captured host shapes, read from a file: the test project every time, and wherever 5.35.2 was right, its answer | §5.1 |
| T2 | A name typed in another case; two projects in one folder; a single-file program; a framework's file; an empty or odd list; runners and the tool by any route | §5.1 |
| T3 | **In a real host:** each VSTest-hosted adapter's own test project (`Kronikol.Tests.xUnit2`, `.NUnit4`, `.MSTest`, `.LightBDD.xUnit2`) asserts `RunSuite.Current` is its own name (red on 5.35.2's source and green on the prototype in all four, RUN, `results/own-projects.txt`). CI runs them on Linux. Reqnroll on xUnit v2 has no test project; its example's CI job reads `Run.json` | §2.5 |
| T4 | The twelve shipped templates with a project reference, on the release's own packages before it is tagged (`hosts/matrix.py`): `Run.json` names the project. CI's template job cannot show it, as it runs them on published packages | §2.1 |
| T5 | A newly found suite reads its project's runs: still failing, not new, not partial, none absent | §5.2 |
| T6 | A suite that always had a name; another project's line with one shared name; a line folded from several; a shared name in it, with one result and with two; a project's own retry, with a test deleted since; a line a fixed Kronikol wrote; one of the same run as a named line; names, then none, then names; the bound | §5.2 |
| T6b | Off CI: two projects that share most names are told apart by their folders; a teammate's runs in a committed ledger are read; one test run alone after the upgrade is partial; a project that grew has whole runs still | §5.2 |
| T7 | A pull request that brings the upgrade reads its target's lines, and the target's next run reads them after the merge | §5.2 |
| T8 | The old ids go on one line of a stream, a scenario added later on the next, none for a branch made since, and none where every run had a suite. A run read back from the ledger still finds what came before | §5.3 |
| T9 | Through the tool: `gate` exit 0 over a known failure and a quarantined one, with the run's fragment beside the report and without; `record` suggests no renames and marks nothing partial; `import` the same | §2.4 |
| T10 | A renamed scenario keeps its quarantine; an id that is another scenario's now does not lend it; a suite named by hand never carries old ids | §5.4 |
| T10b | `query history` with no report, `--run previous` and `--run last-failed` over a ledger of one project, before and after | §5.2 |
| T11 | `query diff` both ways round, and `--body`, with an outline row and a retitled scenario; refused where an id cannot be computed again | §5.4 |
| T12 | The diagnostic: with history and no suite, once; not for an ingest, not with history off, not with `SuiteName` | §5.5 |
| T13 | Every positional list of a run line goes with its position, by reflection, so a list added later fails until it is carried | §5.2 |
| T14 | Analysis at 5,000 scenarios and 50 such runs, held by a count of alias reads and not by a time | §5.3 |

**Mutations,** each to be caught: the list's first entry taken as typed, or without looking beside the tests; the separator of the OS in place of
`;`; the bridge without its permission; for a suite named by hand; without the writer's version; without the run id; without the folder; without the
majority; cut at the first named line; a shared name read as the first one's; the old ids on every line, or on none; the partial flag kept as recorded; the
quarantine by the new id alone, or by any old one; the self-check of the diff left out.

**Then:** the core suite whole, the five VSTest-hosted adapters' projects and examples, the end-to-end suite, the Release build of
`release.slnf`, and the harness's `sequence.py` and `upgrade.py` on the packed packages.

## 10. The neighbours

On 2026-12-27 #230, #239, #240 and #246 were being built in their own worktrees, so R1 will rebase on whatever of them has landed. The seams:

- **#152** (`C:/Code/Kronikol-152`, `MERGED_SUITES_PLAN.md`) **is a precondition: before R1, or in the same release.** Today two such projects both say
  "no suite", so a merge agrees and its history half works. With R1 they differ, the merged report has no suite, and `merge --history` reads the null
  suite's lines, which nobody writes any more: run 41 of a test failing since run 9 reads `1 broke, passed in gh:6:1` where 5.35.2 says `still
  failing` (RUN by the review, and by #152's session). Its plan reads each suite's part through `HistoryAnalyzer.Analyse` under that suite alone, so the bridge
  works there unasked and nothing falls back to the old lines.
- **#230** (being built) makes `PriorRuns` take the whole run, to know all of its ids. The bridge needs the same change and sits on top of it: it leaves
  out a line that has any of those ids.
- **#231**'s first release gives merged scenarios their own ids back. Its second carries the run's line in the data file, and with it the old ids, so
  a merge made before the first new run is recorded reads its history too. Until then that one merge reads as a first run.
- **#246** (green-lit, being built) decides what the ledger keeps. A line without a suite is of no use once every branch that needs it has a window of named ones, and
  `prune` keeps the last 50 of them for ever.
- **#78** (its Q17) asked for this fix as a release of its own, and keeps its own route for Reqnroll's join.
- **Kronikol4J** scopes ids to no suite, so there is nothing to mirror. One line in its divergence ledger says so.

## 11. Questions for the owner

| # | Question | Recommendation |
|---|---|---|
| **Q1** | May the wiki say today which projects have no suite, and to set `SuiteName` to the test assembly's name? | **Yes.** It is true of 5.35.2 and stops §2.3 for whoever reads it. It costs that reader a restart of the project's history, once, now. R1 will not change it again: it finds the same name |
| **Q2** | One release, with the bridge, or the probe alone and the bridge later? | **One.** Apart, the first turns green gates red (§2.4) |
| **Q3** | A patch? The suite's default does not change, only whether it is found, but every id of an affected project moves once | **A patch,** as CLAUDE.md has it for a fix that changes behaviour, with the change on the changelog's first line. #78's plan expected the same |
| **Q4** | `SuiteName = ""`: the wiki has said since 3.1.0 that it gives ids without a suite. The code reads it as "not set" | **Keep the code and correct the wiki.** An empty value is far more often an unset CI variable than a wish, and the documented effect never existed for a project whose suite was found. If a way to keep the old ids is wanted, for tools that store them, this is where it would go |
| **Q5** | Is a run without a suite worth a diagnostic in every report, or only a line in the job log? | **A diagnostic.** It appears only where R1 finds nothing, and there the history is wrong |
| **Q6** | `history doctor` could also spot a suite that was **renamed**: one name stops, another starts, the scenarios are the same. The history plan promised it | **Not in R1.** It is a feature beside this fix. Say if you want it filed |

## 12. Found on the way

- `history rename` loses a scenario's quarantine: fixed in R1 (§5.4).
- A single-file test program is given its API's name: fixed in R1 (§5.1). Its history starts again, as its old name was another project's.
- `stable` can say `passed in every one of the last 6 runs with a verdict` over `P P F F P P` (RUN on 5.35.2, `results/stable-says-passed.txt`). The sentence is
  written for every stable scenario, whatever failed in the window (`HistoryAnalyzer.cs:780`). R1 says how often it failed.
- `history gate` does not say when the report was written by a newer Kronikol than the tool, as `record` does. R1 adds the line. It helps
  from the next format change on, not for this one.
- `history show --suite` cannot name the runs that have none. Left as it is: a new spelling is a feature, and R1 makes such runs rare.
- A test project with no `deps.json` of its own still takes the name of a single referenced one. Left: no setup was found that does it.
- Two legs of a matrix with one suite name, sharing a ledger file, are still read as a retry. Documented, and not changed.

## 13. Records, when it is executed

The changelog (what moves, for whom, and the tool to move with it); `RunSuite` and `SuiteName`'s comments; the wiki: `Report-Configuration` (the
row, and Q4), `API-Reference` (`RunSuite`), `Generated-Reports` (`suite`), `Cross-Run-History` (a section on the suite, which it lacks, the doctor, the
known limit), `Querying-Reports` (diff), `Merging-Parallel-Reports` with #152's; the row in `PLANS_STATUS.md` and the plan's log; Kronikol4J's ledger;
#194 closed with what it did not say, and the reporter told that their `SuiteName` may stay or go.

## 14. As it was built

On 5.37.0, 2026-12-28. The probe, the diff, the diagnostic, the doctor and the records are as sections 5 and 13 have them. What came out otherwise:

- **One reading of the ledger, in place of changed lookups.** The prototype changed `PriorRuns` and what stands beside it. #230 has made five more
  lookups since, so the bridge is one object now, `HistoryLedger.For`, and every lookup is asked of it as it is. The prototype's bound, "at most a
  window of lines without a suite is looked at", went with it: a repository of six projects was read back less far than its window. In its place a line is
  judged only when a reader would read it.
- **Off CI a folder is one project's.** The prototype judged each line by its scenarios.
- **A report without its fragment** is bridged too (§5.2). The prototype's gate exits 1 there.
- **A rename is this project's or it is not followed** (§5.2). The prototype followed every one.

**Random repositories found what the facts did not** (`HistorySuiteFoundWorldTests`). Each is recorded twice, as it was, and as if every project had had its name
from its first run, and after the upgrade a run has to read the same in both. Up to four projects with names in common; tests that are added,
deleted, renamed, set aside and run in part; on developers' machines, on CI alone, and folded with others. What they found, each a fact now:

| A project read | Because | Now |
|---|---|---|
| nothing of a teammate's older run, once a test was deleted | each line was judged by its scenarios | a folder is judged, once, by what it last held |
| the failures of a larger project that has all its tests, from its own folder | the rule for a new clone held for any project whose runs are all alike | that rule holds where there is no run from before to know the project by, and only when the folders it finds are one project's |
| another project's result, where that one's only run in a folder was of a test both have | one test of one is "nearly all" | a run that is a small part of the project says nothing of whose it is |
| none of its history of a test another project renamed | the rename is of the id both had | §5.2 |
| another project's line on CI, in a run of one test | the line was judged by that one test | it is judged by the size of the project |

What they cannot hold is in §5.6: they were narrowed to what a ledger still says, one limit at a time, each written down there first.

**A review by a second reader, of the code alone, proved seventeen faults** in what the facts and the worlds had passed, three of them in the exit code of a gate. It
played stories nobody had thought of twice, as they were and with a name all along. Each is a fact that was red first, but for the last two:

| The fault | Why | Now |
|---|---|---|
| a real break passed the gate: another workflow's smoke test, of one name both have, made it `flaky` | nothing asked whether a small line of known tests was another's | that one's own runs claim it, from its first on the new version on |
| a known failure tripped the gate once the run of a matrix was recorded | the project's size was counted in positions, a test once for each leg | in tests |
| the runs of a project with the same tests, for good, once the repository had moved | nothing asked whether another suite had as good a claim | §5.2, the claims |
| the other's runs, in the first run of two projects built into one folder | only a named line of the other told them apart | the runs do |
| another project's runs, with `HistoryPartialThreshold` at 0.5 | "nearly all" was one minus that option | nine tenths, whatever the host sets |
| a quarantine moved to another test with the upgrade, and hid that one's break in a shard | an entry was looked up through renames | §5.4 |
| no history after two renames in a row, or one and back | the chain was followed past this project's own scenario | it stops there |
| a known failure tripped the gate on a report alone, where a branch had been upgraded first, or the project had had its name once before | "no line of the suite says ids" was read as "it always had a name" | the first line of a suite says the ids of every branch, and a name from before the runs without one is no sign |
| a quarantine from before ended after a window of named runs | the ids were looked for in the window | in the suite's lines |
| `query history <report> --run previous` found no run from before | it asked the ledger and not the run's reading of it | the reading |
| `query history` answered for the one named suite over another project's runs | it asked only how old those were | whether they are its project's |
| an import of this version counted as a run from before | an imported line named no Kronikol | it names the one that wrote the report, or imported it |
| a new test run alone first was recorded as a whole run | no run in the folder held it | the folder says whose it is |
| the host's `HistoryPartialRun` was overruled | every old line was judged again | only where another project's run may have been in front |
| a line without a test counted as a run; every set of patterns a project ever had was bridged for good; `doctor` named one of two tests; `prune` left a hole | | each is gone |
| the skill said that the pairs of a `diff` across the two are right | `diff` cannot tell two projects with the same tests | the skill says to check |

The first of these was first fixed by size: no line on CI that held half of the project or less was read. The reviewer's own worlds, of shards whose failed jobs are run again, showed
what that costs: a test that failed, passed on the re-run and fails again read as failing since the first, and its break passed the gate. So a small line is read, behind the claims.

The worlds were widened by what it showed to be missing: a run is read again once it is recorded, and from the ledger alone; projects that write the ledger themselves
on CI; two projects in one folder; a new test run alone.

**The lines of 5.38.0** (#246) say only what a run adds: names and calls stand on lines of their own, and what is not there is left out. The projects this fix
is for wrote their runs without a suite in that form too, from 5.38.0 up to the release that has it. The reading takes names and calls from the ledger, so it needed no
change for them, and every fact of the reading, and of the commands that go through it, is run against both forms. Looking at them side by side showed the fault that
the oldest version is asked for now (§5.2): in a repository whose tool was upgraded before its packages, every other line of a project read as another's.
In the worlds a run from before is in either form, an ingest without a suite stands beside the projects, and the ledger is written again by `compact`, or cut by
`prune`, now and then.

**What the fix did to a run that has no suite** was asked last, when the changelog came to say that every other project reads what it did. An ingest beside such
projects did not: its runs read as partial once theirs had left the shared line. It leaves out their scenarios now (§5.2), and the worlds hold it to what it would
have read had each of them had a name all along.

**A second reader** was given the finished code, the goal and the limits, and none of what is above. They played each story twice, as the first one had, on real reports,
merges and the published tools, and proved seventeen faults and one of cost in what 750 random repositories and 161 of 162 deliberate breaks had passed. Those with a wrong answer at a gate:

| The fault | Why | Now |
|---|---|---|
| a merge of reports of two versions tripped over a known failure, in every run, as a run that trips the gate is not recorded | the merged file names one Kronikol, the first input's, and by that no suite was newly found | the report says it itself, `suiteFoundSince`, in each project's part |
| the same on a report alone of a project that `dotnet run` had recorded with a name, or whose lines an old tool wrote | a line of the suite was taken for a sign that it always had a name | the same |
| a suite set by hand in the commit of the upgrade: the run read nothing from before, a merge of it everything | one asked the options, the other the ledger | both start again |
| a quarantined test tripped the gate on a report alone, once `prune` had dropped the line that said its id | only the ledger knew | the report does |
| **a real break passed:** `quarantine --release` with the id every report shows said "was not quarantined", and the entry from before went on hiding the test | the entry has the other id | either id releases it |
| an entry made again with an end held for ever after it | the one from before took over | the one of today decides |
| a failure on one framework read as new, and no line said how long a test took or what it called | each leg's copy was taken for another project's test | copies, §5.2 |
| **a real break passed** in a project that got its second leg with the upgrade | another project's copy was taken for a leg | how often everything on the line is there |
| a known failure read as new when a row of its name was taken away | as the legs | copies, §5.2 |
| `prune` dropped the only lines of a project that was not upgraded yet, for good | what the upgraded one no longer needed went | a line with tests that are nobody's yet goes by its own window |
| an imported merge stamped the first project's version on the other's line, which then was not one from before | one version for the whole file | each part has its own |

`query history` with no report took the newest run that has a suite for the newest, called a run asked for by name partial by its line's word, asked for a suite over one small run from before, and
did not know a scenario by the id its own report had shown. And whole runs read as partial for a window, once the project beside theirs had its suite: the last whole line
in front of them held both. Reading a repository of twenty projects cost six times what it does with names, half of it under the ledger's lock: every
suite asked of every roster what each other suite had said. It is asked once for the file now. What was left is in §5.6.

**A third reader** was given what the second one's findings had led to, by then on 5.41.0, and proved twenty faults, five of which let a real break pass the gate. All of them are fixed, each with facts that are red
without it. They had five roots:

| What was asked | What came of it | Now |
|---|---|---|
| was a suite on a line? By one test more than this project has, or as many | a small project all of whose tests a larger one has was not seen beside it, and its failures made a break `flaky`; a project alone on its lines lost every test it shared, once it had deleted one of those | most of what the suite alone had, or a copy that nothing else explains |
| are the copies of a test this project's? By nearly everything on the line being there as often, or accounted for | a known failure of one leg tripped the gate as soon as another project was in the job; so did a flaky test where a leg runs fewer tests; a test the other project had deleted was read as this one's | the legs are counted over the project's own tests, and a copy too many is another's where another was on the line |
| would this project read a line were there no other suite? | one made after the upgrade, from a template or as a copy, said that its tests had had the old ids: it took the other's runs away, and the other's quarantine hid its breaks | whether it can have been there |
| does the upgraded suite still need a line? | `prune` took a line as soon as it did not: with it went what the ids were, so a quarantine stopped holding, or held for ever, and the only runs of a project not upgraded yet | §5.2: the last lines without a suite stay, and one line says what those that went said |
| what do the runs without a suite have that no suite claims? | an ingest beside a project that had deleted a test with its upgrade was partial for a window; so was a small project whose tests a larger one has, taken for that one's branch | what is known to be theirs |

Besides: runs called partial against another project's that had left the window stayed so; a release took the entry of a project not upgraded yet; `query diff` refused two merges across the upgrade;
a CI that Kronikol does not know and an output folder that moved lost the history where a tenth of the tests had changed; the doctor said of lapsed entries that they hold.
The reader's thirty-one stories, played again on the result, end with the exit code they have under names all along, but for the last limit that this added to §5.6.

**What the last checks found.** Of 212 deliberate breaks no fact noticed 20, all in what was written since that reader. One was no break; the others have a fact each, and all 216 of the final list are caught
(`checks/results/breaks.txt`). Reading the code for them showed that a gate, a query, a merge and an import asked whose the earlier runs were without the renames beside the ledger, so that a changed call was
missed where most of a project's tests had been renamed. CI showed five facts in Kronikol's own MSTest and NUnit 4 projects that computed an id with no suite: the core suite does not run those projects.
And one thing that the next change to the ledger has to know (#246 R4, which lets the names a bridge holds go with the last run of its suite and rule): a suite's bridge can be for the runs its project recorded
without one. A fact says so.

**After the release** the third reader's program was made part of the harness (`checks/reader/`), and one thing in it corrected: it gave each workflow of a push a commit of its own, where a push starts them all on one.
Asked again, and only for what is read once every project has run on the new version, repositories of several projects that share six in ten of their names, each in a workflow of its own and upgraded one after the
other, still showed a project that reads another's runs, and one whose history was lost for good. Both are what a commit says and was not asked: that a suite ran there under its name. And a run that
holds as many of a project's tests as the one beside it, and nothing else, is that project's, where only one that held more had been. In 88 repositories of the
worst kinds the gates that miss a break went from 13 readings to 2, another project's results from 375 to 71 and lost results from 325 to 143, and no kind was read worse. A first version dropped a suite's claim on every line of
such a commit. It gained some history where a job runs several projects, and lost what the claim had kept out by accident: the results of a project nobody had heard of yet. A sixth kind of the core suite's random
repositories, a workflow for each project, holds it.
