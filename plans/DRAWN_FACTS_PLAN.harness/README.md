# Harness: DRAWN_FACTS_PLAN.md (#206)

Run on the owner's Windows 11 machine (.NET SDK 10.0.405, Python 3.14) on 2026-12-27, against `895980fe`, whose `src/` is 5.35.2's. About
fourteen other sessions were building and testing at the time, so costs are CPU seconds of one binary asked two questions, never wall time,
and never two builds compared.

| File | What it is | Plan section |
|---|---|---|
| `probes/repro/` | #206's shape: an xUnit v2 suite over `WebApplicationFactory`, `Full` granularity, a woven assertion library, a service with its own `ActivitySource`, one span of which fails, and a stub on a real socket. `Tests.cs` is the issue, `Shapes.cs` the assertion shapes, `Race.cs` the parallel ones | 1, 2 |
| `results/shapes-5.35.2.txt`, `results/shapes-prototype.txt` | `assertions`, `assertions --failed` and `grep` on the shapes suite, on both builds | 2.1, 6.6 |
| `results/breakfastprovider-lanes.txt` | Eight real reports: assertions drawn, in the step list, and listed by the prototype; calls with a popup; spans by source | 2.1, 6.6, 9 |
| `probes/measure-page.py` | Reads one lane's decoded page and data file for that table | 2.1, 9 |
| `probes/count-race.py`, `results/race-5.35.2.txt`, `results/race-prototype.txt` | What the diagrams of `Race.cs` draw against what the tests did, three runs and two | 2.3, 6.6 |
| `results/diagnostic-report.txt` | What `DiagnosticReport.html` says about spans, as text | 1 |
| `probes/popup-parity.py`, `results/popup-parity.txt` | Lays out each call's recorded spans without Kronikol's renderer and compares the tree with the rows the page's popup draws | 7.5 |
| `probes/span-size.py`, `results/span-size.txt` | What each part of the span record adds to a data file, as JSON and compressed | 7.4 |
| `probes/cpu-time.py`, `results/cpu-time.txt` | What reading the drawn assertions costs `grep` and `assertions`, on a real report and one of 108 MB | 6.4 |
| `results/spans-breakfastprovider.txt` | `query spans` on the real run, as the prototype prints it | 7.2 |
| `probes/facts/` | Builds this plan's facts and the existing ones that touch the changed code in two minutes, without the core test project, and runs them on any build's `Kronikol.dll` | 6.6, 10 |
| `prototype/r1.patch` | R1 whole: the reader, the verbs, the race fix and `DrawnAssertionsTests` | 6, 10 |
| `prototype/r2.patch` | R2's core: recording spans in the JSON file and the `spans` verb. Two environment variables in it exist only for measuring | 7 |
| `prototype/save.sh` | Which file belongs to which patch | |
| `results/facts.txt` | The facts of T1 to T15 on 5.35.2 and on the prototype with the 310 existing cases beside them, and the core suite's `Tool` and `PlantUml` namespaces on the prototype | 6.6, 7.5, 10 |
| `probes/lanes.py`, `results/breakfastprovider-lanes-r1.txt` | Eight real reports again, read by 5.45.4's engine and by R1's: what is drawn against what is listed | 15 |
| `probes/breaks/` | R1's checks beside its facts. `mutants_r1.py` is the list of 92 deliberate breaks and `mutate.py` compiles and runs each from a copy; `FuzzDrawnTests.cs` makes random assertions through `Track`, in a step and out of it, and `FuzzDividedTests.cs` random ingested ones and random labels beside random messages. The two `.cs` files are compiled into the core test project by hand: they are no tests of the suite | 15 |
| `wiki-r0.patch` | §8's corrections, on `Kronikol.wiki` `3786d74`: `git apply` it there | 8 |

**To run the repro:** copy `probes/repro` out of the repository (its `Directory.Build.props` keeps the repository's away),
`dotnet build Tests/Tests.csproj -p:KV=5.35.2`, then `REPRO_FAIL=1 REPRO_REPORTS=<folder> dotnet test Tests/bin/Debug/net10.0/Tests.dll`.
To run it on the prototype, build `src/Kronikol.Tool` with the patches applied and copy its `Kronikol.dll` over the one in the suite's output.
`REPRO_MERGEABLE=1` writes a mergeable data file.

**The real reports** are BreakfastProvider's, from its public CI, run 52089274371 of 2026-12-27, written by 5.14.0
(`gh run download 52089274371 --repo lemonlion/BreakfastProvider -n xunit-in-memory-report`). They are kept for a short time, and each
later daily run has the same lanes. The span sizes come from the xUnit lane of the same commit run here on 5.35.2 with the prototype.

Two things that cost time: a `.NET` build left in the Temp folder lost files with old dates and empty folders while it ran (the disk was 99%
full), and `dotnet build | tail` hangs on a build server that keeps the pipe open (`-nodeReuse:false`, and write to a file).
