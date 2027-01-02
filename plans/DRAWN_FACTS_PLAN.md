# What the page draws and `kronikol query` cannot read: #206

**Written:** 2026-12-27, at 5.35.2 (main at `895980fe`, whose `src/` is 5.35.2's). **Status: executing, on the owner's word of 2027-01-02 ("implement the plan in full, going with your recommendations"), every question of §14 as
recommended.** R0 was published 2027-01-02 (wiki `66144fa`), R1 is 5.46.3, R2 follows. §15 is the record.

Evidence labels: **RUN** (measured here by a probe in the harness, on the published 5.35.2 unless it says prototype), **READ** (in
the source, `file:line` at `895980fe`), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #206, not
re-measured). Probes and their output are in [`DRAWN_FACTS_PLAN.harness/`](DRAWN_FACTS_PLAN.harness/README.md). Wiki lines are at
`3786d74`.

#206 reports two things found while an agent integrated 5.11.0 and checked its work through `kronikol query` alone. No verb shows
what a call's activity diagram holds. And `assertions` says a run tracks none when the report draws every one. It suggests a `spans`
verb, and that `assertions` read the notes when the step list holds none, or name the option that adds them.

## 0. Summary

1. **The issue is valid, and it understates both halves (RUN).** Everything it reports still happens on 5.35.2. It
   makes one mistake, which the verb's own advice invites: `IncludeTrackedAssertionsInStepList` is on by default, not off (§1).
2. **`assertions` leaves out nearly everything on a suite of plain tests, and usually does not say so (RUN).** On BreakfastProvider's own xUnit,
   NUnit and TUnit lanes it lists 13 of 896. With `--failed`, on a run with five failed assertions drawn in red, it answers "no
   assertion failed — 1 tracked, all passed" (§2.1).
3. **The `spans` verb the issue asks for would have nothing to read (RUN, READ).** An ordinary data file holds no span. Only the page does, as
   markup, and it leaves out each span's kind, status and reason (§2.2).
4. **The underlying problem is that the page draws two facts by a road the data file does not take, and the query takes the file's silence
   for the run's (§3).** An assertion becomes a step row only when a step is open as it runs, and the verb counts step rows. Spans are
   turned into pictures and dropped.
5. **None of the issue's suggestions is right as it stands (§5).** Reading the notes only "when the step list holds none" still hides 22 of
   23 as soon as one step holds one. Naming the option sends the reader to a switch that is already on. And the verb needs a record first.
6. **A third fault turned up in the source R1 depends on (RUN).** Two assertions made at once in one test can lose one's note: of 400 made in
   parallel, 345 to 365 were drawn (§2.3).
7. **The fix is three steps.** **R0** corrects the wiki pages and the integration prompt, which today asks for a check its own rules forbid.
   It needs no release and is ready as a patch (§8). **R1**, a patch, has `assertions`, `grep` and `steps` read what the diagrams draw and no step
   holds, and fixes the race. It is right for every report already written (§6). **R2**, a minor, records each span once in the data file, for
   9.9% more on BreakfastProvider's, and adds `spans` for the run, a scenario or one call (§7).
8. **A prototype of both was run, not only reasoned about (RUN).** Listed equals drawn on eight real lanes. BreakfastProvider's xUnit suite
   passed whole with spans recorded, and the tree read from the file equals the popup's for all 692 popups. Of 17 new test cases 15 fail on
   5.35.2, and two existing facts change, both of which pin the false premise (§6.6, §7.5).
9. **Six questions for the owner (§14).** The one that shapes the work is Q1, whether spans go in every data file.

## 1. The issue, claim by claim

| #206 says | Verdict | Evidence |
|---|---|---|
| No verb, flag or address reads spans, activities or internal flow | Right | RUN: none of the words is in `--describe` |
| `trace` lists a call's trace and says "parent span ids are not captured" | Right that it says so, and the sentence is wrong. They are captured, and every popup's tree is built from them. They are not written to the data file | RUN; READ `QueryCommand.Trace.cs:146`, `InternalFlowRenderer.cs:161-186` |
| `sizes` gives `internal-flow segments 0` for a suite whose console counted 135 spans | Right, and it is what every ordinary report prints. The row measures a key only a mergeable file has | RUN; READ `ReportGenerator.cs:6078` |
| So whether a call's diagram holds the right spans cannot be checked at all | Right for a call. For the run, `DiagnosticReport.html` (3 KB, with `DiagnosticMode` on) lists each source with how many spans it recorded | RUN `results/diagnostic-report.txt`; READ `DiagnosticReportGenerator.cs:162-180` |
| `IncludeTrackedAssertionsInStepList` is off by default | **Wrong.** It is on, and was at 5.11.0. The verb's own advice says to turn it on, which is likely where the belief came from (INFERRED) | READ `StepTrackingOptions.cs:22`, the same at `44bcc62a` |
| With it at its default, `assertions` answers `this report tracks no assertions` | Right on a suite of plain tests, whatever the option says | RUN |
| `grep "should" --in notes` finds every assertion | Right | RUN |
| The first line is untrue, and a reader concludes the weave failed | Right. The second line is untrue too: the option is on already, so following it changes nothing | RUN |
| Suggestion: a `spans <report> s3/i47` verb with source, name, kind, duration, parent and status | The right need. The verb alone would have nothing to read, and Kronikol's own model of a span drops the kind and the status | §3.2 |
| Suggestion: `summary` or `sizes` counts the spans, and the calls left without any | `summary`, yes. `sizes` measures bytes. A bare count of calls without spans says little: half of a healthy run's have none, for reasons that are no fault | §7.2 |
| Suggestion: `assertions` reads the notes when the step list holds none | Not enough. One assertion under one step hides all the others again (§2.1) | RUN |
| Or it says that the option adds them to the steps | It would not | RUN |

## 2. What goes wrong at 5.35.2 (RUN)

### 2.1 Assertions

A tracked assertion is always drawn as a note. It becomes a row of the step list only when a step is open as it runs. The verb
counts the rows.

BreakfastProvider's own CI run of 2026-12-27 (5.14.0, green, `results/breakfastprovider-lanes.txt`), read with the 5.35.2 engine:

| Lane | Drawn on the page | Listed by `assertions` |
|---|---|---|
| ReqNRoll, in memory | 888 | 888 |
| LightBDD, in memory | 836 | 836 |
| BDDfy, in memory | 903 | 637 |
| xUnit, in memory | 896 | **13** |
| NUnit, in memory | 896 | **13** |
| TUnit, in memory | 895 | **13** |
| xUnit, in docker | 890 | **13** |
| xUnit, external SUT | 775 | **11** |

None of these answers says that anything was left out. Even on the BDDfy lane, where every scenario has steps, 77 of 212 lose some.

The failing case is worse. A suite of twelve tests makes 23 assertions, five of which fail and one of which sits under a step
(`results/shapes-5.35.2.txt`). The page draws five red notes, and:

```
$ kronikol query assertions Reports --failed
no assertion failed — 1 tracked, all passed
5 scenarios failed without reaching a tracked assertion — `failures` has the message
```

Both sentences are false, in the answer to the skill's own recipe for "which assertions failed?". `grep` has the same gap in its
default targets: `"status code" is not in bodies, uris, steps, assertions, names, errors`.

### 2.2 Spans

The repro's call `GET /orders/1` recorded six spans, one of which ended in error with a reason.

| Where | What it holds of them |
|---|---|
| The page's popup | The tree: source, name, depth, whole milliseconds, and each bar's place as a percentage. Not the kind, the status or the reason |
| The data file, by default | Nothing. `activityTraceId` and `activitySpanId` on the call are its own ids |
| The data file with `GenerateMergeableData` | The popup's markup: PlantUML inside an HTML attribute inside JSON, and the flame chart's percentages. No ids, start times, kinds or statuses |
| The console | `InternalFlowSpanStore: 18 span(s).` |
| `DiagnosticReport.html`, with `DiagnosticMode` | How many spans each source recorded |

So the [AI Integration Prompt](https://github.com/lemonlion/Kronikol/wiki/AI-Integration-Prompt) contradicts itself. It says "do not
open TestRunReport.json, TestRunReport.html or any diagram directly", then "Check to make sure that the Activity Diagram spans look
correct".

### 2.3 Two assertions at once: one is not drawn

Found while checking whether the notes can be trusted as a source. When two flows of one test assert at the same moment, one note
can be missing from the diagram (`results/race-5.35.2.txt`):

| Test | Assertions made | Drawn, over three runs |
|---|---|---|
| Eight flows, 50 assertions each, no calls | 400 | 358, 365, 345 |
| 40 requests at once, each with two assertions after it, five tests | 80 each | 76 to 80; all 80 in only 4 of 15 |

In a test with no steps such an assertion is recorded nowhere at all. A call logged in the same instant can go the same way: a fact that
puts one between the two halves of an assertion loses its arrow on 5.35.2 (T14), though none was lost in 1,200 calls here.

## 3. Root cause

### 3.1 Assertions: the reader took one home for the only one

`Track.LogAssertion` adds a row to the step list `if (StepCollector.HasActiveStep(testId))`, and draws the note always (READ
`Track.cs:424`, `:457`). The query was designed from half of that. `REPORT_QUERY_PLAN.md:131-133` says "when
`IncludeTrackedAssertionsInStepList` is off, assertions do not reach `steps` at all — the diagram becomes their only home", and does
not mention the condition beside it. Everything since repeats it:

- the verb's advice (`QueryCommand.Narrative.cs:584-585`);
- the 3.5.0 fix to this same answer, which separated "tracks none" from "none failed" on that premise, and the two facts that pin it
  (`ConfidentNegativeTests.cs:32-72`);
- the data file's schema, and the code's reason for leaving assertion markers out of `annotations`: "those are already structured in
  steps" (`ReportGenerator.cs:5385`, `:8055`);
- the skill's reference, two wiki pages, and Kronikol4J (`InteractionAttribution.java:88`).

An ingest does not have the gap: it makes an assertion with no step a top-level row (READ `FeatureSynthesizer.cs:412`,
`CucumberFeatureMerger.cs:343`).

### 3.2 Spans: a fact kept only as a picture

A run reads its spans once, works out which belong to which call, and hands the result to two renderers of markup (READ
`ReportGenerator.cs:389-396`, `:461-497`). The data file gets that markup when the run is mergeable and nothing otherwise. The
writer's own comment gives the opposite as the rule, "so a reader of the JSON is never told less than a reader of the diagram"
(`:6182`). It holds for calls. Nobody applied it to spans.

`FlowSpan`, the model all of internal flow is drawn from, has eight fields (READ `FlowSpan.cs:27-35`). `Activity.Kind`, `Status` and
`StatusDescription` are not among them, nor are the OTLP span's `Kind`, `StatusCode` and `StatusMessage`, which `OtlpSpan` holds and
`ToFlowSpan()` drops (`OtlpSpan.cs:127-128`).

A summary of internal flow in the standard file was proposed in 2026-08 (`REPORT_QUERY_PLAN.md` §2.6) and deferred for want of
anyone asking (`LLM_FRIENDLY_PLAN.md` §2.4). #206 is someone asking.

### 3.3 The race: a marker is two records

`InsertPlantUml` logs a start and an end (READ `TrackingDiagramOverride.cs:70-74`). Between a start and its end the diagram builder
draws nothing else, because a test may use the pair to stand a fragment in for the calls inside it (`PlantUmlCreator.cs:327-331`,
`:367-368`). A step bar, an assertion note and a row band never do that: each is whole in its first half. When two flows log theirs
interleaved, the second start is ignored. A call logged between the two halves is not drawn either.

### 3.4 What they share

`kronikol query` answers from the data file and takes the file's silence for the run's. Where a fact reaches the page by another
road, the answer is a confident "none", with a remedy that cannot work. The verbs are where it shows. The causes are a reader that
looked in one of two places, and a writer that threw a fact away after drawing it. #201 (background calls) and #146 (when a call was
made) are the neighbouring case, facts the file does hold and no verb prints. They need no new data and are left to their own work.

## 4. How much it matters

- **Assertions: every suite of plain xUnit, NUnit, MSTest or TUnit tests that uses assertion tracking**, and any suite whose tests
  assert outside a step. For most of them the verb has never worked. It has shipped since 3.0.47.
- **Spans: everyone who follows the integration prompt with an agent.** It is also what "why is this slow?" needs next: `flow` stops
  at the edge of the service, and the time inside it is in the spans.
- **The race: tests that assert from parallel flows.** Each loses the odd note, and rarely an arrow.

Looking at real spans at last paid at once: on BreakfastProvider's TUnit lane 127 of 693 popups draw TUnit's own `test body` and
`test case` spans inside the service's activity diagram (§9).

## 5. Options

### 5.1 Assertions

| Option | Verdict |
|---|---|
| **A1. Only correct the message** (the issue's second alternative) | Not enough. `--failed` would still leave out the failures, and the 13-of-896 answer gives no message at all |
| **A2. Read the notes when the step list holds none** (the issue's first) | Not enough, for the same reason: one row is enough to hide the rest |
| **A3. Read the notes always, and list what no step holds** | **Chosen.** The file already holds each one whole: text, result, message, source line. No new key, and it is right for every report already written: 896 of 896 on a 5.14.0 report nobody re-ran |
| A4. Make them top-level rows of the step list, as an ingest does | Rejected here, and put to the owner (Q3). The page of every plain suite would gain a step list, and `Specifications.yml`, `.md`, `.json` and `.xml`, which print every top-level step, would list assertions as the specification. BreakfastProvider commits that file |
| A5. Record them in the data file, as `annotations` | Holds the same facts twice, needs the schema, three writers and the merge, and does nothing for a report already written. Its gain is a faster `grep` on very large reports (§6.4), so it can wait for somebody to need that |

### 5.2 Spans

| Option | Verdict |
|---|---|
| B1. The verb alone (the issue) | Has nothing to read |
| B2. Read the page's popup data, since the page sits beside the file | Rejected. The engine would parse markup that has changed form three times since 3.31.9 (3.35.2, 4.0.1, 5.35.2), need the page to be there and the flame chart to be on, and still have no kind, status, start time or id |
| B3. Read the mergeable file's markup | The same, and an ordinary run does not have it |
| B4. A summary per scenario: a count, a total, the slowest few (`REPORT_QUERY_PLAN` §2.6) | Cannot answer the issue's question, what one call's diagram holds |
| B5. A file of its own beside the report | Keeps the data file its size. Rotation, retained runs, the merge, CI uploads and `query.cs` would each have to learn of a second file that must match the first |
| **B6. Record the spans in the data file, each once, and each call's by its place in that list** | **Chosen.** It is the segments the page draws from, kept as data |

## 6. R1: `assertions` lists every tracked assertion

A patch: bug fixes, with nothing new to call. No data file gains a key. A page, and the diagram
source in its data file, change only where a note was missing.

### 6.1 The reader

- **Which.** For each scenario in scope: the assertion rows of its steps, as today, then the assertions its diagrams draw that no row
  holds.
- **Matching.** Each row accounts for one note, so an assertion under a step is listed once. A row and a note are the same assertion
  when their result, source file, source line and text agree. A row still unmatched takes a note that agrees on all but the text.
  Without a source line (`Track.AssertionPassed("…")` by hand) the text decides.
- **Order.** Rows first, in the step tree's order, so today's lines keep their places. Then the others, in the order drawn.
- **Address.** A row keeps its step address. One no step holds has the address of its note, `s3/d0/n4`, which `note` reads. In
  `--json` its `path` is `null`.
- **A step address** (`assertions s3/2`) answers for the step alone, as today.
- **`--failed` and `--count`** apply to both.

### 6.2 What it says when there is nothing

- None tracked: `no tracked assertions: no step of this report holds one, and no diagram draws one`, then where they come from,
  `Kronikol.AssertionTracking` with `[assembly: TrackAssertions]`, or `Track.That`. The option is no longer named. It never decides
  whether a report has them.
- None failed: `no assertion failed — 896 tracked, all passed`, which is now true. When scenarios failed, `N scenarios failed without a
  failed tracked assertion`.

### 6.3 The other readers

- `grep`, with and without `--number`, searches them under `assertions`, one of its default targets.
- `steps s3` ends with `3 assertions outside its steps · assertions s3` when there are some. It prints nothing for them today.
- `query.py`, the skill's fallback, has no `assertions` command. Its `steps` reads a key the file has never had, `isAssertion`; the
  mark is `assertion` (since 4.14.0).

### 6.4 The cost (RUN)

Reading the notes means reading the diagrams, which are the largest part of a plain suite's file (42% of
BreakfastProvider's). CPU seconds of one Debug build, asked with and without the assertions target (`results/cpu-time.txt`):

| Report | `grep`, assertions left out | `grep`, its defaults | `assertions --count` |
|---|---|---|---|
| BreakfastProvider's xUnit lane, 5.4 MB of JSON | 0.7 | 1.0 | 0.9 |
| The same twenty times over, 108 MB | 3.0 | 3.8 | 3.6 |

Most of that is saved by decoding only the assertion notes. A first version that decoded every note took 6.0 s on the large report. If a
suite ever needs that 0.8 s back, A5 is the way.

### 6.5 The race

A step bar, an assertion note and a row band no longer open a block: the builder draws the fragment of the first half and passes over
the second. A block a test opens itself (`StartOverride` … `EndOverride`) still stands in for what is inside it. A log whose markers
do not interleave draws the same bytes as before (INFERRED; the golden pins check it).

### 6.6 What the prototype proved (RUN)

`prototype/r1.patch` is R1 whole, but for `steps`' last line and the texts.

- **Listed equals drawn on all eight real lanes**: 896 of 896, 903 of 903, and still 888 and 836 on the two where every assertion has a
  row, so none is listed twice. These are 5.14.0's reports, read as they are (`results/breakfastprovider-lanes.txt`).
- The shapes suite lists 23 of 23 with the five that failed, and the 5.11.0 report of #206's shape lists all five of its own.
- **`DrawnAssertionsTests`: 17 cases, 15 of which fail on the published 5.35.2** (`results/facts.txt`). The other two guard what must not
  change. All 17 pass on the prototype.
- Of the 310 existing cases that touch the changed code, `PlantUmlCreatorTests` among them, two change: the pair in
  `ConfidentNegativeTests` that pins the false premise (§10).
- The core suite's `PlantUml` namespace passes whole with the race fixed, 1,135 facts. Of 1,420 in `Tool`, run with R2's prototype in as
  well, the only other failures are five guards that hold a new verb to its texts and flags, which R2 has yet to satisfy.
- **Not run on the prototype:** the rest of the core suite, `QueryScriptEndToEndTests` and the Playwright suite. The release runs them all.
- With the race fixed, the parallel suite draws 400 of 400 and 80 of 80 in every run (`results/race-prototype.txt`).

## 7. R2: spans in the data file, and a `spans` verb

A minor: a new verb and new public members. The page does not change.

### 7.1 The data

```jsonc
"internalFlow": {                       // root, before features; only when the run drew internal flow
  "captured": 135,                      // every span the run captured, or an ingest was given
  "granularity": "AutoInstrumentation",
  "sources": [ { "name": "Orders", "captured": 63, "inScenarios": 63 } ]
},
// on a scenario: its spans, each once, in the order they started
"spans": [
  { "source": "Microsoft.AspNetCore", "name": "GET /orders/{id}", "kind": "Server", "startedAt": "…T21:36:46.3852204Z",
    "durationMs": 521.3062, "traceId": "2c20d3c7…" },
  { "source": "Orders", "name": "Orders.Price", "startedAt": "…", "durationMs": 7.0113, "traceId": "2c20d3c7…",
    "parent": 0, "status": "Error", "statusDescription": "no price list, used the default" }
],
// on a call's request: its spans, by their place in the scenario's list
"spans": [0, 1, 2, 3, 4, 5],
"spansLeftOut": 2                       // spans a call of another test could claim too (#87)
```

- **What a call holds is what its popup is drawn from**: the segment builder's own answer, not worked out again. Calls nest, so a span
  can be in several calls, which is why it is stored once and named by place.
- **A scenario's list is its whole-test flow and its calls' spans together**, so what no call holds is there too.
- **Left out when absent or ordinary:** a kind of `Internal`, a status of `Unset`, a `parent` that is not in the list, `service` in
  process. A run without internal flow writes the bytes it wrote before.
- **`FlowSpan` gains `Kind`, `Status` and `StatusDescription`** as `init` members, so its constructor and its deconstruction do not
  change. `FlowSpan.From` and `OtlpSpan.ToFlowSpan` fill them.
- **Every format.** JSON, compressed or not, XML and YAML, with their schemas, as `DataFormatParityTests` requires.
- **A merge** carries a scenario's spans with the scenario, through the same steps as the warm-up marks: a renamed scenario keeps them,
  a dropped copy's go. It adds up `internalFlow`. When some shards record none, it writes how many, and the verb says so.
- **An ingest** with `--spans` records what it was given.
- **An older tool reads the file as before.** The keys are additions, so `formatVersion` stays, and the scanner passes over members it
  does not know (READ `ReportScanner.cs`, the `At("scenarios", "#")` and `At("httpInteractions", "#")` gates, since 4.16.3). An older one
  than that could take a span's `name` for its scenario's, but it cannot open a `.krkl`, only a plain `.json`.

### 7.2 The verb

`spans <report>`: what a reader checking an integration has to see. What was captured, by source, and the calls that hold nothing, by
why.

```
2139 spans captured · 1711 in a scenario · 692 of 1399 calls hold some · granularity AutoInstrumentation
707 calls hold none:
    513  no trace id recorded: CosmosDB 262, Reporting Database (SQL Server) 189, Breakfast Database (SQL Server) 31, MongoDB 16, BigQuery 15
    194  a message, logged as a moment: Breakfast Provider 78, Google Cloud Pub/Sub 43, Kafka Broker 40, Event Grid 33

source                    captured  in scenarios  failed    median       max
BreakfastProvider.Api         1110           730       0      3 ms   13.17 s
Microsoft.AspNetCore           688           640      11      2 ms   13.23 s
System.Net.Http                189           189       6     95 ms    600 ms
Grpc.Net.Client                 90            90       0     80 ms    2.28 s
Kronikol.Grpc                   50            50       0     88 ms    1.06 s
ClickHouse.Driver               12            12       0      3 ms    2.98 s
spans sN for a scenario's calls, spans sN/iM for one call's tree
```

Those are BreakfastProvider's numbers, from its xUnit lane run here with the prototype (RUN). The reasons are what make the second half
useful. A database call whose tracker records no trace id cannot hold a span, and a message is logged as a moment in which nothing can
start; neither is a fault. The other three reasons are worth a look, and a healthy run has none of them: no span was captured on the
call's trace, its trace has spans but none in its time, or they were left out. A call to the service under test under one of those is
what the integration prompt wants found. (The prototype does not know the message reason yet, so it files these 194 under two others.)

`spans <report> s3` (or `sid:`, `id:`, or a step): the scenario's calls, each with how many spans, how many of them failed, how many
were left out and their sources, and the spans no call holds.

`spans <report> s3/i47`: one call's spans as the tree its popup draws, with what the popup leaves out:

```
s1/i0  Caller → Orders Api  GET /orders/1  OK  166 ms
6 spans

      +7 ms    160 ms  Microsoft.AspNetCore · Microsoft.AspNetCore.Hosting.HttpRequestIn  (Server)
      +7 ms    122 ms    Repro.Orders · Orders.Load
     +16 ms    102 ms      Repro.Orders · Stock.Ask  (Client)  Ok
     +16 ms    101 ms        System.Net.Http · GET  (Client)
    +117 ms      0 ms          Microsoft.AspNetCore · Microsoft.AspNetCore.Hosting.HttpRequestIn  (Server)
    +117 ms     12 ms      Repro.Orders · Orders.Price  ✗ Error: no price list, used the default
```

- **The tree is the renderer's own** (`InternalFlowRenderer.BuildSpanTree`), so a gRPC call is one step here as it is there (#138). When
  that folds spans away the heading says `9 spans, drawn as 7 steps`.
- `--service`, `--count`, `--json`, `--offset` and `--limit` as on the other listings. `--json` gives a call's spans with their place and
  their parent's.
- A call whose spans were left out says so and why, as the popup does.
- **A file without `internalFlow` is refused as `unsupported`, never answered with "none"**: written before this release, when only the
  page had them, or with `InternalFlowTracking` off.

### 7.3 The other verbs

- `summary`: one line, `135 spans captured · 42 of 60 calls hold some · spans`, and a member in `--json`.
- `http s3/i47`: `spans: 6 · spans s3/i47`.
- `trace`: its last line stops saying the parents were not captured, and names `spans sN/iM`.
- `sizes`: a `spans` part. `internal-flow segments` and `whole-test flow` say `a mergeable file's`, so a 0 there stops reading as an
  answer about the run.

### 7.4 The cost (RUN)

On BreakfastProvider's xUnit lane, 212 scenarios and 1,711 spans recorded (`results/span-size.txt`; every variant
compressed at zstd 19, so the shares are what to read, not the sizes):

| The data file | As JSON | Compressed (`.krkl`) |
|---|---|---|
| Without spans | 5,059,780 bytes | 267,711 bytes |
| **As proposed** | +6.9% | **+9.9%** (26 KB) |
| With each span's own id as well | +7.8% | +15.0% |

The page of the same run is 1.1 MB compressed and carries the same spans twice, as PlantUML and as flame rows. Reading: the scanner reads
one more array per scenario. Its cost is to be measured on `tools/query-bench` with spans added, against the budget of `QUERY_PERF_PLAN`.
Writing: the segments exist already, so it is one pass over them, and B4 takes away a larger one.

### 7.5 What the prototype proved, and what is left

The prototype records spans in the JSON file and has the verb (`prototype/r2.patch`). With its `Kronikol.dll` in place of the published
5.35.2:

- **BreakfastProvider's xUnit lane ran whole, 212 of 212 passing.** For all **692 of its 692 popups** the tree laid out from the file alone
  equals the rows the popup draws: depth, source, name and milliseconds. The probe lays it out without Kronikol's renderer
  (`results/popup-parity.txt`). The repro's 28 popups agree too.
- `spans s1/i0` shows the failed span and its reason, which nothing showed before.
- A 5.11.0 report is refused, and told why.

Left for the release: the XML and YAML writers and the three schemas, the merge, the streaming shard reader, `summary`'s line, the
tests, and the texts of §11.

## 8. R0: the texts that are wrong today

These need no release, only the owner's word (Q4). `wiki-r0.patch` in the harness changes four pages, 15 lines added and 8 taken out:

- *Querying Reports*, *Assertion Tracking* and *Step Tracking* say when an assertion is in the step list, that the verb leaves the rest
  out, and how to find them (`grep "✗" --in notes`).
- The *AI Integration Prompt* stops asking for a check that its own rules forbid. Until R2 it names `DiagnosticReport.html` for the
  sources, and has the agent ask the user to click a call or two.

R1's and R2's own wiki edits replace them.

## 9. Found beside it

| # | What | Evidence | Proposal |
|---|---|---|---|
| B1 | Parallel assertions lose notes, and a call can lose its arrow | RUN §2.3 | In R1, since R1 reads the notes |
| B2 | `query.py` reads `isAssertion`, a key the file never had | READ `query.py:405` | In R1 |
| B3 | TUnit's own spans (`test body`, `test case`) are drawn in the service's activity diagram: 127 of 693 popups on BreakfastProvider's TUnit lane, each in a test that made one call of its own | RUN at 5.14.0 `results/breakfastprovider-lanes.txt`; READ at 5.35.2, `InternalFlowActivityListener.cs:44-47` leaves out only `Experimental.System.Net.` | An issue of its own (Q5) |
| B4 | A run works out which span belongs to which call twice, once for the popups and once for the whole-test flow | READ `InternalFlowSegmentBuilder.cs:51-54`, `:80` | In R2, one pass for both. What it saves is not measured |
| B5 | A mergeable file could drop its markup and let the merge draw from `spans` | INFERRED. On BreakfastProvider's xUnit lane the popups' markup alone is 581 KB of JSON (RUN at 5.14.0) and the spans are 347 KB | Later. Older tools must still read such a shard, so it needs a `mergeableFormatVersion` and belongs with v6 |

## 10. Tests

Each is written first and seen to fail on 5.35.2 for the reason it tests, but for T12 and T15, which guard what must not change.

**R1.** `DrawnAssertionsTests` exists in the prototype. It goes through `Track`, the log, the diagram, the data file and the verb:

| # | Fact |
|---|---|
| T1 | A test with no steps lists every assertion it made, with its result, message, file and line, and a `null` path |
| T2 | The address it prints is the note that draws it, and `note` reads it |
| T3 | `--failed` lists a failed assertion no step holds, though a step holds another, and never says none failed |
| T4 | An assertion under a step is listed once, at its step; the ones before and after the step are listed too |
| T5 | A helper that asserts from one source line in a step and out of it makes two assertions |
| T6 | With the option off, every assertion is still listed |
| T7 | Text the note escapes, wraps or cuts at a long token reads the same from the note as from the step list (three texts) |
| T8 | An assertion with no source line is matched by its text |
| T9 | A diagram split into parts lists each assertion once |
| T10 | `grep` finds an assertion's text and its message, and `--number` a number in it; `--in steps` does not |
| T11 | A report with none says where assertions come from, and names no option |
| T12 | A step address answers for the step alone |
| T13 | Two assertions logged at once are both drawn |
| T14 | A call logged between the halves of an assertion is drawn |
| T15 | A block a test opens itself still stands in for the calls inside it |

Still to write: `steps`' last line; a merged report and an ingested one; a retained run (`--run`); the note numbering of `NoteBlocks` against
`Notes` on every diagram in the corpus. `ConfidentNegativeTests` changes on purpose. `The_option_is_only_blamed_when_it_could_be_the_cause`
pins the false premise and becomes "the option is never blamed", and `A_run_that_tracks_no_assertions…` takes the new words. A Playwright
fact opens a report of parallel assertions and counts the green notes.

**R2.**

| # | Fact |
|---|---|
| S1 | Each call's `spans` are its segment's, its scenario's list holds each once in start order, and `parent` names the right one |
| S2 | Kind, status and reason arrive from an `Activity`, and from an OTLP span through `--spans` |
| S3 | A run with internal flow off writes the bytes it wrote before, and so does a call with no spans |
| S4 | JSON, `.krkl`, XML and YAML hold the same spans, and each validates against its schema |
| S5 | A merge keeps them: two shards, a renamed scenario, a dropped copy, a shard that records none, and a merge of a merge |
| S6 | **Parity:** for every popup of a run with nested calls, a gRPC call, a retry, left-out spans and a scenario of two traces, `spans sN/iM --json` gives the popup's rows: depth, source, name and milliseconds |
| S7 | `spans` for the run gives each reason a call holds none its own count; for a scenario it lists the spans no call holds |
| S8 | A file from before the release, and one with internal flow off, are refused as `unsupported`, each in its own words |
| S9 | `--count`, `--json`, paging, `sid:`, `id:` and a response's address, as `CountFlagTests`, `DescribeTests`, `SkillDriftTests` and `QueryCultureTests` demand of a verb. `QueryTestIdTests`' guard needs a reason for the scenario row to leave its spans out |
| S10 | `trace` no longer says the parents were not captured; `http`, `summary` and `sizes` give the counts |
| S11 | `CaptureRedaction.ContentPatterns` reach a span's reason |
| S12 | A guard: every member of `DiagramMarkerKind`, and every member of a popup's entry, is on a list that names the verb that reads it. A new thing drawn and not listed fails |

S12 is what stops the next one. Its list is the answer to "can the query read what the page draws?", kept by the build.

## 11. Edit sites

**R1.** `Query/PayloadReader.cs` (`Notes`, which gains a form that decodes only the notes asked for), `Query/DrawnAssertions.cs` (new),
`Query/QueryCommand.Narrative.cs` (`Assertions`, `Steps`), `QueryCommand.Search.cs`, `QueryCommand.NumberGrep.cs`,
`PlantUml/PlantUmlCreator.cs:326-368`, the comments and the schema description at `Reports/ReportGenerator.cs:5385` and `:8055`,
`Tracking/StepTrackingOptions.cs:21`. Texts: `commands.md` (`assertions`, `annotations`) in both copies of the skill, `query.py:405`,
the CHANGELOG, the wiki's *Querying Reports*, *Assertion Tracking* and *Step Tracking*. Kronikol4J's ledger: its port carries the same
false comment, and its builder the same race (to check).

**R2.** `InternalFlow/FlowSpan.cs`, `InternalFlow/RecordedFlow.cs` (new), `Kronikol.Extensions.Otlp/OtlpSpan.cs`,
`InternalFlow/InternalFlowSegmentBuilder.cs` (B4), `Reports/ReportGenerator.cs` (the three writers and the three schemas),
`Reports/Merge/*` (model, both readers, merger, renderer), `Query/ReportScanner.cs`, `ReportIndex.cs`, `ReportSizes.cs`, `VerbTable.cs`,
`QueryCommand.cs`, `QueryCommand.Spans.cs` (new), and `summary`, `http`, `trace` and `sizes`. Texts: `SKILL.md` (a recipe each for "does
the activity diagram hold the right spans?" and "where in the service did the time go?"), `commands.md`, `agent-instructions.md`, the
wiki's *Querying Reports*, *Internal Flow Tracking*, *AI Integration Prompt*, *Merging Parallel Reports* and *API Reference*, and the
Kronikol4J ledger.

## 12. Releases and neighbours

- **R1, a patch.** Closes the second half of #206. It needs nothing else.
- **R2, a minor.** Closes the first half. It does not depend on R1.
- **History:** neither changes a call's shape or a fingerprint, so no rule bump.
- **Plans written the same day:** #231's R2 and #230 also add root keys to the data file. The keys are different and the places in
  `ReportGenerator`, the readers and the schema are next to each other, so whichever ships second rebases. #239 changes how the scanner
  files a body, and does not touch these lines.

## 13. Risks

| Risk | Answer |
|---|---|
| An assertion listed twice, once as its row and once as its note | Counted on eight real reports: listed equals drawn on every lane, including the two where every assertion has a row. A fact for each text the note escapes or wraps |
| A diagram drawn without the notes (a host writing the file without diagrams) | The verb says it found none in either place. It does not claim that none were made |
| The race fix changes a diagram it should not | Only step, assertion and row markers are read differently, and only where two interleave. A fact keeps a test's own override block as it is |
| The data file grows | §7.4. The page already carries the same spans twice, as PlantUML and as flame rows |
| A span's name or reason holds something private | The page already shows the names. The reason is new, and of the same kind as a failed call's `error`, which the file holds since 3.18.0. `CaptureRedaction.ContentPatterns` should apply to it as they do to `Error` |
| The verb and the popup drift apart | They share the segments and the tree, and a parity fact compares the two on a run that has every shape |

## 14. Questions for the owner

| # | Question | Recommendation |
|---|---|---|
| Q1 | Do spans go in every data file, or only where an option asks? | In every file, with no option. It costs 26 KB on a run whose outputs come to 3.8 MB, and a fact that is only sometimes there is what made `sizes` and `assertions` mislead. `InternalFlowTracking = false` already means none |
| Q2 | Is each span's own id recorded? | No. It is a third of the cost, because the digits do not compress, and an app's log line already finds its call by its trace id (`trace <id>`). It can be added later without breaking anything |
| Q3 | Should assertions made outside a step also show in the page's step list, as an ingest shows them? | Not here. It would change every plain suite's page, and the specification files unless those leave assertions out. If you want it, it is a minor of its own |
| Q4 | May R0's wiki corrections be published now, before any release? | Yes. The pages send readers to an option that cannot help |
| Q5 | File an issue for TUnit's spans (B3)? | Yes |
| Q6 | Should the page mark a span that failed, now that its status is known? | Later, on its own. Nobody has asked, and it changes the popups |

## 15. The record

**R0, 2027-01-02.** The four wiki pages as `wiki-r0.patch` has them, `66144fa`. R1's and R2's own edits replace them.

**R1, 5.46.3, 2027-01-02.** As §6 has it, but for what building it showed:

- **A row and a note are paired by what they say, and never by their source line alone** (§6.1 had that as the last resort). Over
  some 12,000 random assertions no pair needed it, and where a row's own note is missing, as parallel flows lost some before
  this release, it hid another assertion of that line. Of two failures that read alike, the message tells them apart, and two messages are
  two assertions even where only one note is drawn: the review's worst find was the failure of a scenario that a row with its words had taken.
- **Kronikol4J draws the note without the stereotype**, in the colour alone. Both forms are read.
- **A row without a source line (before 3.0.47) or a note without one (an ingest before 4.14.0) is paired by its text.** The prototype
  listed those twice.
- **A label can have several lines**, as it quotes a compared value, and the note does not say where its message begins. It begins where the note goes
  on as the scenario's error opens, and where the error is another failure's, as it is of each attempt of a poll but the last, where the label's quotes
  close. Looking for the rest of the note anywhere in the error found the end of other messages, and took a minute over an error of 4 MB.
- **"Outside its steps" is not always what such an assertion is** (§6.2's words for the line under `steps`). On BreakfastProvider's BDDfy lane, on 5.14.0, 266
  are drawn below the bar of the step that made them and no step lists them: a step was closed at its first `await` until 5.30.3. The line says
  *in its diagram alone*.
- **The failure message was not escaped**, as the label has been since #210: a `~` vanished from the page, two addresses on a line were
  drawn in italics, and the text read back was not the message. It is now, in process and in an ingest.
- **The text is broken before it is escaped.** Escaped first, as the label was, a long token with one character of markup in it was never broken, and the
  cut of another could fall inside an escape: the message's new escape would have drawn a URL with a `~` 3,584 pixels wide where it drew 710. And a line
  the break starts is escaped as a line's start, in a step's bar too: one that began with `==` was a heading.
- **A block is one whatever kind its author gives it** (`StartOverride` takes one). How a fragment was put in decides, and its kind only where a capture
  says nothing else.
- **What PlantUML takes for a comment was lost in any note**, a payload's included: the text between a `/'` and a `'/` that ends its line. The reader who
  tried to break the builds came upon it with a random message.
- **A captured page's own `<font>` tags were taken for Kronikol's**, by the query's reader and the page's copy alike, so a label with one did not read as its row.
- **A section opened with `StartOverride` ended at the first assertion, step or row in it**, whose second half closed it; the calls after it
  were drawn though the wiki says they are not. And two fragments a test inserts itself at once lost one, as assertions did. Both
  are the race's cause (§3.3) and go with it. An assertion inside such a section is still not drawn, so with no step open nothing has it.
- **An empty answer about one scenario spoke of all**: `assertions s3 --failed` counted the others' failures.
- `assertions` takes the address of a note, as it prints it.

Checked: `DrawnAssertionsTests` has 114 cases; with the other classes, 88 fail on 5.45.4's behaviour; 92 deliberate breaks, each caught (`probes/breaks`); an
independent reader of three builds in turn, who found nine faults in the first and seven in the second, each with its fact now; eight of BreakfastProvider's
reports of 2027-01-02 list what they draw (`results/breakfastprovider-lanes-r1.txt`), one of them with three red notes the old verb denied.

## Appendix A. Harness

`DRAWN_FACTS_PLAN.harness/README.md` lists each probe with the section it backs, how to run it, and where the real reports come from.
