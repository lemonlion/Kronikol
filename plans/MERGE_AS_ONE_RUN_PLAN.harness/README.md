# Harness: MERGE_AS_ONE_RUN_PLAN.md (#153)

Everything here was run on the owner's Windows 11 machine (.NET SDK 10.0.405) on 2026-12-27, beside some twenty other sessions, so no time by
the clock means anything. "5.35.2" is the published packages, `Kronikol` and `Kronikol.Tool`. "Prototype" is `prototype.diff` built on `895980fe`.
Merged reports and shards are not committed; the probes write them again.

| File | What it is | Plan section |
|---|---|---|
| `probes/shards/` | Test projects as a monorepo runs them, one process each: `project <0..9>`, `all <n>` (the same projects in one run), `big <scenarios>`; flags `onesuite`, `counted`, `tagged`, `failing`, `json` | 2.1, 2.4, 2.5, 10 |
| `probes/parity/` | Every report option, one at a time: the run's own page with and without it, then its file merged with default options and with the run's own. `hash`: the run's two pages alone, for two builds. `filterOnly`: `ParticipantFilter` given to the merge alone | 2.2, 5, 10 |
| `probes/components.js` | Opens a merged report at a link in Chromium, waits until the drawing has settled, and prints the components and connections drawn | 2.5 |
| `probes/measure.ps1` | Processor seconds and peak memory of one command | 7 |
| `probes/py/classify.py` | Every property of `ReportConfigurationOptions` against the lists of Appendix A | Appendix A |
| `probes/py/page.py`, `difftok.py`, `puml.py`, `scripts.py`, `plain.py` | Read or compare decoded pages (`kronikol decode`) | 2.3, 2.6, 10 |
| `probes/py/scale.py` | A mergeable file of `n` services with `k` dependencies each, to see how large the whole diagram gets | 2.5 |
| `probes/accept.sh` | One suite run whole against the same suite in four shards, merged; a missing shard; a merge of a merge; an options file, good and bad | 7, 10 |
| `probes/cases.ps1`, `probes/library.ps1` | Ten of the cases that broke the first design, over a `Kronikol.dll` loaded into PowerShell 7, with no build: the CI summary's server, a result that is a default, a shard beside its re-run, two half-run suites, shards that write their data file alone, `-o Specifications.html`, one agreed colour, one options object used twice, a report that cannot say, an output that throws | 2.7, 5, 6, 7, 10.2 |
| `probes/server.ps1` | Where a merged CI summary takes its pictures: shards of a new and an old library, each written in a process of its own, merged by a new and an old tool. The published 5.37.1 beside 5.37.0: `results/server-5.37.1.txt` | 2.7, 16.1 |
| `probes/landing.js` | Where a suite's heading ends on a merged `ComponentDiagram.html` by its link, by its address and after a reload, in Chromium, Firefox or WebKit: `results/landing-5.45.0.txt`, with and without the script that holds it | 16.5 |
| `probes/py/mini.py` | A small test project of chosen classes against the built library, one process a part: under a minute to build where the whole core test project took 8 to 13 on the loaded machine | 16 |
| `probes/tpl_check.sh` | What CI does to the twelve project templates, in four lanes and with a template folder of its own, so that the machine's `dotnet new` list is not touched. For a release that moves their pins, as 5.43.0 did | 16.4 |
| `prototype.diff` | The second design: R1 without the old shards of its item 4, R2 without the table of changed defaults, R3 without the two `--no-` flags and the guard. `results/cost.txt` was measured on the first design | 5, 6, 7, 10 |
| `results/` | What each printed | |

`probes/parity` and `probes/shards` reference the package. To run them on another build, put its `Kronikol.dll` beside the built program.

Commands, from a folder holding `shards/`:

```bash
for i in 0 1 2 3 4 5 6 7 8 9; do shards.exe project $i . & done; wait      # ten projects
kronikol merge shards -o merged/TestRunReport.html                         # 2.1
shards.exe all 4 . onesuite counted json                                   # one run of the whole suite
for i in 0 1 2 3; do shards.exe project $i shards onesuite counted json & done; wait   # the same suite, four shards
parity.exe 0 1 work                                                        # 2.2: <part> <parts> <folder>
node components.js <merged report> "tab=components&tags=orders"            # 2.5
pwsh -File cases.ps1 <Kronikol.dll> <Kronikol.Tool.exe> <empty folder>     # 10.2
```
