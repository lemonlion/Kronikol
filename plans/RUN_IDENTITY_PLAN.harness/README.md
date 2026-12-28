# Harness: RUN_IDENTITY_PLAN.md (#230)

Everything here was run on the owner's Windows 11 machine on 2026-12-27 and 2026-12-28, against the published 5.35.2, the prototype on
`16559d9f` (5.35.2's `src/`), or the code that was released as 5.36.5. A CI provider's environment is set by hand: every CI row is a
simulation, never a real runner.

| File | What it is | Plan section |
|---|---|---|
| `probes/run.cs` | One test run per process, as a test host ends one: it logs its calls and writes the standard reports. `run <folder> [--suite N] [--run-id ID] [--at ISO] [--plain] [--no-merge-data] "name\|pass\|ms\|METHOD:path:service,..."...` | 2 |
| `probes/lib.sh` | What the probes share: a provider's variables, the ids a consumer sets, the padding scenarios, reading a ledger | 2 |
| `probes/every-verdict.sh <gh\|ado\|gitlab\|local\|gh-custom>` | Six recorded runs, then a seventh that changes something for every verdict: the merge before and after the record, then `query history`, `query failures`, `history gate` and `history import` over the merged report and over a shard's data file copied alone | 2.1 to 2.5 |
| `probes/labs_verdicts.py` | Which scenario carries which verdict on a merge's labs page | 2.2 |
| `probes/shards.sh <gh\|gitlab\|local\|local-auto>` | The same question for a run of two shards; `local-auto` is the default off CI, where each process appends its own line as it ends | 2.6 |
| `probes/rerun-failed-jobs.sh <broken-first\|steady-first\|all> [fail\|pass]` | GitHub's "Re-run failed jobs" and "Re-run all jobs" on two shards: the merge, the gate and `query history` in attempt 1, in attempt 2 before it is recorded, and after; and the re-run shard gated alone | 2.7, 2.8, 5.7 |
| `probes/stale-fragment.sh` | A run with history off in the folder of one that had it on, the runs not kept | 2.9 |
| `probes/older-than-the-ledger.sh` | A report of run 3 of 8 gated again: with its line in the ledger, after a prune that dropped it, and never recorded | 5.4 |
| `probes/other-claims.sh` | The single readings the plan quotes: 5.35.2's tool on a report with the new key, an import made with `--run-id`, an import of a merge of two runs, a run older than the gate's window, what the files say, a merge of a folder with no data file | 2.3, 5.1, 5.9, 8 |
| `probes/review/*.sh` | The sequences the plan's independent reviewer tried, one a file, each with its question at the top; and `retry-that-fails-again.sh`, tried after it | 2.4, 2.9, 2.10, 5.3 to 5.8 |
| `probes/a-run-is-as-it-was.sh` | Eight runs, written by the release before and by this one, on GitHub Actions (the seventh run again as a second attempt), off CI and under a `HistoryRunId`: the ledger, the fragments, `Run.json` and the digests compared byte for byte | 7 (T31) |
| `probes/all.sh <label>` | Every flavour of `every-verdict`, `shards` and `rerun-failed-jobs`, a few at a time; `ONLY=<pattern>` picks some, `REUSE=1` keeps the test runs of the last time | all |
| `random/*.py` | Random folders of months, weeks of runs and ledgers, made by hand, each read by the tool and by an oracle written from the plan and not from the code, by the second reviewer of the code: `fuzz_import` (what an import writes against what the runs were, and against `record`), `fuzz_mixed` (the same over two library versions, byte for byte), `fuzz_runid` (`import --run-id`), `fuzz_prior` (which earlier runs a reading takes), `fuzz_read` (a report read when it ended, once recorded and at the end of the week). `K=<tool> SW=<scratch> python fuzz_import.py <seed> <worlds>` | 5.3 to 5.7, 5.10 |
| `mutations/mutate.py`, `mutations/mutations.tsv` | Each rule of the design undone in the source, one at a time, and the facts that caught it. The whole table takes an hour; in four worktrees at a time, a quarter of that (`mutate.py <worktree> <scratch> 1/4`), and `together.py` lays the four tables together | 7 |
| `prototype.diff` | The design of plan section 5 as first measured, on `16559d9f`; never committed to `src/`. `KRONIKOL_PROTO_Q1=yes` switches on the recommended answer to Q1 | 5 |
| `wiki-recipe.diff` | The correction to the two wiki recipes that named a file a run no longer writes, on wiki `4f39b4c`; published 2026-12-27 as `3786d74` | 8 |
| `results/*-5.35.2.txt` | The published library and tool | 2 |
| `results/*-prototype.txt` | The prototype's library and tool | 5.9 |
| `results/*-release.txt` | The released library and tool, and `*-release-old-library.txt` 5.35.2's reports read by the released tool | 5, 7 |
| `results/*-old-library-new-tool.txt` | The published library's reports read by the prototype's tool | 5.3, 5.8, 5.9 |
| `results/rerun-failed-jobs-prototype-q1-yes.txt` | The re-runs with the recommended answer to Q1 | 5.7 |
| `results/older-than-the-ledger.txt`, `results/other-claims.txt`, `results/review-cases.txt` | Both tools | 5.3 to 5.9 |
| `results/github-rerun-artifacts.txt` | What public runs list after a re-run, read through the GitHub API | 2.7 |
| `results/core-suite-prototype.txt` | What the core suite says of the prototype | 5.9 |

To run them again:

```bash
cd probes
dotnet tool install Kronikol.Tool --version 5.35.2 --tool-path /tmp/k
dotnet build run.cs -o /tmp/r                     # or with #:project pointing at a checkout, for a prototype
K=/tmp/k/kronikol R=/tmp/r/run SW=/tmp/w ./all.sh 5.35.2
OLD=/tmp/k/kronikol NEW=<the prototype's tool> ROLD=/tmp/r/run RNEW=<run.cs on the prototype> SW=/tmp/w ./review/import-shards.sh
```

`stale-fragment.sh`, `other-claims.sh`, `older-than-the-ledger.sh` and the review's are run by themselves; `review/pruned-known-failure.sh`
wants `review/line-left-twice.sh` run first. A process start costs one to two seconds and a flavour takes about 25 of them, so the whole set
is one to two minutes at six at a time on an idle machine.
