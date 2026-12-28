# RECORDED_ADDRESS_PLAN harness

What [`RECORDED_ADDRESS_PLAN.md`](../RECORDED_ADDRESS_PLAN.md) measured, and how to measure it again. Written 2026-12-27 at 5.35.2
(`16559d9f`). The probes run on the published 5.35.2 packages and tool unless a line says the prototype.

The `.cs` probes are .NET 10 file-based apps: `dotnet run --file probes/<name>.cs` in a folder of their own. The scripts are for Git Bash or
a Linux shell. The Linux runs used Microsoft's `dotnet/sdk:10.0` and `11.0` images under podman.

## The issue, before and after

| Path | What it is |
|---|---|
| `probes/end-space.cs` | Writes the two runs (`old`, `new`) the plan's examples come from: the issue's four calls, two paths that differ in an end space, a failing scenario beside its passing neighbour, and the same calls as an ingest feed. |
| `probes/before-after.sh` | Every verb over those runs, with the tool it is given. |
| `results/before-5.35.2.txt`, `results/after-prototype.txt` | Its output with the published tool and with the prototype's. After a release, the published tool's output must equal the second. |
| `results/issue-linux.txt` | The issue's four calls, listed by the published tool on Linux (`probes/linux-ingest.sh`). |
| `probes/unseen.cs`, `probes/unseen-show.sh` | Nine addresses holding spaces and formatting characters a line cannot show, through the listing, `route`, `grep` and `http`. |
| `results/unseen-5.35.2.txt`, `results/unseen-after-prototype.txt` | Before and after. A `\|` marks each line's end. |

## What reading the text back loses

| Path | What it is |
|---|---|
| `probes/roundtrip.cs`, `results/roundtrip-*.txt` | The first sweep: 289 escapes in nine positions. |
| `probes/roundtrip-inverse.cs`, `results/roundtrip-inverse-*.txt` | The plan's table (§2.3): 9,174 addresses and a million random ones, read plainly and with the repair, on Windows, on Linux, and on Linux under .NET 11. |
| `probes/text-stable.cs`, `results/text-stable-windows.txt` | Whether a text read and written again is the same text, by kind of address. |
| `probes/net11-end.cs`, `results/net11-end-10.txt`, `-11.txt` | The .NET 11 fault (F12), on both runtimes, with what `HttpClient` asks for. |
| `probes/stored-text.cs`, `results/stored-text-net10-vs-net11.txt` | The same 9,174 addresses as .NET 10 and .NET 11 read them, and what differs. |
| `UPSTREAM_DOTNET_DRAFT.md` | The report of F12, filed as [dotnet/runtime#139934](https://github.com/dotnet/runtime/issues/139934) on 2026-12-28. |

## The other findings

| Path | What it is |
|---|---|
| `probes/siblings.cs`, `results/siblings-5.35.2.txt` | The wire and span views (F8), `url.full` (F9), and what each tracker records of a name with an odd character (F13). |
| `probes/relative.ndjson`, `probes/linux-ingest.sh`, `results/relative-*.puml`, `relative-linux.json` | A feed of relative addresses, ingested on both systems (F4). `relative-linux-after.puml` is the prototype's. |
| `probes/relative-merge.cs`, `probes/linux-relative-merge.sh`, `results/relative-merge-*.txt` | The same through a run and a merge, which was right already. |
| `probes/span-relative.cs`, `results/span-relative-*.txt` | A span whose URL is a path, as the live tap logs it and as ingest reads it (F4, F10). |
| `probes/dapper-sqlite.cs`, `results/dapper-sqlite-5.35.2.txt` | A SQLite file under a folder with an accent, as its run writes the address and as a merge does (F14). |
| `probes/validate.js`, `results/ajv-formats.txt` | A report against its schema with formats asserted (F11). Needs `ajv` 8 and `ajv-formats`. |
| `probes/count-addresses.py`, `results/rarity.txt` | How many of a real run's addresses hold any of this (§2.5). Counts alone: the reports are a consumer's data and are not here. |
| `probes/ingest-history.sh`, `results/ingest-history-*.txt` | What history says when the reader of a feed changes: one feed, two runs by 5.35.2, then two by the prototype (§5.7). |

## The release (5.35.4)

| Path | What it is |
|---|---|
| `results/r1-red.txt` | Which of its facts fail on 5.35.2's code, on Windows and on Linux, and which failed later: while it was built, and after its review. |
| `probes/shapes.cs`, `results/shapes-windows.txt`, `shapes-linux.txt` | 38 odd texts a feed can hold, as 5.35.2 reads them and as the shared reader's first form does. |
| `probes/every-file.cs`, `results/every-file.txt` | Every file a full run writes, in each data format, searched for an address without the space it ends in. It is a test class: put it into `tests/Kronikol.Tests/`, and name the output file in `EVERY_FILE_OUT`. The two finds in `History.run.json` are what rules 6 and 7 read, which saw the escaped path. |
| `results/after-5.35.4.txt` | `probes/before-after.sh` with the published 5.35.4. It equals `after-prototype.txt` but for the runs' own ids and one `--group-by path` row: the relative addresses logged as `orders%20` and `orders ` are both printed `orders%20` and count as one path. The prototype printed the second as `orders`. |
| `probes/mutants-release.py`, `probes/run-mutants-release.sh`, `results/mutations-r1.txt` | Its mutants, on a copy of the tree, behind an environment variable, and what catches each. |

## The second release (5.36.2)

| Path | What it is |
|---|---|
| `results/r2-red.txt` | Its facts without its fix: eight as CI ran them, and six more, added while its CI was queued, as they ran here. |
| `probes/fold-history.sh`, `probes/fold.ndjson`, `results/fold-history.txt` | What history says when `--merge-duplicates` starts folding a call it drew twice: ten runs into one ledger, six by the older tool. Run again with the fold's last form, by the published 5.35.4 and this release's build, on this feed and on one whose span view names the path alone: the same output. |
| `probes/fold-pairs.py`, `probes/fold-pairs.sh`, `results/fold-pairs.txt` | Fifteen pairs of a wire and a span view, ten of them one call and five of them two, through the published 5.35.4 and 5.36.2: 28 calls drawn and then the 20 there are, and nine exported `url.full` that are no URL and then none. |

## The prototype

| Path | What it is |
|---|---|
| `prototype/prototype.diff` | Everything it changes under `src/`, and both copies of `query.py`. Applies to `16559d9f`. |
| `prototype/RecordedAddressTests.cs`, `RecordedAddressExportTests.cs`, `changed-tests.diff` | Its facts: `tests/Kronikol.Tests/Tracking/`, `tests/Kronikol.Tests.Otlp/`, and two facts in `HistoryShapesTests` and one in `TcpTapTests`. They compile on 5.35.2's code too, so they run red there. |
| `probes/run-facts.sh` | Builds the three test projects of a tree and runs the facts. |
| `probes/linux-facts.sh` | The core facts on Linux, under .NET 10 or .NET 11. |
| `results/red-*.txt`, `results/green-prototype.txt` | The facts that fail on 5.35.2's code, on Windows and on Linux, and the totals on the prototype. |
| `probes/mutants.py`, `probes/run-mutants.sh`, `results/mutations.txt` | 32 mutants, built into one binary and switched by an environment variable. Run `mutants.py` on a copy of the prototype's tree, never on the tree itself. |
| `results/suite-prototype.txt` | The whole core suite on the prototype, with the four failures under load and their rerun. |

To try it: `git worktree add --detach <folder> 16559d9f`, then in it `git apply` both diffs, and copy the two test files to the folders above.
