# Harness: LARGE_SHARDS_MERGE_PLAN.md (#244)

Everything here was run on the owner's Windows 11 machine (64 GB of memory, .NET SDK 10.0.300) on 2026-12-07, against
`25935400` (5.35.0's `src/`) unless a file says otherwise. Generated shards and merge outputs (gigabytes) are not committed; the
scripts make them again.

| File | What it is | Plan section |
|---|---|---|
| `probes/limits.cs` | A stream that generates JSON as it is read and cannot seek, read four ways: `StreamReader.ReadToEnd`, `JsonDocument.Parse(Stream)`, `JsonSerializer.Deserialize(Stream)`, a `Utf8JsonReader` over a refilled window. `dotnet run probes/limits.cs -c Release -- <mode> <megabytes>` | 2.1, 2.2 |
| `results/limits-2026-12-07.txt` | Its output at 1,103 MB for each mode | 2.1, 2.2 |
| `probes/utf8.cs`, `results/utf8-2026-12-07.txt` | What 5.35.0's text path and a byte path make of invalid UTF-8 inside a JSON string, and of a UTF-8 byte order mark | 5.3 |
| `probes/strings.cs`, `results/strings-2026-12-07.txt` | What 5.35.0's `Parse(string)` throws for a lone surrogate and a leading U+FEFF, what a throwing UTF-8 encoder throws, and which of two repeated keys `TryGetProperty` finds | 5.1, 5.3 |
| `probes/gen_shards.py` | Makes a mergeable shard of a given JSON size from a template report: features copied with fresh names, the consumer's scenarios per byte, bodies enlarged; writes `.json` or `.krkl` | 2.3, 5.5 |
| `probes/run_merge.ps1` | Runs one `kronikol merge`, samples its working set every 100 ms, records exit, time, peak, output sizes and the end of stderr | 2.3, 5.5 |
| `probes/composition.py`, `results/composition.txt` | Bytes of a decoded report by key, and how much of each scenario's diagram text is a copy of its own bodies | 2.6 |
| `probes/html_frames.py`, `results/html_sizes.tsv` | The plain page and the diagram pieces inside a written HTML report, against the JSON | 2.5 |
| `probes/prototype.diff` | The streaming reader of §5, as measured: `MergeableReportReader.Read(Stream)` and its window, on `25935400`; never committed | 5 |
| `probes/prototype-nosearch-switch.diff` | A test-only switch that turns the full search index off in `kronikol merge`, to size its share | 2.5 |
| `results/baseline.tsv`, `results/prototype.tsv` | Every merge run: inputs, JSON bytes, exit, seconds, peak working set and private bytes, output sizes; the heap-capped runs | 2.3, 5.5 |
| `results/failure-stacks.txt` | Where each failed run stopped (stack traces) | 2.5 |
| `results/identity.txt` | The prototype's outputs compared byte for byte with 5.35.0's on every pair 5.35.0 can read; the 515 existing facts run on it | 0, 5 |
| `results/p4_shard_chars.txt` | The full-size first shard's length in characters, against the string limit | 2.1 |
| `results/commands.txt` | Every command behind the numbers above | all |
| `results/linux-acceptance.txt`, `results/linux/` | The full-size pair merged in a podman Linux container limited to 8 GiB and to 7,700 MiB: 5.35.0's code and the streaming reader; `run.sh` is the container script, the logs are per run. 5.35.0's abort leaves a 2.3 GB WSL crash dump under `%LOCALAPPDATA%\Temp\wsl-crashes\`: delete it after a run | 5.5 |
| `results/linux-acceptance-2.txt` | The second Linux round at 7,700 MiB: 5.35.0 on the full-size pair (exit 134); the streaming reader on a pair of 1,622,690,343 characters (exit 0); 5.35.0 on the same total in three shards (exit 0); the streaming reader on shards built from BreakfastProvider's report, with internal flow (exit 99 at 7,700 MiB and 8 GiB; on Windows with no limit, exit 1 at `CompressedPage.Raw`) | 0, 2.5, 5.5, 10 |
| `probes/gen_shards_bp.py`, `results/composition-bp-shards.txt` | The generator built on BreakfastProvider's report: each copy's segment ids, links, holder tables, `sameAs` and whole-test-flow keys remapped together; the shares of the shards it made | 2.5 |
| `probes/prototype-diag-switch.diff` | A test-only print of the internal-flow map's length and of the exception, used to find the third wall | 2.5 |

The shards for the merge runs come from `../SERVICE_CARD_PLAN.harness/inputs/examples-5.8.0/ReqNRoll.xUnit3/TestRunReport.krkl`, decoded with the built tool's
`decode`, with `mergeableFormatVersion` added by the generator. BreakfastProvider's report for `composition.py` came from a local
build of its Reqnroll lane (Kronikol 4.26.4), which is not committed; `results/commands.txt` names both inputs.
