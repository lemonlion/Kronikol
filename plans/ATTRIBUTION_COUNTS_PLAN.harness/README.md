# ATTRIBUTION_COUNTS_PLAN harness (#179)

Two rounds. On 2026-12-27, for the plan, against published packages and scratch copies of `895980fe` (5.35.2). On 2026-12-28, for the
release, on 5.37.0 (`870e20dd`): the rows marked "release". `2026-10-19/` is the first draft of the plan with its own harness, kept as
it was.

| Path | What it is |
|---|---|
| `prototype/both.patch` | The plan's change. `git apply` it at `895980fe`, or at `870e20dd`. The release has more: what the plan's section 11.2 says the review found |
| `prototype/r1-window-pass.patch`, `r2-claims-pass.patch` | The same change in two steps: the window pass, the line and the blank test id, then the claims pass |
| `facts/AttributionCountsTests.cs` | The plan's facts, ready to go into `tests/Kronikol.Tests/Ingestion/` |
| `facts/facts.csproj`, `Collection.cs`, `facts.sh` | A small project that compiles those facts alone, so one binary runs on any `Kronikol.dll` put beside it |
| `mutations/mutants.py` | Puts every mutation behind one switch in a copy of the release's source: the plan's 17, and nine more for the retried tests and the white-space id |
| `probes/Program.cs`, `probe.csproj`, `run-versions.sh` | The 22 cases, the simulated run (`shape`) and the cost measurement (`cost`), compiled once against 4.6.0 and run on each version |
| `probes/setup-id.cs` | A start-up window whose scenario id is the capturer's fallback id. Found on the way and not fixed here (section 9) |
| `results/versions/` | The 22 cases on nine published versions and on the prototype |
| `results/shape/` | The simulated run on 4.6.0, 5.35.2, the issue's suggestion (mutation M2) and the prototype |
| `results/cost/` | Processor time of the window pass on 5.35.2 and on a Release build of the prototype |
| `results/facts/facts.txt`, `mutations.txt` | The facts on the unchanged code, on each step and on the whole; and on each mutation |
| `retries/real_files.py`, `results/retries/` | Release. The rule that tells a retry from a second writer of one attempt, read on every tests file of the repository |
| `unchanged/Program.cs`, `unchanged.csproj`, `unchanged.sh` | Release. Generated ingests under generated options, the same ones on 5.37.0 and on the change: what went in, where every record ended and what the run said, one JSON line each |
| `unchanged/compare.py` | Release. Explains every difference between the two, or prints it as unexplained; and a second reading of the rules, written from their documentation, that files and counts by itself |
| `results/unchanged/` | Release. The comparison on 12,000 captures |
| `mutations/run.sh`, `results/facts/mutations-release.txt` | Release. Every mutation against the test classes the change touches, and against the comparison |
| `history/`, `results/history/` | Release. What `kronikol query history` says of a contested call the first time a suite runs on the change |

## Running it again

Set `KRONIKOL_HISTORY=off` for anything that runs an ingest inside a checkout. The scripts here set it themselves.

```bash
# The cases, on any versions: put each version's lib/net10.0/Kronikol.dll somewhere first.
dotnet build probes/probe.csproj -c Release -o <probe-bin>
bash probes/run-versions.sh <probe-bin> <work> <results> 5.35.2=<path>/Kronikol.dll prototype=<path>/Kronikol.dll
MODE=shape bash probes/run-versions.sh ...     # the simulated run
MODE=cost  bash probes/run-versions.sh ...     # compare Release builds only

# The facts, compiled once against an unchanged Kronikol.dll.
dotnet build facts/facts.csproj -o <facts-bin> -p:KronikolDll=<unchanged Kronikol.dll>
bash facts/facts.sh <facts-bin> <work> baseline <unchanged Kronikol.dll> baseline.log
bash facts/facts.sh <facts-bin> <work> prototype <patched Kronikol.dll> prototype.log

# The mutations: run mutants.py on a scratch copy of the release's source, build src/Kronikol there once, then (see below) mutations/run.sh.
# The plan's own run of them (results/facts/mutations.txt) used the facts alone, on both.patch:
KR_MUT=M2 bash facts/facts.sh <facts-bin> <work> M2 <that Kronikol.dll> M2.log

# What the change leaves alone: 12,000 captures, a minute on a busy machine. Then every mutation against both.
dotnet build unchanged/unchanged.csproj -c Release -o <unchanged-bin>
bash unchanged/unchanged.sh <unchanged-bin> <work> <5.37.0's Kronikol.dll> <the change's Kronikol.dll> 1500
bash mutations/run.sh <Kronikol.Tests' output folder> <unchanged-bin> <work> <another work folder> <the mutated Kronikol.dll>
```

## Traps met

- `facts.sh` prints a `Total:` line. A run with no such line did not run. Three mutations came back empty once, because the test
  runner's files had been swept out of the Temp folder, and an empty result reads like a clean one.
- xUnit v3 combines a class filter and a namespace filter, so asking for both ran nothing and exited 0.
- The first corpus for the claims pass held too few contested calls. The fact counts them and fails when there are not enough.
- A Debug build of the library is about 1.6 times slower here than a Release one. Compare cost on Release builds.
- A mutation that only the comparison catches is a hole in the facts, and the facts are what stays in the suite. M19 became one when the
  retry rule changed after its fact was written.
