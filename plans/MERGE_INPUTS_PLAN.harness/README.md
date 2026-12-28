# Harness of `MERGE_INPUTS_PLAN.md`

Everything the plan marks RUN comes from here. The scripts write only into the work folder they are given, and read the repository's own
fixtures. On Windows `repro.py` (C11) and `repro_verbs.py` (V5 to V7) deny one folder they made to the current user, and undo it at once.

| Script | What it answers | Output in `results/` |
|---|---|---|
| `repro.py` | What `kronikol merge` does with 42 folders, one of which takes two versions: the issue's, names, patterns, strays, damaged shards, a merge beside its shards. C36 to C41 came with the review of the finished code: shards that are not there, or not where a merge looks | `results-5.35.2.txt`, `results-prototype.txt`; `issue-example-5.28.txt` is C1 and C3 on the release before the fix and the one with it |
| `runs.cs`, `repro_runs.py` | What the published package writes under eight sets of options, what a merge makes of each folder, and the first root keys of every JSON file | `results-runs-5.35.2.txt` |
| `repro_verbs.py` | The same question for `history import`, `query diff --baseline`, `query`, `history record` and `ingest`, and a link that leads back up. V10 to V16 came with the release: other tools' files among CTRF documents and Allure results, two files in `baseline/` that may be it, and a capture called `history.jsonl` | `results-verbs-5.35.2.txt`, `results-verbs-prototype.txt` |
| `issue_rule.py` | How the issue's whole suggestion would treat every JSON file of a checkout | `real-folders.txt`, with three folders of a real CI run and a checkout |
| `ticks.cs` | How often a duration read back with `TimeSpan.FromSeconds` is not the one written | `ticks.txt` |
| `fixpoint.cs` | How often a file that an older version merged once or twice still matches its shards, compared after one cut and after as many as change anything | `fixpoint.txt` |
| `cost.py` | What a sweep over 1,000 new strays costs, the first time and the next | `sweep-cost.txt` |
| `opens.py` | What the first open of a new file costs on this machine, whatever opens it | `opens.txt` |
| `same.py` | Which files of two merges differ, and where | `same.txt` |
| `mutate.py` | Whether each part of the change has a fact that fails without it, in 96 deliberate breaks. The script is the release's, and the prototype's run is kept | `mutants-release.txt`, `mutants.txt` |
| `parts.py` | Runs the compiled core suite in parallel parts against the prototype's DLLs, and adds the totals up | `core-suite.txt` |

`red.txt` is the new facts on 5.35.2's code, `linux.txt` the same facts on Linux with the prototype, `cost.txt` what the content test costs a file, and
`java-fragments.txt` two real fragments of Kronikol4J's, merged by 5.35.2 and by the port. Those two need files that are not in this repository.

**The release's own runs** are beside the plan's: `results-5.37.0.txt` and `results-verbs-5.37.0.txt` on the last version without the fix,
`results-release.txt` and `results-verbs-release.txt` on the release, `same-release.txt` for what two versions make of the same shards, and `red-5.37.0.txt` and
`linux-release.txt` for the facts.

## Running them

```bash
dotnet tool install Kronikol.Tool --version 5.35.2 --tool-path <tools>
python repro.py --kronikol <tools>/kronikol --repo <repository root> --work <new folder>       # --only c03,c18 for some
dotnet run --file runs.cs -- <runs folder>
python repro_runs.py --kronikol <tools>/kronikol --runs <runs folder> --work <new folder>
python repro_verbs.py --kronikol <tools>/kronikol --repo <repository root> --runs <runs folder> --work <new folder>
```

The cases do not depend on each other and run side by side, so each script takes about a minute on a quiet machine. Timings in the output
are from a machine that other builds kept at full load, and say nothing.

## The prototype

`prototype/r1.diff` and `prototype/r2.diff` apply to `895980fe` in that order with `git apply`, facts included. They were the evidence that
the design works, and the release began with them. §14 of the plan says where it went another way.
