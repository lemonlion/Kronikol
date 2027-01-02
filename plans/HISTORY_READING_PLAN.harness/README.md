# Harness: HISTORY_READING_PLAN.md (#231)

Everything here was run on the owner's Windows 11 machine on 2026-12-27, against 5.35.2's own source, the published 5.35.2, or the
prototypes on `16559d9f`. A CI provider's environment is set by hand: every CI row is a simulation, never a real runner.

| File | What it is | Plan section |
|---|---|---|
| `probes/readers/World.cs` | A simulated run, record, merge, gate and query in one process: each run is written by the library's own report generation under an environment of its own, and each reader is the tool's own command | 2 |
| `probes/readers/Program.cs` | The plan's 28 cases, by name; `Kronikol.Tests.exe <case>...` runs some, no argument runs all | 2, 5, 6, 8 |
| `probes/readers/Harness.g.cs`, `HarnessDriver.cs` | #231's own 61 cases (`plans/CALLS_AND_EVENTS_PLAN.harness/probes/merge-round-trip-cases.py`) as one process: `Kronikol.Tests.exe issue <case>...`. `make-harness.py` makes the first from that harness's fixture | 2.1 |
| `probes/readers/Versions.cs` | One version's library writes the runs and another's tool reads them: `write <dir>`, then `read <dir>` in another build | 8 |
| `probes/readers/Property.cs` | Random layouts of one run, each merged and recorded, and the two lines compared holder by holder: `property <first seed> <how many>` | 6.3, 8 |
| `probes/readers/Size.cs` | What the run's line adds to a real report's data file: `size <reports folder>...` | 2.7 |
| `probes/readers/Probe.csproj` | The probe's project. Its assembly is named `Kronikol.Tests`, which lets it use internal members | |
| `probes/readers/build.sh`, `probe-only.sh`, `cases.sh`, `issue.sh`, `compare.py` | Build a tree's libraries and the probe, or the probe alone; run cases side by side; run the 61 and list the ones that differ; compare two results | |
| `probes/readers/sync.py`, `chain.sh`, `suite.sh`, `suite-read.py` | The repository's own core suite against a prototype: its sources copied into a whole checkout, the tests built, and 58 parts run three at a time | 8 |
| `probes/rule-upgrade.sh` | Three runs by 5.34.2 and a fourth by the library given: the merge beside the run's own line | 2.1, 8 |
| `probes/review/` | The cases of the independent review that broke the first design, one per finding or sequence tried; `Probe.csproj` names the built libraries of a tree | 7, 8 |
| `probes/review2/Cases.cs` | The cases of the second review, which the plan takes in and the prototype does not; they use the `World.cs` of the first | 5, 7, 8 |
| `probes/review3/` | The third review of R1 as built, and the lab the second one left it: a small language over the release's own commands (`Program.cs`), its case files (`cases/`), and random jobs, matrices, merges in stages and artifacts with holes, each with a known truth (`Worlds5.cs`, `Shards.cs`, `Mix.cs`, `Fuzz.cs`, `CommandWorlds.cs`) | 7, 15 |
| `probes/breaks/` | R1's deliberate breaks (`r1_breaks.py`), each a place in the sources and what stands there instead. `breaks-check.py` says whether every place is still there; `breaks-build.py` builds all of them into one copy of the sources, each behind a switch; `breaks-run.py` runs them in a few warm processes (`Drive.cs`), each first against the fact that should catch it, which takes minutes where a process for each took hours | 10.1 |
| `prototype/r1-alone.diff` | R1 as measured, on `16559d9f` (16 files, +577 -36); never in `src/` | 5 |
| `prototype/r1-and-r2.diff` | R1 and R2 as measured, on `16559d9f` (25 files, +1303 -123); never in `src/`. It holds a copy of #246's fold order and `host`, and nothing of #230's | 5, 6 |
| `results/issue-cases-published-5.35.2.txt` | The 61 cases by #231's own harness, on the published package and tool | 2.1 |
| `results/issue-cases-*.txt`, `issue-summary-*.txt` | The same by the one-process port, on 5.35.2's source and on both prototypes; a summary lists only the cases that differ | 2.1, 8 |
| `results/readers-*.txt` | The plan's cases on the same three | 2, 8 |
| `results/review-*.txt` | The review's cases on both prototypes | 7, 8 |
| `results/review3-findings.md` | What the third review found, in the reviewer's words, with each case's output on the build it read and on 5.45.4; all but its last one are fixed since | 7, 15 |
| `results/versions.txt` | Files and tools of different versions, five ways | 8 |
| `results/rule-upgrade-11-to-12-*.txt` | A shape rule upgrade, on 5.35.2 and on the prototype | 2.1, 8 |
| `results/property-r1-and-r2.txt` | The property over 90 layouts, and over a prototype whose fold is broken on purpose, which it catches | 8 |
| `results/size.txt` | The line's cost on four of BreakfastProvider's reports | 2.7 |
| `results/repository-suite-*.txt` | What the core suite says of each prototype | 8 |

**The port against the original.** The one-process port gives what #231's harness gives on the published tool in 60 of the 61 cases. The
other is `pr-branch-no-base`, a merge outside the pull request's environment. The original reads the merged report in the run's
environment, so it finds no difference; the merge it had just run says otherwise, and the port reads what the merge read.

**Reading a case's result.** `own` is the run's fragments folded as `history record` folds them, and `merged` is what the merge read. In
`readers-*.txt`, rows are `name=P|F`, with `@N` for a scenario that took N tries. `(no history line)` is a merge that says `nothing
changed`, which it does not print.

**To run it again.** `S` is a folder that holds three trees, `base`, `r1` and `proto`: each a copy of the repository's `src/`, `schemas/`,
`templates/`, `Directory.Build.props`, `global.json` and the files those name, `r1` and `proto` with a diff of `prototype/` applied, and
each with `probe/Probe.csproj`. The probe's sources are in `S/probe-src`. `chain.sh` also wants `S/full`, a whole checkout.

```bash
export S=/tmp/231 R=<checkout> && cd plans/HISTORY_READING_PLAN.harness/probes/readers
(cd $S/base/probe && dotnet restore) && ./build.sh base       # and r1, and proto
./cases.sh base two-steps-readers retry-all look-alikes       # a case is a process of its own, and takes 3 to 10 s
./issue.sh proto                                              # the 61, in four processes, under a minute on an idle machine
$S/base/probe/bin/Release/net10.0/Kronikol.Tests.exe write $S/w && $S/proto/probe/bin/Release/net10.0/Kronikol.Tests.exe read $S/w
K=<kronikol 5.35.2> ../rule-upgrade.sh /tmp/ru <a tree's Kronikol.dll> <its Kronikol.Tool.dll>
```

**To run the third review's cases.** Put the built `Kronikol.dll`, `Kronikol.Tool.dll` and `Kronikol.Extensions.Otlp.dll` of a tree, with what they need, in `probes/lib`. Then:

```bash
cd plans/HISTORY_READING_PLAN.harness/probes/review3 && dotnet build Probe.csproj
E=bin/Debug/net10.0/Kronikol.Tests.exe
$E cases/u4.txt                                       # a case file; some read folders that an older library wrote, which `store` makes in $LAB
$E worlds 8000 8019 suites-hosts-reports-keep-long    # random jobs by their seeds: a DIFF says what should be red and is not
$E shards 9000 9014 hosts-keep-again                  # random matrices
```
