# Harness for TRACKER_VERDICTS_PLAN.md (#198)

Run on Windows 11, .NET 10.0.16: on 2026-12-27 against the published 5.35.2 and the plan's prototype, and on 2026-12-28 against 5.37.0 and
the code that shipped, R2's on 2026-12-29.

| Folder | What it is |
|---|---|
| `probe/zeros/` | One program, 23 cases. Each builds a real host on `TestServer`, sends one request through it, writes a report with `DiagnosticMode` on, and prints what is true beside what the console and the page say. A case runs in a process of its own, because the tracker registry, the call log and the span listener belong to the process. |
| `probe/zeros-proto/` | The same program built on a source tree (`-p:KronikolSource=<tree>`): the prototype's then, the release's now. |
| `probe/run.sh` | `run.sh <project> <results folder> [cases...]`: every case, four at a time. |
| `probe/hosted/` | A small application that knows nothing of Kronikol (`shop`), and a suite that hosts it with `WebApplicationFactory` (`suite`): whose handler answered in front, and the wiki's EF Core setup as it was and as it is. Given a folder it writes the run's report there: `results/released/hosted-report.txt` is what each says. Outside a solution, set `ASPNETCORE_TEST_CONTENTROOT_SHOP_API` to `shop`. |
| `probe/dim/` | What a component that says `HasHttpContextAccessor => true` reads as once the member is `bool?`. |
| `facts/facts.csproj` | A small project named `Kronikol.Tests`, for the internals, that builds the core's facts from the tree in a fraction of the time the whole test project takes. The facts themselves are the repository's (`tests/Kronikol.Tests/Reports/TrackerVerdictTests.cs`, `Tracking/LostCallTests.cs` and `Tracking/ClientEntranceTests.cs`). `-p:Published=<version>` builds them on the packages, for the red run. `-p:Existing=true` adds the older tests of the same surfaces. |
| `facts/mutants.py`, `mutate.sh` | A switch at each place the change decides something, in the core and in 13 extension packages, one build, and the facts under each switch. The tree it is given is a scratch one: the switches stay in it. |
| `prototype/prototype.diff` | The prototype, against `895980fe`: what section 5 of the plan describes. Section 13 says what the release does otherwise, and why. |
| `results/5.35.2/`, `results/prototype/`, `results/released/` | The probe's output for each case, on the published 5.35.2, on the prototype and on the release's source. |
| `results/facts-*.txt` | The facts on each build. |
| `results/mutations.txt`, `results/mutations-prototype.txt` | The facts under each switch, of what shipped and of the prototype. |
| `results/nullable-member.txt` | `probe/dim`'s output. |
| `consumer/` | `RawDump.cs.txt`, which a copy of BreakfastProvider's xUnit lane was given to write its spans, calls and trackers, and `judge.py`, which tries the old words and #198's rule on them. |
| `results/consumer-full.txt`, `results/consumer-one-class.txt` | What that said of the whole suite and of one class. Counts and tracker names only; the dumps are not kept. |
| `results/consumer-before-after.txt` | What the same suite is told by the published 5.37.0 and by the release. |

## Reading a probe result

```
truth    what really happened, written by hand with the case
console  the console's lines about trackers
page     the page's Tracking Components section as text, and any ⚠ heading above it
recorded the calls the run recorded, by caller and service
spans    what the span store kept, and the HTTP client spans that no recorded call explains
rule     what #198's suggested rule would say, given those spans
ef       what EF Core's own event says ran, by context, and what the interceptors counted
```

`truth` is the case author's word, and was wrong twice. `many-scopes` was written as a healthy suite and loses every call; `recorded` is what
showed it. And `ef-wrong-options` first had two contexts that have nothing to do with each other, where the fault it stands for is a derived
context that takes its base's options; it was corrected before the last runs, and `ef-wiki-pitfall` added beside it.

## Running it

```sh
dotnet build probe/zeros/zeros.csproj -c Release
sh probe/run.sh zeros results-5.35.2
dotnet build probe/zeros-proto/zeros-proto.csproj -c Release -p:KronikolSource=<tree> -p:GeneratePackageOnBuild=false
sh probe/run.sh zeros-proto results-source

git worktree add --detach <scratch tree> <commit>
bash facts/mutate.sh <scratch tree> <work folder>          # everything
bash facts/mutate.sh <scratch tree> <work folder> Grpc     # one package's
```
