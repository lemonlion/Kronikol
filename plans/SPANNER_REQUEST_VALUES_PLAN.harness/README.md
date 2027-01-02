# SPANNER_REQUEST_VALUES_PLAN harness

What [`SPANNER_REQUEST_VALUES_PLAN.md`](../SPANNER_REQUEST_VALUES_PLAN.md) measured, and how to measure it again. Written
2026-12-27 at 5.35.2.

| Path | What it is |
|---|---|
| `probe/Program.cs` | The real Google.Cloud.Spanner.Data 5.12.0 client and the EF Core provider 4.0.0, through Kronikol's interceptor and through its ADO.NET wrapper, at `Detailed` and at `Raw`. A recorder around the interceptor prints each request as sent, beside the note recorded for it. The last section, `readers`, asks the readers of a note what they make of it |
| `probe/Prototype.cs` | Holds the prototype to the plan's rules: on the requests above, on random ones (seed 203), and on commits of up to 20,000 rows |
| `prototype/SpannerRequestFormatter.cs` | R1's request formatter and value writer, as a working prototype |
| `prototype/CaptureHint.cs` | R1's hint, which reads the statement and not the values, as a working prototype |
| `prototype/SpannerRowCollector.cs` | R2's reader of a streamed answer, as a working prototype |
| `results/today-5.35.2.txt` | The probe on the published 5.35.2 packages, against `Spanner.InMemoryEmulator` in the same process |
| `results/today-5.35.2-google-emulator.txt` | The same against Google's emulator 1.5.63: the DML count and the split value |
| `results/answers-google-emulator.txt` | R2's prototype beside today's notes, on Google's emulator |
| `results/answers-google-emulator-tokens.txt` | The same with resume tokens put on the messages, where a join made at the end of the stream doubles the text |
| `results/batch-fails.txt` | A batch whose second statement fails, drawn as a success |
| `results/prototype-real-requests.txt` | R1's notes for the real client's requests, and the rules held on them |
| `results/prototype-offline.txt` | The rules on random requests, the sizes of notes, and values at their edges |
| `results/r1-acceptance.txt` | The probe on R1's build (`-p:OnBuild=true`), before its tag: the notes of §5.2 through the real client and EF Core, the keys and the guard |
| `results/r2-acceptance.txt` | The probe on 5.47.1's build, R2 and R3, before its tag: against Google's emulator, where a value comes in four messages, with and without resume tokens; and the observers' 1,000 pairs, in process |
| `results/requests.ndjson` | The requests the client sent, one a line, for the plan's facts to parse: the protobuf bytes in base64, each checked to read back equal, and the JSON to read |
| `results/demo-breakfastprovider-5.14.0.txt` | The Spanner calls in the reference consumer's published report |
| `probe/Picture.cs`, `picture/shot.js` | Make a report of the issue's calls with today's notes and with R1's, on the published package's page, and photograph its diagrams |
| `picture/*.png`, `picture/shot.txt` | The pictures: today, after R1, and after R1 for a commit of 5,000 rows. The text file has each diagram's size and lines, that commit as 5.35.2 draws it among them (2,389 px tall, so its picture is left out) |

## Running it

From `probe/`, with the .NET 10 SDK and nuget.org. The in-process server needs no Docker.

```bash
dotnet run                                   # every step, on the published packages
dotnet run -- mutations ef                   # the steps whose names contain a word
dotnet run -- offline 40000                  # the prototype on random requests: no server
dotnet run -- mutations statement batch: read low-level ef prototype    # and on the real client's
dotnet run -p:OnBuild=true                   # this worktree's build, without the prototype: the plan's acceptance

# the pictures: history off, or the report adds a line to the repository's own ledger
KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off dotnet run -- picture ../results/requests.ndjson <folder>
node ../picture/shot.js <folder>/TestRunReport.html <out>     # needs playwright-core and its Chromium; the path is in the script
```

Against Google's emulator, which the probe does not start:

```bash
curl -sSO https://storage.googleapis.com/cloud-spanner-emulator/releases/1.5.63/cloud-spanner-emulator_linux_amd64-1.5.63.tar.gz
# unpack it on Linux or in WSL, then: ./gateway_main --hostname 0.0.0.0 --grpc_port 19310 --http_port 19320
KRONIKOL_PROBE_EMULATOR=127.0.0.1:19310 dotnet run
KRONIKOL_PROBE_EMULATOR=127.0.0.1:19310 KRONIKOL_PROBE_TOKENS=1 dotnet run -- chunk
```

## Reading the results

- `sent` is what the client sent, without its session and transaction fields and cut at 1,500 characters. `requests.ndjson` has the
  whole messages. `request` and `response` are Kronikol's records. `proposed` is R2's prototype.
- Times in `prototype-offline.txt` are from a machine running other builds, so only their order of magnitude means anything. The
  character counts are exact.
- The "uncapped" column has the prototype's shortened first line. With 5.35.2's it is about 74,900 characters longer at 5,000 rows.
- The number of swapped answers in `today-5.35.2.txt` changes from run to run, as it depends on the order of a hash table: 478, 510
  and 490 of 1,000 in three runs.
- The prototype compiles against Google.Cloud.Spanner.V1 5.0.0, the package's floor. That was a build of the two files on their own.
