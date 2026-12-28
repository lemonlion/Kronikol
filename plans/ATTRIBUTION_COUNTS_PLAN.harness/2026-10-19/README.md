# ATTRIBUTION_COUNTS_PLAN harness (#179)

Everything here was run on 2026-10-19 against packages published on nuget.org, with the .NET 10 SDK's file-based apps.
No build of this repository was involved. 4.27.0 (`6f6043e2`) reached nuget.org later that day; the repro and every
probe print on it what they print on 4.26.9, apart from wall-clock stamps and paths, so 4.26.9's columns below stand
for the current code.

| File | What it is | How it was run |
|---|---|---|
| `repro/exclusive-only.cs` | The issue's repro, verbatim but for the `#:package` line | `dotnet run --file repro/exclusive-only.cs -- <empty folder>`, once per version with `#:package Kronikol@<version>` set to 4.6.0, 4.14.7, 4.14.8, 4.14.9, 4.26.9 and 4.27.0 |
| `probes/probes.cs` | Probes a to g (below) | `dotnet run --file probes/probes.cs -- <empty folder> [a\|b\|c\|d\|e\|f]`, with `#:package Kronikol@4.26.9`, then again with `Kronikol@4.27.0` and `Kronikol@4.14.7` |
| `NuGet.config` | nuget.org only, with a packages folder of its own (`.packages/`, ignored) | put beside the scripts, or pass `--configfile` |
| `results/repro-<version>.txt` | Each version's output for the repro | |
| `results/probes-<version>.txt` | Probes a to e on 4.14.7, 4.26.9 and 4.27.0: every diagnostic line, and each record's test before and after | |
| `results/probe-f-<version>.txt` | Probe f on 4.14.7 and 4.27.0 | |
| `results/probe-g-4.27.0.txt` | Probe g on 4.27.0, with each report's `query.cs -- summary` | |
| `results/proto/r1.diff`, `r2.diff` | The prototype of R1, and of R2 on top of it, against a `git archive` of `6f6043e2` | `patch -p1` in a clean extract, then `dotnet build src/Kronikol/Kronikol.csproj -c Release -f net10.0 -m:1` |
| `results/proto/r1-*.txt`, `r2-*.txt` | The repro and probes a to f against each prototype stage | the scripts with `#:project <extract>/src/Kronikol/Kronikol.csproj` in place of `#:package`, each run twice (the first run prints the build's warnings) |
| `results/proto/extra-probes.cs`, `extra-probes-<stage>.txt` | x1 (a call captured from both sides, neither naming its test), x2 (the lines' order), x3 (a pair id two calls share), on `6f6043e2`, R1 and R2 | as the probes |
| `results/query-b1.txt` | `kronikol query` (the report's own `query.cs`) on probe b's report: the split call as a reader finds it | |

Local paths in the outputs are replaced by `<harness>`. The reports the runs wrote (`out/`) are not kept.

## The probes

Two tests whose windows overlap: `t1` 10:00:00.000 to 01.000, `t2` 10:00:00.100 to 01.100. Fallback test id `wire`.

- **a**, the window pass under `ExclusiveOnly`, called directly (`IngestAttribution.AttributeByWindow`) and through
  `IngestPipeline.Run`: a1 three calls wholly in the overlap; a2 a request in the overlap and its response in `t2`'s
  window alone; a3 a request outside every window and its response in the overlap; a4 a response with no request in
  the capture, in the overlap; a5 a request with no timestamp; a5b the same with its response in the overlap; a6 a call
  in the overlap with its response first in the file; a7 a response first in the file, its request in `t1` alone.
- **b**, content claims: a request whose URI holds both tests' claims and whose response holds only `t1`'s (b2: both
  tests claim one id), alone, then through the pipeline with the window pass under `InnermostWins` and `ExclusiveOnly`.
- **c**, content claims: a contested request whose response holds no claim (c1), and one whose claims are written on
  both halves (c2).
- **d**, `MergeDuplicateInteractions`: a wire call in the overlap whose span twin names `t1`, merge on and off (d1), and
  d1 plus a wire call with no twin (d2).
- **e**, `DropUnattributed = r => r.Type == "Request" && r.ServiceName == "Redis"`: two Redis calls and one MongoDB
  call, all in the overlap.
- **f**, the capture of `MergeBeforeDropTests.A_rescued_record_is_not_counted_as_dropped_or_unattributed`, with its own
  tests (worker-a, and a sweep that claims worker-a's customer): a contested wire call in both windows, with a span twin
  that names worker-a; claims, `ExclusiveOnly`, merge, and a drop of unattributed MongoDB records. Unlike the unit
  test, it leaves `GenerateComponentDiagram` at its default.
- **g**, one call outside every window under `InnermostWins`, whose test id is the fallback marker `"session"` (g1),
  `" "` (g2), `""` (g3), or `"session"` with `FoldUnknownTestsInto` (g4): how many `UnattributedInteractions` entries
  each gets, and what the report's query header shows.

## Results

The diagnostic lines are written E(n), U(n), C(n) and D(n) in the plan; the exact text is in `results/`.

| Run | 4.6.0 | 4.14.7 | 4.14.8 | 4.14.9 | 4.26.9 | 4.27.0 |
|---|---|---|---|---|---|---|
| The issue's repro (one call in the overlap) | E(2) U(2) | E(2) U(2) | E(2) U(2) | E(1) U(2) | E(1) U(2) | E(1) U(2) |

| Probe | 4.14.7 | 4.26.9 |
|---|---|---|
| a, every case in one capture | E(13) U(16) | E(6) U(16) |
| b, `InnermostWins` | C(1); request in `t2`, response in `t1` | the same |
| b, `ExclusiveOnly` | C(1) E(1) U(1); request unattributed, response in `t1` | the same |
| c1, `ExclusiveOnly` | C(1) E(2) U(2) | C(1) E(1) U(2) |
| c2, `ExclusiveOnly` | C(2) E(2) U(2) | C(2) E(1) U(2) |
| d1, merge on | E(2), no U line, the call in `t1` | E(1), no U line, the call in `t1` |
| d2, merge on | E(4) U(2) | E(2) U(2) |
| e | E(6) D(4) U(2) | E(3) D(4) U(2) |
| f (4.27.0 in the right column) | C(2) E(2); the call whole in worker-a, no U or D line | C(2) E(1); the same |
| g (4.27.0 only) | | g1 U(2) and `ResultDefaulted` (a `Session` scenario); g2 U(2) and the orphaned-calls U(1), so the header reads `(×2)`; g3 U(2); g4 U(2) |
