# Harness: MERGED_SUITES_PLAN.md (#152)

Everything here was run on the owner's Windows 11 machine on 2026-12-27, against the published 5.35.2, 5.35.2's own source (`895980fe`), or
the prototype on it. A CI provider's environment is set by hand: every CI row is a simulation, never a real runner.

| File | What it is | Plan section |
|---|---|---|
| `probes/two-projects/` | Two ASP.NET Core services, each with an xUnit v2 project on the published packages that hosts it with `WebApplicationFactory`. `run.sh <default\|assembly> <run> <break 0\|1> <project>` runs one project from a copy of its output, as one job of one Actions run; `assembly` sets `SuiteName`, `default` leaves it to Kronikol | 2.1, 2.3, 2.5 |
| `probes/world/World.cs` | Simulated projects in one process: each run is written by the library's own report generation, under a suite and an environment of its own, and each reader is the tool's own command. Modelled on the harness of `HISTORY_READING_PLAN.md` (#231) | 2, 8 |
| `probes/world/Program.cs` | The cases, by name; `Kronikol.Tests.exe <case>...` runs some, no argument runs all | 2, 5, 8 |
| `probes/world/PageText.cs` | Counts the feature cards, tables and rows of a page | 2.3 |
| `probes/world/Probe.csproj`, `build.sh`, `cases.sh`, `more.sh`, `all.sh` | The probe's project (its assembly is named `Kronikol.Tests`, which lets it use internal members); build a tree's libraries and the probe; run the cases, each in a process of its own; `all.sh` runs everything here once the prototype is built | |
| `probes/world/suite.sh` | The repository's core tests in parts, over a whole checkout with the prototype's sources copied in | 8 |
| `probes/review/` | The independent review's own cases, and its project, which references a tree's built libraries. `mixed-write` and `old-skipped-write` run on 5.35.2 first, with `MIXED` naming a folder | 5, 8 |
| `probes/versions.sh` | Files and tools of the two versions over the two real projects | 5.7 |
| `probes/shots.js` | Opens the merged pages in the bundled Chromium, prints each feature card with its scenarios' ids, follows a link from each project's own report, and takes the screenshots | 2.2, 2.3, 8 |
| `probes/decode.py` | A page's body out of its compressed frame, and the lines two pages differ in | 8 |
| `probes/fixture/` | Writes the files of `tests/Kronikol.Tests/TestData/MergedSuites`: three projects' reports, and their merge by the release named in its project file, which kept no suite | 10 (T5) |
| `probes/breaks/` | R1's deliberate breaks. `breaks.py <root of a worktree>` puts them into its source, each behind `KRON_MUTANT=<number>`, so one build holds them all; `run.py <root> <groups> <parallel>` runs each against the facts of its group, and against the others where those pass | 15 |
| `probes/breaks/breaks-r2.py`, `run-r2.py` | The same for R2, whose facts are in the core tests, the search's own and the browser's | 15.2 |
| `probes/filter/` | Random checks of R2's page, by the reviewer of it and brought to the rule its review led to: `rnd.py <seed>` merges random projects and holds `--suite` against the data file, `rnd.js <seed>...` does the same for what a page shows, `walk.js <seed>...` goes Back and Forward through random changes of rnd.py's pages 1 to 4, and `nf.js <seed>...` presses Next Failure on the merges of `nf.py <seed>...`, with rules, data-driven tests and what is no test in them. `W` names a folder to work in, `TOOL` a built tool, `PLAYWRIGHT` a playwright-core | 15.2 |
| `probes/worlds/` | Projects, runs, re-runs and merges made at random, by the reviewer of the code. What a merge, its gate and its query say of each project is held against what 5.37.0 says of that project's own report: `history.py`, `reruns.py`, and `stale.py`, where one project's report is of the run before. `merge.py` holds what a merge has against its shards. Each takes the first and the last seed, and `W`, `NEW` and `BASE` name a folder to work in and the two built tools | 15 |
| `prototype/r1.diff` | R1 as measured, on `895980fe`; never in `src/` | 5 |
| `results/two-projects-named-5.35.2.txt`, `two-projects-no-suite-5.35.2.txt` | Record, merge and every reader over the two real projects | 2.1, 2.5 |
| `results/world-5.35.2.txt`, `world-prototype.txt` | Every case on 5.35.2's source and on the prototype | 2, 8 |
| `results/one-suite-bytes.txt` | The files of three merges of one suite, or of none, by both builds | 8 |
| `results/versions.txt` | §5.7's rows | 5.7 |
| `results/review-5.35.2.txt`, `review-first-prototype.txt`, `review-final-prototype.txt` | The review's cases on 5.35.2, on the version it read, and on the last one | 8 |
| `results/repository-suite-prototype.txt` | What the repository's own core suite says of the prototype | 8, 10 |
| `results/shipped/` | The breaks, the worlds, the two real projects and the files of one suite's merges, by the release's own build; `breaks-r2.txt` and `filter-r2.txt` are R2's | 15 |
| `shots/` | The merged pages of nine projects, on 5.35.2 and on the prototype | 2.3, 5.5 |

**Reading a case.** `own run` is the line the project's own report leads with. A row is its address, `stableId`, feature, scenario and
result. `gate, merged` is `kronikol history gate` over the merged data file. `(not printed)` is a run whose line says that nothing changed.

**A suite that was not found** is simulated by setting the probed value to null, which is what `RunSuite` answers in a project with two
`*.deps.json`. The two real projects do it without help.

**To run it again.** `S` is a folder with two trees, `trees/base` and `trees/proto`: each a copy of the repository's `src/Kronikol`,
`src/Kronikol.Tool`, `src/Kronikol.Extensions.Otlp`, `src/Kronikol.Extensions.TcpTap`, `schemas/`, `templates/` and the files at the root those name,
`proto` with `prototype/r1.diff` applied. The probe's sources go in `S/probe-src`, `Probe.csproj` in each tree's `probe/`, the scripts in `S`.

```bash
(cd $S/trees/base/probe && dotnet restore) && $S/build.sh base     # and proto, and then $S/all.sh does the rest
$S/cases.sh base names standing quarantine                         # a case takes 5 to 20 s on an idle machine
$S/more.sh                                                         # the later cases on both trees; old-merge reads a file base wrote
```
