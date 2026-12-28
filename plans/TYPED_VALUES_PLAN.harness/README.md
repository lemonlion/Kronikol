# Harness for TYPED_VALUES_PLAN (#168)

Measured on 2026-12-27 on Windows 11 with the published 5.35.2 packages and `Kronikol.Tool` 5.35.2, at `895980fe`. Other
sessions were building on the same machine all evening, so no wall-clock time here means anything. Counts and allocations do.

Copy a folder outside the repository before running it: a file-based app inside it imports `Directory.Build.props`.

## matrix/

| File | What it does |
|---|---|
| `make.py` | `report(path, calls)` writes the smallest `TestRunReport.json` the tool reads: one scenario, one call per entry |
| `matrix.py` | Writes `matrix.json` and `matrix.jsonl`: 66 clauses over 27 values, each with the right answer |
| `verbs.py` | Writes `verbs.json` and `verbs.jsonl`: `values`, `--stats`, `--keys`, `--path`, `grep --number` over typed values |
| `probe.cs` | Runs every line of a `.jsonl` in one process against the `Kronikol.dll` in a folder, through the public `QueryCommand.Run`, and marks a wrong answer SILENT when nothing was said on stderr |
| `results-5.35.2.txt`, `verbs-5.35.2.txt` | The published engine: 46 of 66 wrong, 39 silent |
| `results-prototype.txt`, `verbs-prototype.txt` | The prototype: 0 wrong |

```sh
dotnet tool install Kronikol.Tool --version 5.35.2 --tool-path kt
python matrix.py && python verbs.py
dotnet build probe.cs -o out
out/probe.exe kt/.store/kronikol.tool/5.35.2/kronikol.tool/5.35.2/tools/net10.0/any matrix.jsonl
```

For the prototype, copy that folder and put the prototype's `Kronikol.dll` in the copy. `--service` matches a substring, so no
service in a matrix may be named inside another's name: the first version of this one counted two calls for one.

## issue-table/

`issue-table.cs` makes the issue's four calls at the default verbosity against a real server and prints what was recorded; `show.py`
prints the table and writes a report of it. Put these lines above it for each driver:

- 3.x: `#:package MongoDB.Driver@3.12.0` and `#:package Kronikol.Extensions.MongoDB@5.35.2`
- 2.x: `#:package MongoDB.Driver@2.30.0` and `#:package Kronikol.Extensions.MongoDB.V2@5.35.2`
- both: `#:property PublishAot=false` and `#:property JsonSerializerIsReflectionEnabledByDefault=true`

The server was `mongo:7.0` started by `MONGODB_DETAILED_PAYLOADS_PLAN.harness/b-wire-shapes/start-mongo.sh`. On a busy machine that script timed
out before its `mongosh` answered, so the probe initiates the replica set itself. `results-5.35.2.txt` holds both drivers.

## real-reports/

Three scripts that read a `TestRunReport.krkl` (Python 3.14, for zstd): `census.py` counts the forms numbers and dates take in each
category's distinct bodies, `dates.py` how one moment is written and how often text order is not time order, and `paths.py` at how many
paths one field sits. `differential.py` writes four questions for every scalar path of a report, `probe.exe`
answers them on two engines, and `diffcmp.py` lists each answer that differs. It was run with every second question alone, which is
`values` and `!=` and never `=` or a quoted literal; `differential/` asks all of it. The reports are BreakfastProvider's CI artifacts `nunit-in-docker-report` and `nunit-in-memory-report` of run 405,
written by Kronikol 5.14.0. They are not kept here: `gh run download` fetches them until they expire.

## cost/

`big.py` writes a report of 500 calls answered with 60 documents each. `cost.cs` loads two builds of the engine into one process and runs
each query on them in turn. Read the MB column, and compare Release with Release: a Debug build of the same code allocates 40% more, because
its iterators keep every local. `results.txt` is both in Release. `turns.cs` (2026-12-28) measures time as well on a machine that is never
idle: two engines in one process, turn and turn about on each query, and each round's own ratio. `descend.cs` does the same for `..` and the
path it stands for, in one engine (`results-r2.txt`).

## differential/ (2026-12-28, on 5.37.0)

What the implementation answers otherwise than the last release, and whether each kind is meant.

- `grid.cs` runs both engines' `QueryCommand.Run` over 85 values, 8 operators and 93 literals and prints every kind of difference with
  examples, and whether the new engine said anything of it. The first grid had 48 values and 56 literals, and no value in it could show
  the two regressions the review found (plan §12.2): a grid finds nothing it does not hold. `results-grid.txt`.
- `real.cs` calls the two `WhereClause`s themselves over every body of a real report: each scalar path of a service, up to three of its own
  values, eight operators, bare and quoted, silent changes apart from those a line stands with. It is compiled as `Kronikol.Tests`,
  which the engine's internals are visible to. `results-real.txt`, three lanes of BreakfastProvider's CI run 405.

## dynamodb/ (2026-12-28)

`dynamo.cs` makes calls with the AWS SDK, tracked by Kronikol, against DynamoDB Local
(`podman run -d --rm -p 8168:8000 docker.io/amazon/dynamodb-local`), and writes them as a report. `results.txt`.

## mutants/ (2026-12-28)

`mutants_r1.py <worktree> on` breaks every rule of the first release once, each behind `MUTANT=<n>` in one build, and `off` takes them out
again. `mutants.sh` runs the facts once for each. `results-r1.txt`. `mutants_r2.py` and `results-r2.txt` are the second release's.

## prototype/

`typed-values.patch` is both releases against `895980fe`, and `TypedValueQueryTests.cs` their facts
(`tests/Kronikol.Tests/Tool/`). `git apply` the patch and copy the file in. `red-5.35.2.txt` is those facts against the
published engine, 58 of 80 failing. The patch leaves out the help text, the skill, `query.py` and the wiki.
