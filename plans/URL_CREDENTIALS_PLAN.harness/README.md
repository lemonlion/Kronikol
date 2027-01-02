# Harness for `URL_CREDENTIALS_PLAN.md` (#221)

The probes behind the plan's claims, each with the result it gave on 2026-12-27, and what they gave when it was built. Every credential in them is made up. A `.cs`
file is a file-based app: `dotnet run --file <file>` with the .NET 10 SDK, from its own folder. One that names `#:package`
runs the published 5.35.2, and one that names `#:project` runs the source it sits in, so apply the prototype first.

| Folder | What it asks | Result |
|---|---|---|
| `p1-lands` | Which files of a run hold a credential that a real SDK client sent, with `Secrets()` on: 27 rows, one credential each | `scan-5.35.2.txt`: 17 rows, up to 7 files. `scan-prototype.txt`: none. `compare.txt`: both builds record the same history lines and card behaviour |
| `p1-lands/at-5.45.4` | The same on the published 5.45.4 and on R1, with redaction on, with templates of the suite's own, and off | `scan-pub.txt`: 16 rows, 17 with templates. `scan-r1.txt`: the fragment and the card hold none. `compare.txt`: the same history lines and card behaviour in both |
| `p2-rules` | Whether replacing a value, or dropping its parameter, moves a call's line under history rules 6 to 12, and what a `Custom` hook can reach | `result.txt`: replacing moves none, dropping moves it under all seven; the marks keep the key |
| `p3-uri` | What `System.Uri` makes of `[REDACTED]`, of a replacement with `&` or `#`, and of an address built twice | `result.txt` |
| `p4-proxytap` | What ProxyTap writes to a capture file, with the process-wide policy on | `result.txt`: the header is redacted and the query is not. `proto/`: neither is kept |
| `p5-names` | Which parameter and header names carry credentials in public APIs (APIs.guru, by provider) | `names.txt` (what was read), `tally.txt`, `folded.txt`; `headers.txt` is a sample of its own. `names.py` and `headers.py` fetch the definitions again, which takes about a minute |
| `p6-label` | Whether a redacted address draws right in a diagram, linked and plain, on the Java engine and in the page | `result.txt`, `page/result.txt`. `page/read.js` needs `playwright-core`, or `PLAYWRIGHT_CORE` set to its folder |
| `p7-policy` | Exact cases, 200,000 generated addresses, and the cost of a record | `result.txt`; `cost/` is 5.35.2's cost |
| `p8-redirect` | Whose address a response records after a redirect | `result.txt`: the redirect's target |
| `p9-diff` | Whether `kronikol query diff` still pairs calls between an old report and a redacted one, and what the wiki's own check counts | `result.txt`: yes, on the shape. `wiki-check.txt`: 0 for a key only the fragment holds |
| `p10-otlptap` | What the OTLP receiver keeps of a span's `url.full` | `result.txt`: all of it, in a file and in the store. `proto/`: none |
| `p11-actions` | Where the label, page address and note of an ingested browser action go | `result.txt`: the label reaches the ledger. Run `kronikol ingest cap.ndjson --tests tests.ndjson -o out` with `KRONIKOL_HISTORY` naming a file, then `look.py` |
| `p12-torn-line` | What `ingest` says of a line cut short | `result.txt`: 5.35.2 quotes 80 characters of it, password included, on the console and in three files. The prototype names it |
| `p13-bodies` | Whether the two patterns the plan gives for bodies work on the published 5.35.2 | `result.txt`: 6 of 6 |
| `p14-base` | Whether addresses made from a base address, a builder or with escapes keep everything but the credential | `result.txt`: 11 of 11 |
| `p15-frozen` | The history lines 5.35.2 writes for 13 addresses, which fact 12 is held to: `dotnet run --file frozen.cs -- <Kronikol.dll of 5.35.2>` | `result.txt` |
| `p16-beside` | Where a connection string .NET cannot split, a failure's message and a span's name go: `kronikol ingest cap.ndjson --tests tests.ndjson --spans spans.json -o out` with `KRONIKOL_HISTORY` naming a file, then `look.py` | `result.txt`: 5.35.2 puts the first in seven files, the ledger among them. The prototype keeps none |
| `mutations` | Which fact catches each deliberate mistake: `python mutate.py <repo> <results.txt> [id ...]`, after building `tests/Kronikol.Tests` | `core.txt`; `taps.py` does the same for the taps and the command line, in place: `taps.txt`. `red-on-5.35.2.txt` is what the finished tests say of 5.35.2. `mutate-r1.py` and `r1-5.45.5.txt` are R1's, on the code as released |

`prototype.patch` is R1 and R2 with their tests, on `16559d9f`:

```bash
git apply plans/URL_CREDENTIALS_PLAN.harness/prototype.patch
```
