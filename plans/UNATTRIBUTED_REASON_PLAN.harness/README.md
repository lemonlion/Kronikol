# Harness for `UNATTRIBUTED_REASON_PLAN.md` (#181)

Everything the plan marks RUN, with its output in `results/`. The scripts are .NET 10 file-based apps against packages published on
nuget.org, and Python and Node scripts with nothing to install but Playwright. Paths in the results are cut to `<folder>`. For the
prototype, each script was compiled against a published version and the prototype's `Kronikol.dll` put in its output.

| What | Run it with | Output |
|---|---|---|
| `repro/drop-unattributed.cs`: the issue's own script, verbatim (4.31.0). For 5.35.2, change the version and add `options.CompressTestRunReport = false;` after the reports folder, since 5.x writes the compressed file and the script reads the plain one | `dotnet run --file drop-unattributed.cs -- <empty folder>` | `repro-4.31.0.txt`, `repro-5.35.2.txt` |
| `probes/probes.cs`: twelve cases, `a` to `l`: what the filter was asked about, the diagnostics, and where each call ended (§2.2, §2.3) | `dotnet run --file probes.cs -- <folder> [a,b,...]` | `probes-a-to-l-5.35.2.txt` |
| `probes/by-answer.cs`: probes `m` and `n`, a call whose answer alone two tests claim, made while both ran and before either began (§2.3) | `dotnet run --file by-answer.cs -- <folder>` | `by-answer.txt` |
| `probes/page.js`: what a rendered report tells its reader, for probes `a` and `b` | `node page.js <TestRunReport.html>` (the first line names a Playwright on the machine that wrote it) | `pages-a-and-b-5.35.2.txt` |
| `probes/setup-id.cs`: a start-up kept under an id of its own and under the tap's fallback id, with and without a filter and a fold (§2.6) | `dotnet run --file setup-id.cs -- <folder>` | `setup-id-5.35.2.txt`, and with the patches in `on-5.37.4.txt` |
| `probes/setup-answer.cs`: a start-up call answered during a test that claims its data, under either id (§2.6) | `dotnet run --file setup-answer.cs -- <folder>` | `setup-answer.txt` |
| `history/history.cs`: one test making the same calls in every run, a sweep beside it in the runs marked `S` (§2.4) | `dotnet run --file history.cs -- <folder> "------S"`, then `kronikol query history <folder>/run6 --history <folder>/ledger/history.jsonl` | `history-one-contested-run-5.35.2.txt`, `history-clean-run-after-5.35.2.txt`, `history-every-other-run-5.35.2.txt` |
| `history/history-r3.cs`: the same on the R3 prototype; `X` is a run where the test really makes another call | as above, against a tree with the patches applied | `history-r3-prototype.txt` |
| `history/shard-r3.cs` and `history/shard-old.cs`: two shards of the same runs, one on the R3 prototype and one on 5.16.0, for a history folded from both and for the size of a fragment (§3.5) | each as above, then `kronikol history record <both fragments of a run> --history <ledger>`, run by run | `history-bridges-5.37.0.txt` |
| `history/lines-r3.cs`: 521 contested calls on the prototype: the two lines, whole and as `summary` cuts them (§3.3) | as above | `lines-at-1042-prototype.txt` |
| `grading/grade.py`, `grading/contest.py`: ways of giving a downstream call to a test, graded on the test it belongs to (§2.5) | `python contest.py <this folder> <decoded report>...`; the reports are the `*-report` artifacts of the reference consumer's CI, decoded with `kronikol decode` | `grading-two-claimants.txt`, `grading-every-running-test-a-candidate.txt` |
| `prototype/*.patch`: R1, R2 and R3's history half. They apply in that order to 5.37.4 (`6d0f51be`) | `git apply` | `on-5.37.4.txt` |
| `facts/*.cs`: the facts of §4.1 and §4.2 as they ran there, and `facts/mutate.py`, which compiles every mutation into one build, each switched on by `KRONIKOL_MUTANT` (§4.4) | copy into `tests/Kronikol.Tests/Ingestion/` | `mutations.txt` |
| `generated/`: random ingests on 5.37.4 and on the prototype, and what differs (§4.5). `Program.cs` is #179's generator (`ATTRIBUTION_COUNTS_PLAN.harness/unchanged/`) with a start-up window and the new option added. `compare.py` works the reasons and figures out again, on the reading of the rules that #179's `compare.py` holds, which it takes from that file | build `generated.csproj`, then `run.sh <its output> <work folder> <the release's Kronikol.dll> <the prototype's>` | `generated.txt` |
| The classes of ingest tests that need no other project, #179's own among them, on the prototype (§4.5) | the test project with the patches applied, a class filter for each | `existing-ingest-tests.txt` |
| The scripts above whose output names 5.35.2, again on the published 5.37.0 and on 5.37.4 (2026-12-28) | as above | `on-5.37.0.txt`, `on-5.37.4.txt` |
| The side defect of §8 | `kronikol ingest none.ndjson --allow-empty -o out` | `allow-empty-5.35.2.txt` |

**On the release.** `facts/mutate.py` and `generated/` follow the code as it was released (5.46.0). The prototype patches are as they were.

**The grading.** The reports are of run 52089274371 (2026-12-27): LightBDD in memory and in Docker and Reqnroll in memory, which run
scenarios side by side, and xUnit in memory and in Docker, TUnit and NUnit in memory, which hardly do. The test's own calls keep their
test, as an HTTP tap reads it off a header. Every call the service made has its test hidden, as a database tap records it. A call's
true test is the scenario the in-process tracking filed it under. `contest.py` takes each call made inside two or more tests and each
other test running at that moment in turn, as the two tests that claim it. No report had a background call, so the rules were never
offered a call that is nobody's, and would do no better with some.

**Traps met here.** `page.js` first waited a fixed time, and on a busy machine it read a page that had not opened its scenarios yet, so
it printed blank names. It now waits for them. And Windows' storage clean-up takes old files out of Temp while the disk is low. A test
run whose runner DLL it had taken printed no total and could be read as a pass. Check that every run prints its total.
