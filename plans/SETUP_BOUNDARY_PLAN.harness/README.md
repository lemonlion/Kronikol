# Harness: SETUP_BOUNDARY_PLAN.md (#196)

The probes behind the RUN lines of [`../SETUP_BOUNDARY_PLAN.md`](../SETUP_BOUNDARY_PLAN.md), with what each printed. Measured on 2026-12-27 on
Windows 11 with the .NET SDK 10.0.405, on a machine other work was loading, so no time here means anything. The probes take the
published packages from nuget.org and build nothing of the repository.

Give the scripts a work dir outside the Temp folder. Something on that machine deletes old-dated files there, the packages' own DLLs among them, and a probe
then fails with "An assembly specified in the application dependencies manifest was not found".

## The four probes

| Folder | What it is | Shapes |
|---|---|---|
| `probes/reqnroll-xunit2`, with `probes/service` | #196's own shape: Reqnroll 3.3.4 on xUnit v2, `WebApplicationFactory`, EF Core on SQLite, one tracked client made in `[BeforeTestRun]` | S01 to S22. Features A and B are the same scenarios and run at the same time; C and D have a Background |
| `probes/fetcher` | The HTTP handler's own path: the core package alone, with a `CurrentStepTypeFetcher`, as a framework with no adapter would set it | F1 to F13. F11 to F13 start their steps with `StepCollector.StartStep` |
| `probes/ingest` | `kronikol ingest --separate-setup`, without `--phase-from-steps` and with it, over the two NDJSON files `make.py` writes | I1 to I17 |
| `probes/skipped` | The diagram alone: setup calls that the suite's `SetupVerbosity` leaves out | K1 to K4 |

S01 and S02 are the issue's title. S03, S04, S09, S10 are its second paragraph. S06, S07, S08, S12, S13, S17, S18, S21 make calls in a hook. S19 and S20
call `StartAction()` in a later step. S05 and S11 have nothing to box.

## Reproducing

```bash
# Every version at once. Each builds once and runs plain, with the reporter's workaround, and with SeparateSetup off.
bash probes/run.sh <work dir> <results dir> 5.9.1 5.30.3 5.31.0 5.35.2
bash probes/run-fetcher.sh <work dir> <results dir> 5.9.1 5.30.3 5.31.0 5.35.2

# The prototype: apply the patch in a worktree at 895980fe, build src/Kronikol, and put its Kronikol.dll in the 5.35.2 builds.
git apply prototype/setup-boundary.patch
dotnet build src/Kronikol -p:GeneratePackageOnBuild=false
bash probes/run-prototype.sh <work dir> <results dir> 5.35.2 <that Kronikol.dll> prototype

# Ingest takes a built Kronikol.Tool folder and swaps the library in it.
bash probes/run-ingest.sh <work dir> <results dir> <Kronikol.Tool folder> 5.35.2=<published Kronikol.dll> prototype=<that Kronikol.dll>
```

`probes/skipped` is a plain `dotnet run -p:KronikolVersion=5.35.2`, and the same swap for the prototype. The swap works because the patch changes
`Kronikol.dll` alone and no public member. On R1's version, 5.38.3 from nuget.org, the same scripts were the acceptance, and every
result reads as the prototype's. In the first half hour after a release, set `RestoreNoHttpCache=true`: NuGet keeps its list of versions that long,
and a restore then finds no such version.

`read_partitions.py` reads the PlantUML source a report carries for each scenario, and prints which arrows stand inside the Setup partition. Its
first version took a line holding only `}` for the partition's end, which is how a JSON note ends too, and read S01's box as one arrow.

| Script | What |
|---|---|
| `probes/setup-filter.js` | The page's own `stripSetup`, taken out of `src/Kronikol/Reports`, run on a report's source: what the Setup filter hides |
| `probes/count_first_acts.py` | Scenarios of a decoded report that made calls before a first act with no Setup step before it (§2.5). Its input was the consumer's CI run 52089274371; the reports are not kept here |

## The random check, and the deliberate breaks

`random/` writes thousands of tests nobody thought of, a line of steps, calls and marks each, and runs them on two libraries: a BDD adapter's steps, a custom
fetcher, a diagram with calls left out, and an ingest. `compare.py` has §4's rule written out again, in another language, and asks three things of
each: is the box the rule's, does it hold an act the lane has seen, and has anything but the box moved?

```bash
bash random/run.sh <work dir> <results dir> 5.37.0 <that Kronikol.dll> [seed]
```

`mutations/mutate.py <repository> <work dir> [M1 M7 ...]` breaks one decision of the change at a time and runs the eight classes that pin it. One build holds
all 34 breaks, each behind a switch that reads an environment variable. It copies the sources and never touches the repository's own.

## Results

| File | What |
|---|---|
| `results/<version>-plain.txt`, `-workaround.txt`, `-separate-off.txt` | The Reqnroll probe, arrow by arrow |
| `results/prototype-plain.txt`, `-workaround.txt` | The same on the patch |
| `results/*5.38.3*` | All four probes on the published packages of R1 |
| `results/fetcher-*.txt`, `results/ingest-*.txt`, `results/skipped.txt` | The other probes. `ingest-summary.txt` has every shape on one line, both libraries and both modes. F7 to F10 were added after the older versions were run |
| `results/5.9.1-plain-first-run.txt` | An earlier run of the first 16 shapes on 5.9.1, where the one box was S09's and held the act |
| `results/setup-filter.txt` | What the page's filter takes out of S03, S06, S13 and I11, at 5.35.2 and on the patch |
| `results/first-acts.txt` | §2.5's counts |
| `results/core-suite.txt` | The core suite on the patch: totals and every failure |
| `results/random.txt`, `results/mutations.txt` | What the random check and the breaks gave on R1's code |
| `prototype/setup-boundary.patch` | §4.2 to §4.5, the sixth cut, on `895980fe`. No tests: the plan's §5 lists them |
