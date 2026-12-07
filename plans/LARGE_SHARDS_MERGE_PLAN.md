# Large shards merge plan: #244

**Written:** 2026-12-07, at 5.35.0 (`v5.35.0`, `397fce0a`; main at `25935400`, whose `src/` is 5.35.0's). **Status: complete.**
Green-lit 2026-12-07, the owner's words: "Go with the recommendations and implement the plan in full" (each question of §9 answered
as recommended). R1 shipped as 5.35.1 and R2 as 5.35.2, both on 2026-12-07; #244 closed. Section 11 is the record, and the
leftovers (Q2, Q3, Q5) are in ROADMAP Appendix C.

Evidence labels: **RUN** (measured here, on this machine, by a probe in the harness), **READ** (in the source, `file:line` at
`25935400`), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #244, not re-measured). Wiki lines are at
`727e748`. Every RUN line has its probe and its output in [`LARGE_SHARDS_MERGE_PLAN.harness/`](LARGE_SHARDS_MERGE_PLAN.harness/README.md).

#244 reports that `kronikol merge` of two shards stops with `Out of memory.` and exit 134, writing nothing, because the merge reads
each shard's decompressed JSON into one string and the first shard's JSON is longer than a .NET string can be. It suggests parsing
from the stream, writing to the stream, holding payloads as bytes, and naming the shard that cannot be read.

The report's account of the first failure is right, and was reproduced here to the tenth of a second. Its first suggestion does not
get past that shard, though: the stream overload it names stops at 1 GiB, and the shard is 1.03 GiB. And the string is not the
cause. It is only where the cause shows first.

## 0. Summary

1. **The first wall is as reported (RUN).** A 1,103,000,000-byte JSON stream read with `StreamReader.ReadToEnd` throws
   `OutOfMemoryException` from `StringBuilder.ToString()` after 2.6 s. The issue saw `Out of memory.` 2.4 to 2.7 s in. A string
   holds at most 1,073,741,791 characters, and an unhandled `OutOfMemoryException` is what .NET prints as `Out of memory.` before
   it aborts (§2.1).
2. **The issue's first fix stops on the same shard (RUN).** `JsonDocument.Parse(Stream)` on a stream that cannot seek, which a
   decompressor's is, collects the document in one array that doubles as it fills. Doubling past 2^30 bytes overflows, and it
   throws `OverflowException` once the JSON passes 1,073,741,824 bytes. The first shard is 1,102,690,554 (§2.2). A seekable copy
   would get to 2 GiB and stop there: the limit moves, it is not removed.
3. **The root cause: the merge is the one reader of the data file that holds the whole file at once (READ, RUN).** It holds it
   three times over: as UTF-16 text (2 bytes a character), as a `JsonDocument` (the text again as UTF-8, plus a 12-byte row for
   every token), and as the model it builds, whose strings are UTF-16 again. The run that wrote the same file streams it to disk
   when it writes the default compressed file (4.32.0, `REPORT_FORMAT_PLAN.md` F14), and `kronikol query` has streamed it in since
   its first release (3.0.47, `ReportScanner`). The merge's reader began as `File.ReadAllText` (2026-06-20, `c9e4775d`), and 4.30.0
   swapped the file read for the decoder but kept the whole-text read, though its plan said it would "parse the decoded bytes" (§3).
   One sibling has the same fault on the run's side: a run told to write plain JSON (`CompressTestRunReport = false`) still builds
   its whole data file as one string (§2.4).
4. **What that costs, besides the ceiling (RUN).** On shards generated to the consumer's density, 5.35.0's merge peaked at 1.15,
   3.17 and 6.61 GiB for 90, 300 and 650 MB of JSON; the same merges with a streaming reader peaked at 0.62, 2.16 and 4.82 GiB.
   So the reader's copies are about half of a small merge's peak and about a quarter of a large one's. The rest is the render, which
   a run does too (§2.3, §2.5). The consumer's 7.1 to 7.2 GB at 3,955 scenarios is both together.
5. **The fix: read the file the way it is written, one scenario at a time (R1, a patch).** A `Utf8JsonReader` walks the decoded
   stream through a window that grows only to the largest single item. Each scenario, each internal-flow segment, each
   whole-test-flow fragment, each background call and each small top-level value is parsed alone (`JsonDocument.ParseValue`) and
   handed to the element readers that exist today, so the 858 lines of compatibility rules in `MergeableReportReader` are reused,
   not rewritten. A key the reader does not know is skipped token by token, so at most one long token of it is held at a time. `Parse(string)` goes through the same
   core, so there is still one parser (§5). A prototype of the walker (`probes/prototype.diff`; §5.9 lists where it falls short of
   this design) merged two shards of 1,102,696,085 and 466,708,797 bytes of JSON, #244's sizes, with exit 0 in 59.4 s, where 5.35.0's
   code stopped after 2.0 s. On every pair 5.35.0 can read, its HTML, data file, `Failures.md` and `service.json` were byte for byte
   5.35.0's, and the 515 existing merge-related facts pass on it (RUN, `results/identity.txt`), though the 15 test files that call
   `Parse(string)` directly still ran 5.35.0's parser there.
6. **R1 meets the issue's "done when" for shards like the ones measured, but not for shards heavy with internal flow (RUN).** In
   a Linux container limited to 7,700 MiB, just under the runner's 7.7 GiB, 5.35.0's code printed `Out of memory.` and `Aborted
   (core dumped)` and exited 134 on the full-size pair. The streaming reader exited 0 on that pair (5.60 GiB peak), and on one of
   1,622,690,343 characters, over the "1.6 billion" the issue asks for (5.69 GiB, with the collector at its cap). Those shards
   carry no internal-flow data, though. Built from BreakfastProvider's report instead, with its internal-flow share (segments 17.7%
   of the JSON, whole-test flow 3.2%), the same sizes fail even with R1. In a 7,700 MiB and an 8 GiB container the heap runs out.
   With no limit at all, the render stops on a third wall: one JSON string value of 281,740,065 characters, which System.Text.Json
   will not write (§2.5). The consumer's own run renders the same page and succeeds at 4,355 scenarios, so its internal-flow share
   is likely well below BreakfastProvider's (INFERRED). For it R1 should be enough, with little room to grow (§5.5).
7. **After R1 the merge meets the same limits as a single run of the whole suite (READ, RUN).** Both render the HTML with
   `ReportGenerator.GenerateHtmlReportCore` and wrap the internal-flow data with `InternalFlowHtmlGenerator.WrapSegmentData`
   (`ReportGenerator.cs:476`, `MergeableReportRenderer.cs:190`). Both hold the model, and the run holds the test host and the service
   under test besides, so as the suite grows the run should meet the memory wall before its merge does (INFERRED). The page the
   render builds as one string was 44 MB at full size, 2.8% of the JSON and 24 times under the string limit, and the diagram sources
   go into it in compressed pieces of at most 16.8 MB (RUN). The internal-flow data is the exception: the page carries it as one
   JSON string value, which stops the run and the merge alike once it passes 166,666,666 characters (§2.5). R2, a second patch,
   carries it in pieces as the diagram sources are carried (§6).
8. **The uncompressed data file is still written from one string (READ).** `MergeableReportRenderer.Serialize` returns the merged
   JSON as a `string`, and `kronikol merge` writes that when no shard was compressed and `-o` does not end `.krkl`
   (`MergeCommand.cs:310-314`). The consumer's shards are `.krkl`, so its merge takes the compressed path, which already streams.
   A run writing plain JSON does the same (`ReportGenerator.cs:597`, `:5373`). R1 streams all three, byte for byte the same
   output (§5.6).
9. **A merge that cannot finish names the shard and the reason, and exits 1 (§5.7).** The reader refuses what it cannot hold by
   name: a single item larger than the walker's window may grow, or a compressed file over the decoder's 4 GiB cap
   (`ReportFileFormat.HardCap`, already refused today). And `kronikol merge` catches an `OutOfMemoryException` in each of its phases and says which phase and
   which shard, rather than letting the runtime abort. That catch is the safety net, not the fix: a process the operating system
   kills for its memory cannot be caught, and the plan says so in the changelog and the wiki.
10. **The issue's other two suggestions are not needed for #244.** Holding payloads as compressed bytes (its 3) would change
   `RequestResponseLog.Content`, a public string read by every renderer, for both run and merge; R1 already brings the merge down to
   about what a whole-suite run holds (§5.5). Refusing a shard by the `KRKL` header's length before reading (part of its 4) is what
   the decoder already does at 4 GiB (`ReportFileFormat.cs:105-108`); a lower limit there would refuse shards R1 reads. Both are in
   §4 (F and G).
11. **What a scenario's JSON is made of (RUN on BreakfastProvider's report; the consumer's is unknown).** In BreakfastProvider's mergeable report,
    the only real one on this machine, the calls' bodies are 17.2% of the JSON, and copies of the same bodies inside the scenarios'
    diagram sources are another 17.3%; 500 of its 512 bodies of 200 characters or more are at least 90% present in a diagram
    (§2.6). The data file, mergeable or not, stores each scenario's drawn diagram source beside its calls (the 5.8.0 example
    reports, which are not mergeable, carry it too), so a captured body is in the file twice. That is likely part of why the
    consumer's 1.1 GB of JSON compresses to 12.5 MB (88 to 1; INFERRED, as their composition is unknown). Storing a body once would
    shrink every reader's work, but it is a format question for the owner, not part of the fix (Q2).
12. **Bump: a patch.** R1 changes no public signature: `ReadFile`, `Parse(string)` and `Serialize` keep their types, and the new
    entry points (a reader that opens its input again when it must, a writer to a stream) are internal. Making them public would be a
    minor (Q1). R2 is a patch too: it changes how the page carries data, not what any option or type offers.
13. **A stopgap that works today (RUN).** 5.35.0 merged the same 1.57 billion characters split into three shards of about 523 MB
    each, in the 7,700 MiB container: exit 0, 95 s, 5.74 GiB peak, every file written (§10). It holds for shards with little internal
    flow, for the reason in item 6.

## 1. The report (ISSUE)

- A private consumer: 4,355 Reqnroll scenarios on xUnit v3 (`Kronikol.ReqNRoll.xUnit3`), run in two shards on GitHub's
  `ubuntu-latest` (7.7 GiB of memory, 3 GiB of swap), merged with `dotnet dnx Kronikol.Tool@5.29.3 -- merge <dir> -o <html> -t
  <title>`. The code is unchanged at 5.35.0 (READ: `MergeableReportReader.cs:27-40` is the same).
- `Out of memory.`, exit 134, 2.4 to 2.7 s after `Merging 2 report file(s):`, nothing written. Every run since the suite passed
  about 4,000 scenarios. A run with 10 GiB more swap failed the same way at 2.7 s, and `DOTNET_GCConserveMemory=9` changed nothing.
- Shard 1: 2,426 scenarios, `TestRunReport.krkl` 12,547,328 bytes holding 1,102,690,554 bytes of JSON (the `KRKL` frame's length
  field says the same, `0x41B9B8FA`). Shard 2: 1,929 scenarios, 11,489,044 bytes holding 466,701,985. All ASCII but 57,416 bytes.
- At 3,955 scenarios the merge worked and peaked at 7.1 to 7.2 GB (6.8 to 6.9 GB with `DOTNET_GCConserveMemory=9`).
- The same suite run whole in one process writes its report, all 4,355 scenarios, every time.
- Done when: a merge of two such shards writes the HTML and the data file on a runner with 8 GB of memory, and a shard it cannot
  read for its size is named, with why, and exit 1.

## 2. What was measured and read

### 2.1 The first wall (RUN, READ)

`MergeableReportReader.ReadFile` (`MergeableReportReader.cs:27-40`) opens the file, hands it to `ReportFileFormat.Open`, which
returns the decoded stream (zstd, gzip or plain), and reads that stream to its end as text:

```csharp
using var content = Kronikol.Compression.ReportFileFormat.Open(file);
using var reader = new StreamReader(content.Stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
var report = Parse(reader.ReadToEnd());
```

`Parse(string)` (`:43-45`) then builds a `JsonDocument` over the string. `ReadToEnd` appends to a `StringBuilder`, which can grow
past a string's limit, and fails only when `ToString()` asks for one string of that length.

Probe `probes/limits.cs` (results `results/limits-2026-12-07.txt`) feeds a reader a stream that makes the JSON as it is read and
cannot seek, 1,103,000,000 bytes of `{"items":[{"id":"1","content":"<200,000 characters>"},...]}`:

| Reader | Outcome |
|---|---|
| `StreamReader.ReadToEnd` (what the merge does) | `OutOfMemoryException` at `StringBuilder.ToString()`, 2.6 s |
| `JsonDocument.Parse(Stream)` (the issue's suggestion 1) | `OverflowException` at `JsonDocument.ReadToEnd(Stream)`, 2.7 s |
| `Utf8JsonReader` over a 1 MB window refilled as it is read | read to the end, 1.2 s, 37 MB working set |

Nothing catches the exception. `MergeFiles` turns a `FormatException`, `JsonException`, `ArgumentException` or
`ReportDecodeException` into a `FormatException` that names the file (`MergeableReportRenderer.cs:273-277`). `MergeCommand.Run`
catches `IOException` and `UnauthorizedAccessException` around the read (`MergeCommand.cs:115-124`), then `FormatException`,
`JsonException` and write failures (`:141-155`). An `OutOfMemoryException` passes all of them, and the runtime prints
`Out of memory.` and aborts, which is signal 6 and exit 134 on Linux.

### 2.2 Why the stream overload of `JsonDocument.Parse` is not the fix (RUN, READ)

`JsonDocument.Parse(Stream)` reads the whole stream into one array before it parses. For a stream that cannot seek it starts with
4,096 bytes from `ArrayPool<byte>.Shared` and doubles the array each time it fills, with `checked(length * 2)`. From 2^30 bytes the
next size is 2^31, which is past `int.MaxValue`, so the read throws `OverflowException` for any document over 1,073,741,824 bytes,
whatever memory the machine has. The decoder's stream cannot seek, and shard 1 is 28,948,730 bytes over.

Decompressing to a temporary file first and parsing that (a seekable stream) would rent one array of the file's length plus one,
which works to 2,147,483,590 bytes (`Array.MaxLength` less one). #244's two shards come to 1,569,392,539 bytes together, about what
their merged data file holds, and a merge's output is a valid input to the next merge, so that ceiling is not far off either. And the document would still be held whole, with the model on top.

### 2.3 What the merge holds today (READ, RUN)

What `ReadFile` holds for one shard before it returns (READ, `MergeableReportReader.cs:36-45`):

- the decoded text as one string: 2 bytes a character, 2.2 GB for shard 1;
- a `JsonDocument` over it: `Parse(string)` transcodes the string to UTF-8 into one rented array (1.1 GB), and adds a 12-byte
  metadata row per token;
- the model it builds, whose strings `GetString` makes again as UTF-16, and whose `InternalFlowSegments` are `Clone()`s, each a
  copy of its segment's bytes (`:478-486`).

The first two are garbage once `Parse` returns, but they are live at the same time as the third, and for shard 2 they are live
beside shard 1's model.

Measured with the harness's generated shards (`probes/gen_shards.py`: the Reqnroll example's features copied with fresh names until
the JSON reaches the size, the consumer's scenario count per byte kept, bodies enlarged), merged with `-o merged.krkl` as the
consumer's `.krkl` shards are (results `results/baseline.tsv`, `results/prototype.tsv`; peak working set sampled every 100 ms by
`probes/run_merge.ps1`). The prototype column is §5's reader, built from `probes/prototype.diff`:

| JSON in the two shards | 5.35.0: exit, time, peak | Streaming reader: exit, time, peak |
|---|---|---|
| 60 + 30 MB (256 scenarios) | 0, 4.5 s, 1.15 GiB | 0, 4.6 s, 0.62 GiB |
| 200 + 100 MB (853 scenarios) | 0, 11.9 s, 3.17 GiB | 0, 12.4 s, 2.16 GiB |
| 450 + 200 MB (1,817 scenarios) | 0, 23.7 s, 6.61 GiB | 0, 24.3 s, 4.82 GiB |
| 1,103 + 467 MB (4,355 scenarios, #244's sizes) | **`Out of memory.`, 2.0 s, nothing written** | **0, 59.4 s**, 11.41 GiB |

Two things follow. The reader's copies are a large share of a small merge's peak (half at 90 MB) and a smaller share of a big one's
(1.8 of 6.6 GiB at 650 MB): most of the peak at size is the render (§2.5). And these peaks are not what a merge needs: on a 64 GB
machine the garbage collector runs rarely. Capped with `DOTNET_GCHeapHardLimit`, the streaming reader's full-size merge passed at 7
and at 6 GiB of heap (6.96 and 6.01 GiB peak, 59.4 and 56.4 s, the same output) and failed at 5 GiB. The managed heap at the end,
garbage included (`GC.GetTotalMemory(false)`), was 3.54 GB on Windows and 4.64 GB in the 8 GiB Linux container of §5.5: at most 2.3
to 3 bytes for every byte of JSON.

### 2.4 How the other readers and writers move the file (READ)

| Code | Since | How it moves the JSON |
|---|---|---|
| A run's compressed data file (the default), `ReportGenerator.WriteCompressedReport` (`ReportGenerator.cs:7521-7526`) | 4.32.0 | `JsonSerializer.Serialize(Stream, model)` through the key filter (`ReportJsonPruner`, `Compression/ReportFileWriter.cs:20-37`) straight into the compressor: "the JSON is never held whole, so the run's peak is the model, not three times the file on top of it (F14)" (`:7510-7512`) |
| **A run's plain data file** (`CompressTestRunReport = false`): the mergeable one (`ReportGenerator.cs:597`) and the standard one (`:5373`) | 3.x | **`JsonSerializer.Serialize(model)` to one string, then `WriteFile`** |
| `kronikol query`, `ReportScanner.Scan` (`Query/ReportScanner.cs:84-130`) | 3.0.47 (`05b4e605`); the decoder since 4.30.0 | a `Utf8JsonReader` over a 128 KB window that doubles only for one token larger than it; the decoded bytes kept in 1 MB chunks that spill to disk past a limit (`Compression/ReportSnapshot.cs:15-39`) |
| `kronikol decode` (`Kronikol.Tool/DecodeCommand.cs:78`) | 4.30.0 | copies the decoded stream |
| The merge's compressed data file, `MergeableReportRenderer.WriteCompressed` (`:213-217`) | 4.32.0 | the run's writer |
| **The merge's reader, `MergeableReportReader.ReadFile`** | 2026-06-20 | **the whole file as one string, then one `JsonDocument`** |
| The merge's plain data file, `MergeableReportRenderer.Serialize` (`:202-207`) | 3.x | the whole file as one string |

`REPORT_FORMAT_PLAN.md` named the cost for the writer: "Serializing to a string fills a pooled UTF-8 buffer and then converts it to
UTF-16, about three times the file's size for a moment, on top of the model" (`:729-730`). Its section on readers said of the merge:
"`MergeableReportReader.ReadFile` (`:24`) reads with `File.ReadAllText`. It reads through the same source instead, and parses the
decoded bytes" (`:692-693`). 4.30.0 (`aa311cd7`) did read through the same source, and then read the decoded bytes into a string.
F14's fix reached the compressed writer only; a run that writes plain JSON still makes the string F14 named. XML and YAML data files
are built as strings too (`ReportGenerator.cs:5374-5375`), a format the merge does not read.

### 2.5 The rest of a merge, against a run (READ, RUN)

After the read, `kronikol merge` merges the shards (`MergeableReportMerger`, which copies records with `with` and so shares their
strings), carries attachments, renders the HTML (`MergeableReportRenderer.RenderCarried`, `:53-165`), writes the data file, and
writes the files beside it (`MergedRunOutputs.Write`). The render is `ReportGenerator.GenerateHtmlReportCore`
(`ReportGenerator.cs:1456`, called at `MergeableReportRenderer.cs:93-141`), the generator a run calls, and the internal-flow data goes through `InternalFlowHtmlGenerator.WrapSegmentData`, which a run calls too
(`ReportGenerator.cs:476`). So for the same report the merge builds what the run builds, from the same model (READ).

Where the full-size merge spent its memory, with the streaming reader (RUN, `results/failure-stacks.txt`):

- **The full search index**, on by default (`FullSearchIndex`), hashes every diagram source into trigrams on the thread pool while
  the page is built (`ReportGenerator.cs:2232-2244`). With it off (a test switch, `probes/prototype-nosearch-switch.diff`) the
  unbounded peak fell from 11.41 to 6.79 GiB, and the merge passed under a 5 GiB heap, where with it on it needed more than 5 and
  at most 5.64 GiB: so the index needs up to about 1.6 GiB of heap at this size. With it off the merge failed under 4 GiB, in
  `CompressedPage.Build` (`CompressedPage.cs:99`). Under 5 GiB with the index on it failed at the end of the page build
  (`ReportGenerator.cs:2777`). A run builds the same index over the same diagrams.
- **The page string is far from the string limit.** The HTML before compression, with the diagrams as placeholders, was 3.9, 9.8,
  19.2 and 44.3 MB at the four sizes: 4.3% falling to 2.8% of the JSON, about 10 KB a scenario, 24 times under the limit at full
  size (`results/html_sizes.tsv`). The diagram sources, 48% of the JSON (751 MB at full size), go in as 46 compressed pieces of at
  most 16.8 MB, so none of them is one string. BreakfastProvider's page is 28 KB a scenario: the page grows with scenarios, not
  bodies.
- **The internal-flow data: a third wall (RUN, `results/linux-acceptance-2.txt`).** The shards above have no internal-flow data.
  Shards built from BreakfastProvider's report (`probes/gen_shards_bp.py`) carry it at its share: segments 17.7% of the JSON and
  whole-test flow 3.2% (`results/composition-bp-shards.txt`), every link, holder and `sameAs` still resolving. At #244's sizes the
  streaming reader read both shards, and then:
  - in the 7,700 MiB and the 8 GiB containers the heap ran out at the end of the page build (`ReportGenerator.cs:2777`; exit 99
    from the prototype's own catch, where 5.35.0 would abort);
  - with no limit, on Windows (14.21 GiB peak), `WrapSegmentData` built its one string of 281,740,065 characters
    (`InternalFlowHtmlGenerator.cs:62`, 26% of the string limit). Then `CompressedPage.Raw` (`CompressedPage.cs:415-425`, called at
    `ReportGenerator.cs:2812`) inflated the page's internal-flow element and wrote it back as one JSON string value with
    `JsonSerializer.Serialize`, which refused it: "The JSON value of length 281740065 is too large and not supported". The limit for
    one value is 166,666,666 characters by System.Text.Json's source (not measured exactly). `kronikol merge` said "Could not write
    …merged.html" and exited 1.

  A run renders through the same lines, so it meets the same wall (INFERRED). At BreakfastProvider's share that is at about 930 MB
  of merged JSON (INFERRED: linear from this one size).

**The plain data file fails at full size (RUN).** With `.json` shards and `-o merged.html`, the streaming reader read both, wrote
the HTML, and then `Serialize` threw `OutOfMemoryException` in `JsonReaderHelper.TranscodeHelper`, under
`ReportGenerator.SerializeReportJson` (`ReportGenerator.cs:7529`), `MergeableReportRenderer.Serialize` (`:206`) and
`MergeCommand.WriteMergedData` (`MergeCommand.cs:312`). The HTML was left on disk with no data file beside it. The prototype's
catch-all turned the exception into exit 99; without one, as in 5.35.0, an `OutOfMemoryException` there is unhandled and the process
aborts (INFERRED from §2.1), where `WriteMergedData`'s remarks (`MergeCommand.cs:302-307`) ask that a merge which wrote the report
and not the data file say it failed. At 450 + 200 MB that path worked: 5.35.0 peaked at 8.61 GiB against 6.61 for the compressed
path, and the streaming reader at 6.75 against 4.82.

### 2.6 What one scenario's JSON holds (READ, RUN)

The consumer's shards are not on this machine, and BreakfastProvider's CI keeps only history fragments, so the consumer's own
composition is unknown. The one real mergeable report here is BreakfastProvider's Reqnroll lane (214 scenarios, Kronikol 4.26.4,
7.53 MB of JSON once compacted), measured by `probes/composition.py` (`results/composition.txt`):

| Part of the JSON | Share |
|---|---|
| calls (`httpInteractions`) | 41.6% |
| of which the bodies (`content`) | 17.2% |
| diagram sources (`diagrams`) | 26.4% |
| of which copies of the same scenario's bodies | 17.3% of the file (65.7% of the diagram text) |
| internal-flow segments | 17.7% (one segment alone is 1,140,330 bytes) |
| steps | 8.5% |
| whole-test-flow fragments | 3.2% |

500 of its 512 bodies of 200 characters or more are at least 90% present in their scenario's diagram. The rest of the diagram text is
the arrows (11.4% of it), note openings and closings (8.3%), short bodies and labels (7.5%), header lines (2.7%), participants
(2.0%) and the style block with the directives (2.3%). So a body is in the file twice: once as the call's `content`, once as the
note the diagram draws. That is not the merge's own format: the 5.8.0 example reports, which are not mergeable, carry the diagrams
too (34.7% and 31.9% of their JSON, `results/composition.txt`). The merge draws its diagrams from that source
(`MergeableReportReader.cs:112-114`, `MergeableReportRenderer.cs:93-94`), so it does not need the run's options and hooks to
draw what the run drew. In the generated shards, where bodies dominate as they likely do in the
consumer's (454 KB a scenario; INFERRED from the size alone), the bodies are 43.4% of the JSON and the diagrams 52.1%, 95.7% of that
body copies.

The 5.8.0 example reports kept in other plans' harnesses are not mergeable (no `mergeableFormatVersion`) and are a few KB a
scenario, so they say nothing here.

## 3. Root cause

Asked in turn:

1. **Why did the merge stop?** `StringBuilder.ToString()` was asked for a string longer than .NET allows, and nothing caught the
   exception (§2.1).
2. **Why was it making that string?** The merge reads a shard by turning the whole decoded file into text, the text into a document
   object, and the document into the model, so each shard is in memory three times before the model alone remains.
3. **Why does it read that way when nothing else does?** It was written when reports were small (`File.ReadAllText`, 2026-06-20).
   The reasons not to hold a report whole were acted on one reader or writer at a time: the query scanner streamed from its first
   release (3.0.47), and the compressed writer from its first (4.32.0, because of F14), while the plain writer kept its string. The
   merge's reader was moved onto the decoder in 4.30.0, and the plan for that release said it would parse the bytes, but it kept the
   string. No plan or fact asked how large a shard the merge could read, so nothing showed it had been left behind.
4. **Why did it show now?** Reports grew. The consumer's scenarios average 454 KB of JSON in shard 1 and 242 KB in shard 2
   (ISSUE): 13 and 7 times BreakfastProvider's Reqnroll report of §2.6 (35 KB a scenario). And since 5.0.0 the file is compressed by
   default, 88 to 1 here, so a 12.5 MB artifact gives no hint that it holds 1.1 GB.

**The cause, in one line:** the merge reads each shard by holding all of it at once, in three forms, when the file's writer and its
other reader take it a piece at a time. The string limit is where that shows first. The same cause is part of the memory peak at
every size (half of it at 90 MB of JSON, a quarter at 650 MB, §2.3); the rest of the peak is the render, which the merge shares
with the run and which the run already meets at this size.

Fixing only the string (the issue's suggestion 1, or a seekable temporary file) keeps the cause: one array instead of one string,
with a ceiling of 1 or 2 GiB, and the document still held whole beside the model.

## 4. Options

| | Option | Gets past 1.07 G characters | Gets past 2 GiB | Peak memory | Work and risk |
|---|---|---|---|---|---|
| A | `JsonDocument.Parse(content.Stream)` (issue, 1) | **No**: overflows at 1 GiB on the decoder's stream (§2.2) | No | document (1x UTF-8 + rows) + model | one line |
| A2 | Decode to a temporary file, `JsonDocument.Parse` that | Yes | **No** (`Array.MaxLength`) | as A | small; needs disk the size of the JSON |
| **B** | **Walk the stream; parse one scenario (or segment, fragment, call) at a time and reuse today's element readers** | **Yes** | **Yes** (a compressed file to the 4 GiB decode cap, a plain one without limit); one item up to the window's limit (§5.1) | **model + the largest single item, up to three times (window, its document, the rows)** | moderate: a new walker (~250 lines), no rule rewritten |
| C | Fill the model token by token from a `Utf8JsonReader` (issue, 1, "past about 2 GB") | Yes | Yes | model | large: the 858 lines of rules rewritten as a token state machine; every compatibility fact at risk |
| D | `JsonSerializer.Deserialize<Dto>(stream)` into data classes, mapped to the model | Yes | Yes | model + DTOs (twice the strings until mapped) | large: the rules (absent keys, renamed keys, a field in two JSON types, `labels`/`categories` into tags) become converters |
| E | Read through the query engine (`ReportScanner` index + snapshot), parse each scenario from its offset | Yes | Yes | model + the decoded bytes (1x UTF-8, spilled to disk past its limit) | moderate; ties the merge to the query index's shape |
| F | Keep payloads as compressed bytes in the model (issue, 3) | only with A to E | only with A to E | lower than B by the payload share | large: `RequestResponseLog.Content` is a public string read by every renderer, the run's as well |
| G | Refuse a shard by its `KRKL` header's length before reading (issue, 4) | refuses it | refuses it | none | small; the decoder already does this at 4 GiB (`ReportFileFormat.cs:105-108`); a lower limit refuses what B reads, and a plain or gzip file has no such header |

B is recommended. It removes the ceiling and the copies with the least new code, and it keeps one set of rules: the element readers
`ReadScenario`, `ReadInteractions`, `ReadAnnotations` and the rest take a `JsonElement` today and keep taking one. C and D would
redo the part of the reader that has taken the most fixing (its comments cite fixes in eight releases), to win nothing B does not
give. E holds a copy of every shard's bytes for no gain. F is a memory saving for run and merge alike, not a fix for this issue (Q3).
G names the failure but keeps the limit; R1 names what it still cannot read (§5.7) without adding one.

## 5. The design (R1)

### 5.1 The walker

One internal entry point, `MergeableReportReader.Read(Func<Stream> open)`. It takes a way to open its input rather than a stream,
because the gates may need a second look at the top level (§5.2): `ReadFile` passes one that opens and decodes the file,
`Parse(string)` one that encodes the string (§5.3).

- **The window.** A `Utf8JsonReader` over a buffer rented from `ArrayPool<byte>.Shared`, starting at 128 KB as `ReportScanner` does
  (`ReportScanner.cs:83`), refilled from the stream as the reader consumes it, with the reader's state carried across refills. It
  grows only when one item does not fit, by doubling worked out in `long` and capped at `Array.MaxLength` (2,147,483,591 bytes).
  The prototype doubles with `checked` arithmetic (`probes/prototype.diff`, line 548), which throws `OverflowException` past 1 GiB,
  an exception `MergeFiles` does not name. `ReportScanner` doubles unchecked (`ReportScanner.cs:127`), so a token over 1 GiB would
  ask `ArrayPool` for a negative size there; R1 gives it the same capped growth.
- **Items.** At each of these places the walker makes sure the whole value is in the window (a `TrySkip` on a copy of the reader;
  if it fails, the window is refilled, grown when full, and the item tried again) and then parses it alone with
  `JsonDocument.ParseValue(ref reader)`:
  - each element of `features[].scenarios`;
  - each property of a feature other than `scenarios` (name, tags, description and the rest are small);
  - each value of `internalFlowSegments` (today each is cloned into its own document anyway, `:478-486`) and of `wholeTestFlow`;
  - each element of `background.interactions`, and `background`'s other members;
  - every other top-level value (`componentRelationships`, `parties`, `diagnostics`, `ciMetadata`, `environment`, `shapeTemplates`
    and the scalars).
- **Unknown keys**, at the top level, in a feature and in `background`, are skipped token by token across refills, so a value made
  of many tokens costs time, not memory. One token cannot be split: a long string must be in the window whole, which is why
  `ReportScanner` grows its window (`ReportScanner.cs:124-131`). So an unknown value that is one huge string is held once, up to
  the window's cap, and refused by name past it.
- **Order and repeats.** A feature's `scenarios` may come before or after its other members, as JSON allows; the feature is built
  when its object ends. `background` may come before `features`: its calls are kept apart and added after every scenario's, where
  today's reader adds them (`MergeableReportReader.cs:138-139`), so the model's `Interactions` keep today's order. A key that appears
  twice in one object is read as `JsonElement.TryGetProperty` reads it today, the last one winning (RUN, `probes/strings.cs`): a second `features`,
  `scenarios`, `background`, `internalFlowSegments` or `wholeTestFlow` replaces what the first gave.
- **One item larger than the window's cap** cannot be parsed alone. The walker refuses it by name: "scenario 2,117 of feature
  'Orders' is 2.3 GB of JSON, more than one item can be read". A scenario's JSON is mostly the text its test captured, which the run
  held as strings, so reaching this takes about a billion characters captured in one test (INFERRED): a guard, not a limit anyone is
  expected to meet. While it is read, an item costs up to three times its size: the window (up to twice the item), the document's
  copy of it, and the document's 12-byte rows.
- **The end.** After the root object closes, the walker reads on to the end of the stream. Whitespace is allowed and anything else
  is refused, as `JsonDocument.Parse` refuses it today; and reaching the end is what makes the decoder check a `.krkl`'s declared
  length and a gzip file's trailer (`ReportFileFormat.cs:212-219`), as `ReadToEnd` does today (the prototype reads to the end,
  `probes/prototype.diff` lines 309-311). A stream that ends inside a value throws `JsonException` (a truncated shard), which
  `MergeFiles` already names. A window that cannot grow and an end that never comes are both tested (§7), so a damaged shard can
  never loop.

### 5.2 The gates, which must be read before the scenarios

`Parse` runs four checks, in this order, before it reads any scenario (`MergeableReportReader.cs:48-84`): `features` is there;
`mergeableFormatVersion` or `componentRelationships` is there (the oldest shards have only the second); `mergeableFormatVersion` is
1; `formatVersion` is one this build reads. It also reads `kronikolVersion` to decide whether a step without a keyword is an
assertion (`ParseNotes.InfersAssertions`, `:97`).

A walker meets these keys in file order. It records each as it passes and checks nothing until `features` starts. Then, if every
key the checks read has been seen, it runs the four checks in today's order and goes on. Kronikol's writers put the version keys
first (the issue's shard opens `{"formatVersion":3,"kronikolVersion":"5.29.3+…","mergeableFormatVersion":1,…`), so that is the
usual case. If one has not been seen it may still come later, so the walker scans the top level once more for those keys alone,
skipping every value (a token walk of 1.1 GB took 1.2 s in `limits.cs`, before decompression), runs the checks, and starts again;
that is why `Read` takes a way to open its input again. A file with no `features` runs the same four checks, in the same order,
when the walk ends. So every input meets today's message, a file that fails two checks included, and a fact pins each such pair
(§7, T5).

The key orders seen in practice, as `MERGE_INPUTS_PLAN.md` found them (a draft on the local branch `plan/154-merge-inputs`, not on
main): `formatVersion` then `kronikolVersion` first since 3.1.0; `kronikolVersion` first in 3.0.x files and in Kronikol4J's;
`mergeableFormatVersion` first in hand-written shards. A file with no `formatVersion` or `mergeableFormatVersion` (the 3.0.x
shapes) pays the second scan and nothing else.

### 5.3 `Parse(string)`, and text that is not plain UTF-8

- `Parse(string)` stays public with its signature and behaviour. It wraps the string in a stream that encodes it to UTF-8 a block
  at a time (never one `GetBytes` of the whole string, which would be one array of up to three bytes a character) and calls `Read`.
  Its encoder throws on a lone surrogate (`new UTF8Encoding(false, throwOnInvalidBytes: true)` throws `EncoderFallbackException`), and
  the stream throws that on as the `ArgumentException` `JsonDocument.Parse(string)` throws today, with today's message ("Cannot
  transcode invalid UTF-16 string to UTF-8 JSON text."). It passes a leading U+FEFF through, so that is refused as today
  ("'0xEF' is an invalid start of a value"). Both RUN, `probes/strings.cs`, `results/strings-2026-12-07.txt`. One parser then
  serves every caller, the 15 test files (50 call sites) that call `Parse` directly among them, so they test the code the merge
  runs, and a fact checks that they do (T14).
- **A file that starts with a UTF-16 or UTF-32 mark** (`FF FE`, which also starts UTF-32 LE, or `FE FF`) is read today with
  `File.ReadAllText` (`:31-33`), which decodes it by its mark. R1 reads it through a `StreamReader` that detects the encoding the
  same way, and encodes its text to UTF-8 block by block into the walker.
- **Bytes that are not UTF-8 (RUN, `probes/utf8.cs`, `results/utf8-2026-12-07.txt`).** Today `StreamReader` turns each invalid
  sequence into U+FFFD, one per maximal bad part (`C0 AF` gives two, an encoded surrogate `ED A0 80` three), and
  `JsonDocument.Parse(string)` then sees valid text. A `Utf8JsonReader` over the raw bytes lets them into a string token, and
  `GetString` then throws `InvalidOperationException` ("Cannot transcode invalid UTF-8 JSON text"), which no catch in the merge
  expects. The prototype has that gap. R1 reads the decoded bytes through a pass that decodes with `Encoding.UTF8` and encodes
  again, block by block, with one stateful `Decoder` so that a sequence cut by a block boundary is not taken for a bad one. The
  walker then sees what 5.35.0's string held, and the model's strings are 5.35.0's for every input. No Kronikol writer produces
  such bytes; a hand-edited or third-party shard can.
- **A UTF-8 byte order mark.** `ReportFileFormat.Open` strips one from a plain file before anything reads it
  (`ReportFileFormat.cs:101-104`). Inside a compressed file, `StreamReader` skips it today and a `Utf8JsonReader` throws on it (RUN,
  same probe). `Encoding.UTF8`'s `Decoder` decodes it to U+FEFF rather than dropping it, so the replacement pass drops a leading
  one itself.

### 5.4 What the model keeps

Nothing in `MergeableReport` changes. `InternalFlowSegments` stays a map of `JsonElement`s, and each must own its memory: taken with
`JsonElement.ParseValue`, or cloned from its item's document before that document is disposed and its pooled buffer returned (the
prototype clones, `probes/prototype.diff` line 287). `Diagrams`, `Interactions` and the rest are filled as today.

### 5.5 Memory after R1 (RUN, prototype)

On Windows (§2.3's table) the streaming reader lowered every peak, and at full size it passed under a 7 and a 6 GiB heap cap and
failed under 5 GiB (`results/prototype.tsv`).

On Linux, the issue's platform, in a podman container (Ubuntu 24.04, .NET 10.0.12). In a container .NET caps its heap at 75% of the
container's limit, and no GC setting was given (`results/linux-acceptance.txt`, logs and script in `results/linux/`):

| Code | Container limit | Heap cap | Exit | Time | `memory.peak` | Written |
|---|---|---|---|---|---|---|
| 5.35.0's | 8 GiB | 6 GiB | **134**: `Out of memory.`, `Aborted (core dumped)` | 9.8 s | 2.14 GiB | nothing |
| streaming reader | 8 GiB | 6 GiB | **0** | 95.5 s | 6.37 GiB | HTML 74,565,479 B, `.krkl` 114,772,464 B |
| streaming reader | 7,700 MiB (just under the runner's 7.7 GiB) | 5,775 MiB | **0** | 88.1 s | 5.60 GiB | the same files, byte for byte |
| 5.35.0's | 7,700 MiB | 5,775 MiB | **134**: `Out of memory.`, `Aborted (core dumped)` | 10.5 s | 2.15 GiB | nothing |
| streaming reader, a pair of 1,622,690,343 characters (4,576 scenarios) | 7,700 MiB | 5,775 MiB | **0** | 93.5 s | 5.69 GiB | HTML 77,333,164 B, `.krkl` 118,558,618 B |
| streaming reader, shards built from BreakfastProvider's report (internal flow at its share) | 7,700 MiB | 5,775 MiB | **99**: out of memory at `ReportGenerator.cs:2777` | 29.2 s | 5.49 GiB | nothing |
| the same | 8 GiB | 6 GiB | **99**: the same | 28.7 s | 5.84 GiB | nothing |

Neither streaming run touched its limit (`memory.events`: no `max`, no `oom_kill`), and the merged `.krkl` reads back with
`kronikol query`: 4,355 scenarios, 20,056 interactions. The times are slower than Windows' 59 s because the container read and
wrote through the WSL file mount; they say nothing about the runner. The 8 GiB run peaked higher than the 7,700 MiB one only
because the collector uses the room its cap allows.

The second-round rows are from `results/linux-acceptance-2.txt`. Exit 99 is the prototype's own top-level catch.

**What the margin is.** For shards without internal flow, the merge needs between 5 GiB of heap (failed, Windows) and 5.64 GiB
(passed, Linux) at #244's size, about 3.4 GiB per GB of JSON. At 1.62 billion characters it passed in the 7,700 MiB container with
its peak at the collector's cap, so a container that size has no room left. The runner, with no container cap and 3 GiB of swap,
has somewhat more; how much was not measured. With internal flow at BreakfastProvider's share, #244's sizes need more than an 8 GiB
container gives, before the R2 wall is even reached. The run that writes the same report holds the same model and builds the same
page, with the test host and the service under test beside them, so it should run short first. The ways to lower both are Q2 (bodies stored once), Q3 (payloads as bytes) and Q5 (the
full search index, up to about 1.6 GiB of the needed heap: with it off, the merge passed under a 5 GiB cap and failed under 4 GiB).

**Running the acceptance again.** 5.35.0's abort makes WSL save a 2.3 GB dump of the container's `dotnet` under
`%LOCALAPPDATA%\Temp\wsl-crashes\` (`ulimit -c 0` does not stop it: the kernel hands core dumps to WSL's own catcher). Delete it
after the run.

### 5.6 The plain data files

- **The merge.** `MergeCommand.WriteMergedData` (`MergeCommand.cs:308-320`) takes `QueryWriter.TryWriteFile(destination,
  Action<Stream>, …)` (`QueryWriter.cs:361`) for both branches. The plain branch serializes the same model with the same options
  (`TestRunReportJsonOptions`: indented, relaxed encoder, `ReportGenerator.cs:5713-5719`) through `JsonSerializer.Serialize(Stream,
  …)`, which flushes as its buffer fills. `Serialize` stays as the public way to get a string, and its doc comment says it is for
  reports that fit one.
- **The run.** A run with `CompressTestRunReport = false` writes its mergeable and its standard data file the same way, through the
  stream form of `WriteFile` the compressed file already uses (`ReportGenerator.cs:7546`), in place of
  `WriteFile(JsonSerializer.Serialize(…))` (`:597`) and `WriteFile(GenerateTestRunReportJson(…))` (`:5373`).
- **The same bytes.** A fact holds each file equal, byte for byte, to what the string path writes for every fixture (T10), line
  breaks included: indented JSON takes the platform's line break either way.
- **What changes.** The stream writers write a temporary file and rename it over the destination (`QueryWriter.cs:373-388`, and
  `ReportGenerator.cs:7546` for the run), where the string writers wrote in place. A reader never sees half a file, and a
  destination this process may not write is left as it is, as the string writers leave it (`QueryWriter.cs:378-386`, the 4.32.1 and
  5.2.7 fixes); T10b pins that. §6 names the change in the changelog.

### 5.7 Saying what went wrong

- **The reader** refuses what it cannot read through `MergeFiles`'s filter, which puts the path first: a truncated shard, trailing
  content, an item larger than the window's cap (§5.1), a compressed file over the decoder's 4 GiB cap (already a
  `ReportDecodeException`, `ReportFileFormat.cs:66`, `:29`). A plain file has no cap.
- **`kronikol merge`** catches `OutOfMemoryException` around each phase it runs, and prints the phase, the shard or the output, and
  the sizes it knows, then exits 1:
  `Ran out of memory reading shard 2 of 2 (/…/2-of-2/TestRunReport.krkl, 466,701,985 bytes of JSON) after reading 1,102,690,554
  bytes from shard 1. The merge holds every shard's scenarios at once; see <wiki anchor>.` The phases are reading, merging,
  rendering the HTML, writing the data file and writing the files beside it. Reading and merging happen inside one public call,
  `MergeFiles` (`MergeableReportRenderer.cs:259-283`), so the command calls an internal form of it that reports each path as it
  starts reading it; the public `MergeFiles` keeps its behaviour and lets the exception through, as today.
- What it cannot catch, it cannot name: on Linux the kernel's OOM killer ends the process with `SIGKILL` (exit 137) when the machine
  runs out, without an exception. The wiki's merge page says so, with the measured heap per gigabyte of JSON (§5.5), so a CI owner
  can size the runner.

### 5.8 What R1 leaves alone

- The HTML page is built as one string, by the code the run uses: 44 MB at #244's size, far from the limit (§2.5). The internal-flow
  value the page carries is R2's (§6).
- `kronikol query` already streams (§2.4); R1 changes only how its window grows (§5.1).
- XML and YAML data files are still built as strings (`ReportGenerator.cs:5374-5375`). The merge does not read them, and no report
  of that size is known in those formats; recorded with Q4.
- The format: no key is added, moved or removed, and the merged files are byte for byte what 5.35.0 writes for the same shards
  (§7, T9).

### 5.9 Where the prototype falls short of this design

§2.3's and §5.5's measurements ran on `probes/prototype.diff`, which has the walker's core but not all of §5.1 to §5.7 (READ, the
diff's line numbers):

- `Parse(string)` still parses the whole string with `JsonDocument` (59-87), so the 15 test files that call it did not exercise the
  walker, and the 515 facts it passed are weaker evidence than their number;
- unknown top-level values are buffered whole into a root document kept to the end (296-305), where §5.1 skips them;
- a `kronikolVersion` after `features` is refused (297-298), where §5.2 scans again;
- the window starts at 1 MB (470), not 128 KB, and doubles with `checked` arithmetic (548);
- the UTF-16 path is 5.35.0's, and invalid UTF-8 throws (§5.3).

None of these changes the memory of §5.5 for shards Kronikol writes, which have no unknown keys, put the version keys first and are
valid UTF-8 (INFERRED).

## 6. Releases

**R1, a patch** (the next free patch number when it ships, claimed at push). Everything in §5: the walker, `ReadFile` and `Parse`
through it, the merge's and the run's plain data files written as streams, `ReportScanner`'s capped growth, and the out-of-memory
message for each phase. No public signature changes, no option, no format change. The changelog names the two behaviour changes: a
merge that could not finish exits 1 with a message, where it used to abort; and a plain data file, the merge's or the run's, is
written to a temporary file and renamed over the old one, where it was written in place.

**R2, a patch, after R1: the internal-flow data in pieces.** `CompressedPage.Raw` turns the page's internal-flow element back into
one JSON string value (`CompressedPage.cs:415-425`). Past 166,666,666 characters System.Text.Json refuses it, and the whole report
fails, in a run and in a merge (§2.5). The diagram sources already leave the page string in pieces of at most 16.8 MB (the
`diagramSources` that `ReportGenerator.cs:2812` hands to `CompressedPage.Build`). R2 carries the internal-flow data the same way, so
no value comes near the limit and the page string does not grow by it, and the page's loader joins the pieces before the popup
script reads them.

R2's own design pass reads the loader and the popup script first; nothing in this plan has read them. It changes the page, so:
- it gets Playwright facts: a popup that opens from a page whose internal-flow data is over 166,666,666 characters, and one from a
  small page;
- it gets a Kronikol4J ledger entry;
- if a page whose data fits keeps today's single value, no golden pin moves.

R2 does not make the BreakfastProvider-shaped full-size merge fit 8 GB: the heap ran out before the wall at 7,700 MiB and at 8 GiB.
Such suites also need Q2, Q3 or Q5.

Nothing else is proposed for #244. Q2, Q3 and Q5 would each be their own plan or release.

## 7. Tests (red first, on 5.35.0)

Each fact that R1 makes pass is run red on `v5.35.0` first (the tests copied into a worktree at the tag; an internal seam that does
not exist there is stubbed to call the old code), then green on R1. The parity facts, marked, pass on both and hold the behaviour
still.

| Id | Fact | On 5.35.0 |
|---|---|---|
| T1 | the internal `Read` over a stream generated as it is read (no file), whose JSON is over 1,073,741,791 characters, most of it one unknown top-level key holding an array of many small strings, plus three scenarios: the scenarios come back, and the window's high-water mark (T3) never left 128 KB | red: `OutOfMemoryException` (the stub is `ReadToEnd` and `Parse(string)`) |
| T1b | the same with the unknown value one string of 300 MB: read, the window grown to hold it once; with the window's cap lowered below it by a test seam, refused by name | red, as T1 |
| T2 | over 2,147,483,648 bytes of JSON, many small tokens: read | red: `OutOfMemoryException` (RUN in R1's red proof, `r1/red-on-5.35.0.txt`; this row first predicted the `StringBuilder`'s `ArgumentOutOfRangeException` past `int.MaxValue` characters) |
| T3 | 3,000 generated scenarios (~150 MB of JSON): the window's high-water mark never passes the larger of 128 KB and twice the largest item | red: the stub reports the document's length |
| T4 | one 5 MB body across many refills of a 128 KB window: read whole, the same string | parity |
| T5 | gates: a `kronikolVersion` after `features` with a keyword-less step reads as 5.35.0 reads it; and each pair of failing checks (no `features` with a bad `formatVersion`; not mergeable with `formatVersion` 99; `mergeableFormatVersion` 2 with `formatVersion` 99; a non-mergeable file with a corrupt `$z` payload) gives 5.35.0's message | parity |
| T6 | order and repeats: `scenarios` before a feature's `name` and `tags`; `background` before `features` (the `Interactions` order equal); a repeated `features`, `scenarios`, `background`, `internalFlowSegments` and `wholeTestFlow` (the last wins) | parity |
| T7 | a shard cut off inside a scenario, inside a string and between scenarios: a `FormatException` naming the file, within a time limit (no loop) | parity of the message; the time limit is new |
| T7b | content after the root (`}x`, a second object), and a `.krkl` whose marker declares another length: refused as 5.35.0 refuses them | parity |
| T8 | UTF-16 LE and BE and UTF-32 LE files with their marks, and a gzip file whose JSON starts with a UTF-8 mark: the same report as their plain UTF-8 twin | parity |
| T8b | invalid UTF-8 inside a body (a lone continuation byte, a cut sequence, an overlong form, an encoded surrogate): U+FFFD where 5.35.0 put it | parity (the prototype throws `InvalidOperationException`) |
| T8c | `Parse(string)` with a lone surrogate (`ArgumentException`) and with a leading U+FEFF (refused) | parity |
| T9 | every existing merge fixture: the merged `.json`, `.krkl` (decoded) and HTML byte for byte what 5.35.0 writes | parity, the whole suite |
| T10 | the merge's plain data file written as a stream equals `Serialize(report)`; a run's plain mergeable and standard files equal what the string path writes; byte for byte | parity |
| T10b | a read-only destination for the plain data file stays as it is, and the merge says it could not write, as 5.35.0 | parity |
| T11 | in process, `MergeCommand.Run` with an out-of-memory raised in each phase by an internal hook: exit 1, the phase and the shard named, nothing half-written under the final name | red: the exception escapes `Run` (out of process, exit 134) |
| T12 | an item larger than the window's cap (a seam lowers the cap): refused by name, exit 1 | red: the stub throws `OverflowException` or reads it whole |
| T13 | `ReportScanner` given a token larger than its window's cap (a seam lowers it): refused by name, never a negative `Rent` | red: `ArgumentOutOfRangeException` from `ArrayPool` |
| T14 | `Parse(string)` goes through `Read`: the window's high-water mark moves when `Parse` runs | red: the stub's `Parse` never touches it |
| T15 (R2) | a run and a merge whose internal-flow data is over 166,666,666 characters write their page, and a popup in it opens (Playwright); a page whose data fits is byte for byte today's | red: `ArgumentException`, "The JSON value of length … is too large and not supported" |

**The acceptance, not in CI.** Two generated shards are written as `.krkl` (`probes/gen_shards.py`): 1,102,690,554 bytes of JSON
and 520,000,000, together over the 1.6 billion characters the issue names. They are merged in a Linux container limited to 7,700
MiB, just under the runner's 7.7 GiB (`podman run --memory 7700m --memory-swap 7700m mcr.microsoft.com/dotnet/sdk:10.0`, script
`results/linux/run.sh`). 5.35.0 prints `Out of memory.` and exits 134. R1 must exit 0 and write both files, and its `memory.peak`
is recorded against the prototype's 5.69 GiB. This plan ran it for 5.35.0 and the prototype (`results/linux-acceptance.txt`,
`results/linux-acceptance-2.txt`); R1's own build runs it again before its tag.

For R2, the shards built from BreakfastProvider's report (`probes/gen_shards_bp.py`) are merged with no memory limit. Today the
render stops at `CompressedPage.Raw`; after R2 it must write the page, and a popup in it must open.

**Mutations** (each must turn a fact red): drop the refill-grow (T4, T3); buffer an unknown key's tokens instead of skipping
them (T1); grow the window with `checked` arithmetic (T12); check each gate as its key is met rather than at `features` (T5); ignore
gates met after `features` (T5); build a feature before its object ends (T6); keep the first of a repeated key (T6); add background
calls where they are met (T6); stop at the root's end (T7b); treat the end of the stream inside a value as the end (T7); read UTF-16
as UTF-8 (T8); drop the replacement pass (T8b); replace a lone surrogate instead of throwing (T8c); write the plain file unindented
or with the default encoder (T10); catch `OutOfMemoryException` only around reading (T11, the render phase); let `Parse(string)`
call `JsonDocument.Parse` (T14).

## 8. Records

- `CHANGELOG.md`: a patch section, the bump stated (no public surface), the behaviour change of §6, the sizes merged.
- Wiki `Merging-Parallel-Reports.md`: what a merge holds (the model, about the run's own peak, §5.5), the out-of-memory message and
  the exit 137 case; `Large-Response-and-Diagram-Handling.md` points at it.
- `MergeableReportReader`'s and `Serialize`'s doc comments.
- `plans/PLANS_STATUS.md` row; the plan's own status line; #244 closed with a comment naming the release.
- `plans/ROADMAP.md` Appendix C: a row for what the plan leaves (Q2, Q3 and Q5, and R2 if Q4 sends it to its own issue), with §5.5's margin, so the next report that grows finds
  the figures.
- Kronikol4J: no merge of its own reads these files, so no ledger entry beyond "no parity impact" (to be checked against its
  `docs/REMAINING_PARITY.md` when R1 ships).

## 9. Questions for the owner

Answered 2026-12-07, every one as recommended ("Go with the recommendations"): Q1 internal; Q2, Q3 and Q5 not in this plan
(ROADMAP Appendix C); Q4 R2 in this plan, after R1.

- **Q1. Public entry points: internal (a patch) or public (a minor)?** A `Read` that takes a way to open its input, and a stream
  form of `Serialize`, would let a library caller merge without the CLI. Recommended: internal now; public when someone asks.
- **Q2. The data file stores each body at least twice.** In BreakfastProvider's report a body is 17.2% of the JSON as the call's
  `content` and 17.3% again inside the scenario's diagram source (§2.6). Where bodies dominate, the copies come nearer half the file
  (43.4% and 50% in the generated shards; the consumer's composition is unknown). Every data file keeps the diagram source,
  mergeable or not, and the merge draws its diagrams from it. A body kept once, with the note in the diagram pointing at it, would cut the file and
  every reader's memory by that share, but every reader of `diagrams` would have to learn the new form: the page's own decoder,
  `kronikol query`, the merge and Kronikol4J. Recommended: a separate plan, measured on the consumer's own shard (the harness's
  `composition.py` runs on any decoded report).
- **Q3. Payloads as bytes in memory (the issue's suggestion 3).** Not needed for #244 by §5.5's numbers. It would lower run and merge
  peaks alike, and it touches a public type. Recommended: no, unless a measured run runs out.
- **Q4. R2: in this plan after R1, or as its own issue?** It is the same kind of fault, one value holding all of something, found by
  measuring #244's sizes with internal-flow data. It stops a run as well as a merge, from about 930 MB of JSON at BreakfastProvider's
  share (§2.5). The consumer of #244 may never reach it. Recommended: in this plan, as a patch after R1, so its numbers stay next to
  the measurements that found it.
- **Q5. A merge without the full search index.** `kronikol merge` renders with fixed options (`MergeCommand.cs:138`,
  `new ReportConfigurationOptions()`), so it always builds the full search index, whatever the run was set to; the data file does
  not record that choice. The index is the largest cost the measurements isolated: with it off, the full-size merge's unbounded
  peak fell from 11.41 to 6.79 GiB and it passed under a 5 GiB heap, so it needs up to about 1.6 GiB of heap at #244's size (§2.5). A flag to leave it out (`--no-search-index`, say) is a new
  option, so a minor. Recommended: not in R1, which fits without it for shards like the ones measured; revisit with Q2 and Q3 when
  the margin of §5.5 runs out, or for a suite heavy with internal flow, which needs one of the three at #244's size.

## 10. Meanwhile

Splitting the run into three shards works with 5.35.0 today (RUN, `results/linux-acceptance-2.txt`, run c). The same 1.57 billion
characters, as three shards of about 523,130,000 bytes and 1,452 scenarios each, merged in the 7,700 MiB container: exit 0, 95.0 s,
5.74 GiB peak, the HTML and the `.krkl` written, 4,356 scenarios read back. Each shard is under the string limit, and 5.35.0's three
copies of one 523 MB shard fit where those of a 1.1 GB shard did not.

Two cautions for the consumer:
- the shards measured carry no internal-flow data, and a suite heavy with it needs more (§2.5);
- the peak is near the container's heap cap, so a fourth shard buys room as the suite grows.

Until then, the consumer's present arrangement, each shard's own results, stays safe.

## 11. Execution

### 11.1 R1, 5.35.1 (2026-12-07)

Built as §5 designs it, with the prototype's shortfalls of §5.9 closed: `Parse(string)` reads through the walker, unknown keys
are stepped over token by token, a gate key met after `features` is honoured (by a scan of the top level when one was not met
before it, and by a second read when one met again would change the answer), the window starts at 128 KB and grows in `long`
to `Array.MaxLength`, UTF-16 and UTF-32 files go through a `StreamReader` that detects the mark, and the decoded bytes go
through the same `StreamReader` as before, so invalid UTF-8 and a leading mark read as 5.35.0's string held them.

What the plan did not name, found on the way:
- **A broken file's first error.** Reading the whole document checked its syntax before anything else, so a shard broken
  twice reported its syntax error. The walker holds the first error a value meets (a corrupt payload, a field of the wrong
  kind), walks the rest of the file for its syntax, and only then throws it; an error in a key given again later is dropped
  with that key. A fact pins each case (`T5_a_syntax_error_after_a_failing_gate…`, `T6_a_key_given_twice…`).
- **A feature or a scenario that is not a JSON object** left `kronikol merge` as an unhandled `InvalidOperationException`
  on 5.35.0 too. `MergeFiles` names the file for it now (a fact, and M17).
- **The culture lint** (`CultureInvariantSourceTests`) caught the new messages' `N0` formats on the first full run.
- **T2's red reason** on 5.35.0 is `OutOfMemoryException`, not the `ArgumentOutOfRangeException` §7 predicted (fixed there).
- **The query's refusal** names the report once: `Could not read <report>: One value in this report is more than … bytes`.
- **A decoder leaves the file open for its owner.** 5.35.0 read a shard inside a `using` that closed the file; the walker
  reads as it goes, and the gzip and `.krkl` decoders it reads through do not close the file they decode, so the first
  build held a compressed shard's file open after the read. The stream the walker reads now owns the file and closes it
  (`A_shard_once_read_is_closed`, a plain, a gzip, a `.krkl` and a UTF-16 shard).

Checks (harness `r1/`): the new facts, 65 in three classes, red on 5.35.0 with stubs for the seams (16 fail, each for the
reason it tests; the 49 parity facts pass on both, `r1/red-on-5.35.0.txt` and, for the seven added after it,
`r1/later-facts-on-5.35.0.txt`; the file-closed facts fail on the walker's first build, `r1/red-handle-before-fix.txt`);
mutations M1 to M22 (`r1/mutations.tsv`); the
core suite, the six projects that touch the merge, the query or the plain writers, the end-to-end suite, and the Release
build of `release.slnf`. The acceptance of §7 (`r1/linux-acceptance-r1.log`): shards of 1,102,696,085 and 519,996,784 bytes
of JSON (`r1/gen-acc-*.txt`), merged in the 7,700 MiB container: exit 0, 109.5 s, `memory.peak` 6,130,376,704 B (5.71 GiB,
the prototype's 5.69), no `max` or `oom` event; the merged `.krkl` is 118,558,618 B, the prototype's size, and
`kronikol query summary` reads 4,576 scenarios from it.

### 11.2 R2, 5.35.2 (2026-12-07)

The design pass §6 asked for found the page's own machinery already fit for it: on a compressed page the popup reads the
map through `decompressGzipBase64`, which hands any value that is not gzip to the loader's `frames.item`, and that resolves a
token (U+0001 and a number) from the diagram sources' pieces. So `CompressedPage.Raw` now adds a map larger than a piece
(`PieceBytes`, 16.8 MB of UTF-8) to the sources and writes its token in `z`, and the page's scripts read it unchanged.
`Plain` (`kronikol decode`) writes such a map back as gzip, and `FromPlain` makes the same choice again, so a page decoded
and written back is the same file. A map that fits a piece stays in the page as one JSON string, byte for byte as before.

What the plan did not name: **Export Filtered HTML** copies only the pieces its diagrams' tokens name, so an export of such
a page lost the map's piece and its popups could not open. The segment element is in the page's head, which the export
copies whole, so the export now reads the element wherever it is and keeps its token's piece
(`report-export-function.js`). The first version looked only at the body's scripts; the new Playwright fact caught it.

Checks (harness `r2/`): `InternalFlowMapPiecesTests`, red on R1's code where the plan said (`r2/red-on-r1.txt`: the
170,000,000-character map fails with `The JSON value of length 170000000 is too large and not supported`), the two
Playwright facts, mutations R2M1 to R2M5 (`r2/mutations.tsv`), and the acceptance: the BreakfastProvider-shaped shards
(`r2/gen-bp-*.txt`, internal flow at its share) merged with no memory limit, exit 0 in 64.5 s at a peak working set of
16.27 GiB (`r2/acceptance-windows.tsv`; R1 and 5.35.0 stop there with exit 1 at the 166,666,666-character value), and in
Playwright's Chromium the merged page opened in 26.3 s, its map of 25,053 segments loaded in 1.5 s from its piece, and a
popup opened and drew (`r2/popup-probe.txt`, `probes/popup_probe.cs`). As §6 said, those shards still need more than an
8 GiB runner: R2 removes the wall, not the memory (§5.5, and ROADMAP Appendix C for what would lower it).

## Appendix A. Harness

See [`LARGE_SHARDS_MERGE_PLAN.harness/README.md`](LARGE_SHARDS_MERGE_PLAN.harness/README.md).
