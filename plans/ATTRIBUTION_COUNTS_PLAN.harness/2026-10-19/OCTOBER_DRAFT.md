# Attribution counts that count what they say, and calls the claims pass keeps whole (#179)

**Date:** 2026-10-19 · **Repo version:** 4.27.0 (`main` at `6f6043e2`; line numbers are for that commit, and no file
under `src/Kronikol/Ingestion/` or `tests/Kronikol.Tests/Ingestion/`, nor `src/Kronikol.Tool/IngestCommand.cs`, changed
since v4.26.9, the version the issue cites) · **Status:** 📝 **Draft, not green-lit.** Written in a worktree of its own
(`Kronikol-179`, branch `plan/179-exclusive-only-count`) while other sessions worked in theirs. Nothing outside
`plans/` changes.

Evidence labels: **RUN** (measured on 2026-10-19 against packages published on nuget.org, with .NET 10 file-based
apps; scripts and verbatim answers in [`ATTRIBUTION_COUNTS_PLAN.harness/`](ATTRIBUTION_COUNTS_PLAN.harness/README.md)),
**READ** (in the source and tests at `6f6043e2`, the wiki at `450844e`, whose pages cited here are unchanged at its
head on 2026-10-19, `21914fa`, or Kronikol4J at its head), **INFERRED** (reasoned from two facts, stated by neither),
**ESTIMATED** (not measured; the step that would measure it is named).

The owner's issue, [#179](https://github.com/lemonlion/Kronikol/issues/179) (2026-10-19, filed against 4.26.9),
abridged:

> Under `WindowAttributionMode.ExclusiveOnly` the ingest records `WindowAttribution ExclusiveOnly: N interaction
> record(s) fell inside more than one test window and stayed unattributed.` Since 4.14.9 a response follows its request
> [...], so a response whose request two windows held stays unattributed with it. That part is right, but the response
> is no longer counted [...]. So N is now the number of calls, not records, and the line disagrees with the
> `UnattributedInteractions` line printed beside it.
>
> On a real run (102 scenarios on parallel workers, with Redis and MongoDB wire taps) rebuilt from the same capture,
> the line read 1,076 with 4.6.0 and 538 with 4.26.9, exactly half. The same 1,028 records were dropped as
> unattributed in both, and every scenario's diagram had the same number of arrows. Compared across the upgrade, the
> line reads as if attribution had got twice as good.
>
> **Suggestion:** Count the responses that stay unattributed because their request was ambiguous, so the line counts
> records, as it says and as `attributed` does. [...] Or keep counting calls and say so [...]. The claims pass doesn't
> have this: a response whose request matched no claim is judged on its own content, so its count of contested records
> counts both halves.

## TL;DR

- **The issue is right.** Since 4.14.9 the `ExclusiveOnly` line counts the calls whose request two windows held, not
  their records. The issue's repro prints `ExclusiveOnly: 2` and `UnattributedInteractions: 2` on 4.6.0, 4.14.7 and
  4.14.8, and `1` and `2` on 4.14.9, 4.26.9 and 4.27.0 (RUN). 4.14.9's changelog does not say the number changed, and
  a fact that 4.14.9 added pins the call count: `IngestAttributionTests.cs:183-204` asserts 1 for a request and its
  response.
- **The underlying cause is where the pass counts.** `ambiguous` goes up when a timestamp is judged
  (`IngestAttribution.cs:163-168`), `attributed` when a test id is written (`:185`). 4.14.9 made the call the unit that
  is judged and left both counters where they were, so one counts calls and the other records. Nothing holds one
  outcome per record that every count is read from, so the next change to the rules can pull them apart again.
- **The same line has a second fault, older than 4.14.9.** It is written before the duplicate merge
  (`IngestPipeline.cs:825-827`; the merge is at `:838-839`), so it says "stayed unattributed" of records a span twin
  then names. For one call that ends whole in `t1`, the line reads 1 on 4.26.9 and 2 on 4.14.7, and no
  `UnattributedInteractions` line is written at all (RUN, probe d).
- **The claims pass splits a call, though the issue says it has no such fault.** A response whose request two tests
  claim is judged on its own content, because the pass remembers only the requests it placed (`:297`, `:312-314`).
  When the response names one of the two, it goes to that test and its request to the window pass. Under
  `InnermostWins` the request lands in `t2` and its response in `t1`, and the report shows a call with "no response" in
  one test and a lone reply arrow in the other (RUN, probe b). No doc, wiki page or open question names this case:
  4.14.9 kept, and Q8 of `PHASE_FROM_STEPS_PLAN.md` asks about, only a request that matched no claim.
- **Two patches, with nothing public added or removed.**
  - **R1:** the window pass decides one outcome per record and reads every count from it, and the line is taken
    after the merge. It then counts the records of calls two windows held that no later step named.
  - **R2:** a contested request keeps its response, and the contested count counts the records of contested calls.
  - **Also in R1, found on the way (F13):** a call under a test id that is only whitespace is counted twice as
    unattributed, once by the ingest and once by the report's orphaned-calls check (RUN, probe g2). The ingest then
    hands such an id to the report as empty, which the check leaves to the ingest (§3.7).

  The public signatures stay. `Ambiguous`'s value doubles for paired traffic, which its doc already promises.
  **The CLI sees only F13's fix:** `kronikol ingest` sets neither `ExclusiveOnly` nor content claims (READ,
  `IngestCommand.cs:412-437`). Kronikol4J has no ingest layer.
- **What R1 prints.** The issue's repro prints 2 and 2 again (RUN on a prototype of both releases, §4.6). On the
  owner's capture R1 prints 1,076, less the responses in it whose request is missing and whose own timestamp two
  windows hold, and less any of these records a span twin named if the run merged duplicates (INFERRED, §2.3). The
  capture is the owner's, so that check is the owner's too.

## 0. Findings

| # | Finding | Evidence | Where |
|---|---|---|---|
| F1 | **The `ExclusiveOnly` line counts calls since 4.14.9.** A response that inherits its request's "no test" (`IngestAttribution.cs:159-162`) is never counted; only a record judged on its own timestamp is (`:163-168`). `attributed` counts both halves (`:182-186`) | RUN, READ | R1 |
| F2 | **A fact pins the call count.** `Under_exclusive_only_a_response_whose_request_two_windows_held_stays_with_it` (`IngestAttributionTests.cs:183-204`) asserts `ambiguous == 1`, and its comment describes 4.14.8 ("the response, in b's alone, went to b") | READ | R1 |
| F3 | **The line is written before the merge.** It says "stayed unattributed" of records a span twin names, and a call captured from both sides, neither naming its test, counts all four of its records before the merge folds them into two. 4.14.7 does the same (d1: E(2), no U line), so this predates 4.14.9; when it began was not checked | RUN, READ | R1 |
| F4 | **The claims pass splits a contested call** whose response names one of the claimants. The report then shows half a call in each test | RUN, READ | R2 |
| F5 | **The contested count counts what each half matched on its own.** A contested request whose response holds no claim counts 1 (c1); a call whose halves both hold the claims counts 2 (c2) | RUN | R2 |
| F6 | **The docs still describe records.** 4.7.2's changelog says "It is recorded when one or more records fell inside two windows" (`CHANGELOG.md:4630`). The `Ambiguous` doc (`IngestAttribution.cs:119-124`) and the wiki (Ingesting-External-Captures.md:471-472) say records too. No changelog says that 4.14.9 changed the unit | READ | R1 |
| F7 | **The docs say a response is judged on its own content only when its request "matched no claim"** (`IngestAttribution.cs:255-256`, `CHANGELOG.md:3345-3346`, Ingesting-External-Captures.md:474). The code does it for a contested request too | READ | R2 |
| F8 | **`kronikol query` shows only the first `Other` message** (`QueryCommand.cs:418-424`). So with claims on, the `ExclusiveOnly` line never reaches a query answer: the header reads `... on "cust-1" (1). (×2)` | RUN | Q8 |
| F9 | **The window pass judges a call by its request's own timestamp.** The run window, the attempt filter and the phase pass judge it by the pair's earliest (`IngestPipeline.cs:735-748`, `:857-868`, `IngestAttribution.cs:516-524`). So a request with no timestamp leaves its call unattributed, though its response's timestamp would place it (a5b) | RUN, READ | Q3 |
| F10 | **`DropUnattributed` counts a dropped request's attributed partner as "unattributed"** (`IngestPipeline.cs:956-974`). Only a split call reaches this (F4, and Q6's case) | READ | Q7 |
| F11 | **The CLI help and two wiki pages say a record goes to "the test that was running at their timestamp"** (`IngestCommand.cs:681-684`, Ingesting-External-Captures.md:266, Integration-TcpTap-Extension.md:124). A response does not | READ | R1 |
| F12 | **No fact checks a count against the records it describes.** The merge fact whose doc says "the numbers say so" (`MergeBeforeDropTests.cs:230-245`) never reads the `ExclusiveOnly` line. `IngestCallPairTests` (three facts) reads no diagnostic at all | READ | R1 |
| F13 | **A call under a test id that is only whitespace is counted twice as unattributed.** The ingest counts its records (`IngestPipeline.cs:843-845`), since every pass reads such an id as none (`IngestAttribution.cs:383-385`). The synthesizer gives it no scenario (`FeatureSynthesizer.cs:149-150`), and the report's orphaned-calls check, which skips null and empty ids only (`Reports/OrphanedCalls.cs:29`), counts its call again (`ReportGenerator.cs:258-259`). `kronikol query`'s header then reads `2 interaction record(s) could not be attributed to a test. (×2)`. An empty id is counted once, as `OrphanedCallsTests.cs:85-93` intends (probes g2, g3) | RUN, READ | R1 |

## 1. How far each claim of the issue was checked

| Claim | Checked | Result |
|---|---|---|
| 4.6.0 and 4.14.7 count both halves; the change came with 4.14.9 | RUN on 4.6.0, 4.14.7, 4.14.8, 4.14.9, 4.26.9 and 4.27.0 | Holds: E(2) U(2) up to 4.14.8, then E(1) U(2) from 4.14.9 |
| `ambiguous` only goes up for a record judged on its own timestamp (L159-L168) | READ at `6f6043e2` (the same lines) | Holds |
| `attributed` counts both halves of a call the pass places (L182-L186) | READ; RUN (a7: `Attributed=2`) | Holds |
| N is now the number of calls | RUN, probe a | Holds for calls wholly inside an overlap. Precisely, N counts the calls whose request two windows held, plus the responses with no request in the capture whose own timestamp two windows held (a4) |
| The line disagrees with the `UnattributedInteractions` line beside it | RUN | Holds. The two are also taken at different points, the first before the merge and the drop and the second after both, so they differ for other reasons too (probes d and e) |
| 1,076 on 4.6.0 and 538 on 4.26.9, the same 1,028 dropped, the same arrows | Not reproducible here (the owner's capture) | Consistent with the code: 2 × 538 = 1,076 (§2.3) |
| The pass already knows them: the pair ids it stored as `null` (L174-L179) | READ | Holds, with a correction. `null` stands for three outcomes: a request two windows held, one no window held, and one with no timestamp. Today the pass cannot tell them apart |
| The claims pass doesn't have this | RUN, probes b and c | Partly. Its count covers both halves only when both hold the claims (c2). A contested request whose response holds no claim counts 1 (c1). One whose response holds a single claimant's claim splits the call (b) |

## 2. What the code does today

### 2.1 The repro across versions (RUN)

The issue's repro (one call, request and response, inside two overlapping windows), run unchanged but for its
`#:package` line (`harness/repro/`, `harness/results/repro-<version>.txt`):

| Version | `ExclusiveOnly` | `UnattributedInteractions` |
|---|---|---|
| 4.6.0 | 2 | 2 |
| 4.14.7 | 2 | 2 |
| 4.14.8 | 2 | 2 |
| 4.14.9 | 1 | 2 |
| 4.26.9 | 1 | 2 |
| 4.27.0 | 1 | 2 |

4.27.0 (`6f6043e2`, published later on 2026-10-19) prints what 4.26.9 prints, in the repro and in every probe. Only the
wall-clock stamps the replay gives a5's untimed records, and the report paths, differ (`results/*-4.27.0.txt`).

### 2.2 Why: the counters sit where the judging happens (READ)

`AttributeByWindow` (`IngestAttribution.cs:125-190`) reads every record that is not a response first (`RequestsFirst`,
`:197-210`), then the responses. Each record that needs a test (`NeedsAttribution`, `:383-385`) goes through these
steps:

1. A response whose pair id is in the map takes its request's answer, a test or `null` (`:159-162`).
2. Any other record is judged on its own timestamp. Under `ExclusiveOnly`, `FindExclusive` (`:413-434`) returns `null`
   with `overlapped` set when two windows hold it, and `ambiguous++` follows (`:165-167`).
3. A request left with `null` puts `null` in the map (`:176-177`), whatever the reason.
4. A placed record counts in `attributed` (`:185`).

So step 1 leaves a record unattributed because of an ambiguous request without ever reaching step 2.

Before 4.14.9 (`5b2c3a32`, its diff of `IngestAttribution.cs`) the map held placed requests only. A response whose
request was not placed fell through to step 2 and was judged on its own timestamp. It was counted when its own
timestamp was in two windows too, and placed (splitting its call) when it was in one. 4.14.9 fixed the split (its F12)
and left the counter in step 2. Its changelog describes the placement change under `ExclusiveOnly`
(`CHANGELOG.md:3340-3346`) but not the count, and its audit's log (`PHASE_FROM_STEPS_PLAN.md`, 2026-10-12) does not
mention the count either.

The pipeline (`IngestPipeline.cs:792-848`) then runs the phase pass, the merge (`:838-839`) and `DropUnattributed`
(`:841`), and counts `UnattributedInteractions` over what is left (`:843-845`). The `ExclusiveOnly` line is written at
`:825-827`, before all of them.

### 2.3 The cases the issue does not show (RUN, probe a)

| Case | 4.14.7 | 4.26.9 | R1 (RUN on the prototype, §4.6) |
|---|---|---|---|
| a1, three calls wholly in the overlap | 6 | 3 | 6 |
| a2, a request in the overlap, its response in `t2`'s window alone | 1, the response in `t2` (split) | 1, both halves unattributed | 2 |
| a3, a request in no window, its response in the overlap | 1 | 0 | 0 |
| a4, a response with no request in the capture, in the overlap | 1 | 1 | 1 |
| a5, a request with no timestamp | 0 | 0 | 0 |
| a5b, a request with no timestamp, its response in the overlap | 1 | 0 | 0 (Q3) |
| a6, both halves in the overlap, the response first in the file | 2 | 1 | 2 |
| a7, the response first in the file, the request in `t1` alone | 1, the request in `t1` (split) | 0, both in `t1` | 0 |
| Every case in one capture, through `IngestPipeline.Run` | E(13) U(16) | E(6) U(16) | E(11) U(16) |

R1 does not bring 4.14.7's numbers back, and should not. 4.14.7 counted every timestamp it judged, including a
response that then split its call (a2, a7) or whose request no window held (a3). R1 counts the records of the calls
that two windows held.

**On the owner's capture.** Take these counts, all INFERRED:

- x: calls whose request and response are both in two windows.
- y: calls of the a2 kind; v: calls of the a7 kind.
- z: responses in two windows whose request no window held (a3).
- w: responses in two windows with no request in the capture (a4).

4.6.0 printed 2x + y + v + z + w = 1,076, and 4.26.9 printed x + y + w = 538 (an a7 call counts 1 on 4.14.7 and 0
on 4.26.9). Either kind puts its response in a different scenario on the two versions. Every scenario had the same
arrows on both, so y = v = 0, and then z = w. R1's window pass counts 2x + w = 1,076 − w. R1 also takes the line after
the merge, so if the run merged duplicates, the records of these calls that a span twin named drop out too. R1 prints
exactly 1,076 only when the capture holds no lone response in an overlap and no twin named one of these calls.

### 2.4 The line is written before the merge (RUN, probe d; READ)

`InteractionMerger.Merge` folds a span pair into its wire twin, both halves together (`InteractionMerger.cs:85-91`).
`Adopt` gives the wire record the span's test when the wire record has none (`:313-318`). By then the line has been
written.

- **d1:** one wire call in the overlap, with a span twin that names `t1`, merge on. 4.26.9 prints only E(1), 4.14.7
  only E(2), and the call is whole in `t1`, with no U line. The line names records that did not stay unattributed.
- **f, the merge fact's own capture** (`MergeBeforeDropTests.cs:230-245`): a wire call that two tests' claims contest
  and two windows hold, with a span twin that names worker-a. 4.27.0 writes C(2) and E(1), 4.14.7 C(2) and E(2), and
  both end with the call whole in worker-a, with no U or D line (`results/probe-f-*.txt`).
- **A call captured from both sides, neither naming its test.** The window pass judges both calls. 4.14.7 counts their
  four records and 4.26.9 their two requests, before the merge folds the four records into two (READ; no probe).

The merge fact `A_rescued_record_is_not_counted_as_dropped_or_unattributed` (`MergeBeforeDropTests.cs:230-245`) runs
under `ExclusiveOnly` through `Contested` (`:189-212`). It checks the dropped and unattributed lines, not this one.

### 2.5 The claims pass splits a contested call (RUN, probes b and c; READ)

`AttributeByClaimsNamingContests` (`IngestAttribution.cs:283-367`) keeps a map of placed requests only: a
`Dictionary<string, string>` (`:297`), filled at `:306-307` and `:354-355`. A response looks itself up there
(`:312-314`). When its request was contested (`:340-345`), or matched no claim, the response finds nothing and is
judged on its own content (`:316-346`). The window pass then sees a response that already has a test and a request that
does not, and judges the request alone.

**b1:** `t1` claims `cust-1` and `t2` claims `cust-2`; the request body holds both, the response body `cust-1` only. The
results are the same on 4.14.7 and 4.26.9:

- `AttributeByClaims` returns `Attributed=1 Ambiguous=1`: the response goes to `t1`, and the request is left.
- With the window pass under `InnermostWins`, the only line is C(1). The request lands in `t2`, the response in `t1`.
- Under `ExclusiveOnly`: C(1) E(1) U(1). The request stays unattributed, the response is in `t1`.
- In the report (`results/query-b1.txt`), the request's scenario lists
  `orders-api → MongoDB  Find /customers  no response  10 ms`. `t1`'s query answer says it has no tracked calls, while
  its diagram draws a lone reply arrow.

**c1** (a contested request whose response holds no claim) writes C(1); the window pass then places or holds the call
as one. **c2** (the claims written on both halves) writes C(2).

### 2.6 The lines beside it (RUN, probe e; READ)

**e1:** two Redis calls and a MongoDB call in the overlap, with a predicate that drops Redis requests. 4.26.9 prints
E(3) D(4) U(2); 4.14.7 prints E(6) D(4) U(2). `DropUnattributed` counts what it drops together with their partners
(`IngestPipeline.cs:937-974`), and `UnattributedInteractions` counts what is left (`:843-845`), both in records. On
4.14.7 the three lines add up (6 = 4 + 2); on 4.26.9 they cannot.

The query header prints the first message of each answer-affecting kind, with a count (`QueryCommand.cs:389-402`,
`:418-424`). The `ExclusiveOnly` line is `Other`, and so are the contested-claims line (`IngestPipeline.cs:813`) and
the other `Other` lines an ingest can write before it, so the header shows it only when it comes first. Probe b's
report shows `... on "cust-1" (1). (×2)`.

### 2.7 The tests today (READ)

- **`IngestAttributionTests.cs`** has these groups:
  - window facts at `:51-260`, with the pair facts at `:112-216`;
  - `ExclusiveOnly` facts at `:792-844`;
  - claims facts at `:873-999`, with Q8's current answer at `:910-926`;
  - the pipeline's lines at `:1001-1101`. The `ExclusiveOnly` line's fact (`:1075-1101`) uses one record with no pair
    and matches by substring.
- **The only fact** with a request and its response both in an overlap under `ExclusiveOnly` is F2's, and it asserts 1.
- **`IngestCallPairTests.cs`** (three facts) and **`MergeBeforeDropTests.cs`** (eight) never read the `ExclusiveOnly`
  line.
- **No fact checks a count against the records it describes**, so a counter that drifts from the placements stays green.

## 3. Design

### 3.1 One outcome per record, every count read from it (R1)

The window pass decides an outcome for each record and derives its counts from those outcomes, instead of counting
inside branches.

```csharp
/// <summary>What the window pass decided for one record.</summary>
internal enum WindowOutcome
{
    /// <summary>The record named its test already, and the pass left it alone.</summary>
    Named,
    /// <summary>Given a test, by its own timestamp or by its request's answer.</summary>
    Placed,
    /// <summary>Its call's timestamp was inside two or more windows (<see cref="WindowAttributionMode.ExclusiveOnly"/>).</summary>
    Ambiguous,
    /// <summary>Its call's timestamp was inside no window.</summary>
    Outside,
    /// <summary>Its call has no timestamp to judge.</summary>
    Untimed,
}
```

- **The map of requests (`:142`) holds `(string? TestId, WindowOutcome Outcome)`.** A response that follows its request
  takes its request's outcome. `Named` becomes `Placed` for it, which is how `attributed` counts it today
  (`IngestAttributionTests.cs:150-164`). A record judged alone gets its own outcome. The rules for which record decides
  do not change, so no placement changes; the facts at `IngestAttributionTests.cs:51-260` and `:792-844` hold that.
- **A new internal method returns the records and their outcomes.** Both public overloads (`:110-117`, `:125-190`) call
  it and return `Attributed = count(Placed)` and `Ambiguous = count(Ambiguous)`. Their signatures stay as they are.
  The 2-tuple overload has been kept unchanged since 3.0.49 added the mode overload beside it (`CHANGELOG.md:10172`).
- **`Ambiguous` counts both halves of a call that two windows held**, as its doc says (`:119-124`). The doc also says
  how a response is counted.
- **`InnermostWins` never yields `Ambiguous`.** So its counts, and the CLI's line (`IngestCommand.cs:450`), do not
  change.

### 3.2 The line is taken after the merge (R1)

`Attribute` (`IngestPipeline.cs:792-848`) keeps what the window pass found ambiguous: the pair ids of those calls, and
the records with no pair id, by reference. After the merge and before `DropUnattributed`, it counts the records that
still need a test and belong to one of those calls. When the count is above zero it writes the line, with the text
unchanged:

`WindowAttribution ExclusiveOnly: {n} interaction record(s) fell inside more than one test window and stayed unattributed.`

- **With merge off**, the count is the window pass's own `Ambiguous`, as long as no two calls share a pair id. With a
  shared id the line counts every unattributed record under it once one of its requests was ambiguous, while the pass
  judges each request alone. The prototype's x3 (one request in the overlap and one before every window, sharing an
  id, each with its response) has `Ambiguous` 3 and prints 4. This follows the pass's own reading of an id as one call
  (§10), and fact 20 pins it.
- **With merge on**, a call a span twin named is not counted, and a call captured from both sides counts its two
  surviving records. The twins of a call carry different pair ids, one minted by each capturer: the merger groups the
  two halves of each call by pair id (`InteractionMerger.cs:107-156`), then matches a wire call to a span call by
  caller, service, verb and last URI segment (`:187-192`) and by how much their intervals overlap (`:226-280`).
  Keying by pair id works because the merge keeps the wire call's records and pair id (`Adopt` is
  `wire with { ... }`, `:315-326`) and removes the span call's records (`:86-89`), so a surviving record carries the
  pair id the window pass judged it under.
- **A record with no pair id keeps its reference.** The merger skips it (`:113`). The phase pass never sets a test,
  and gives a new instance only to a record it phases, which needs a test or a phase written on its pair
  (`IngestAttribution.cs:536-555`). So nothing after the window pass can name it or replace it. The set holding these
  records compares references (`ReferenceEqualityComparer.Instance`, as `IngestPipeline.cs:475` does), since
  `InteractionRecord` is a record type with value equality.
- **Taken before the drop**, the line explains the dropped records too. With no merge,
  E ≤ (unattributed records dropped) + U, with equality when every unattributed record's call was ambiguous (probe e:
  6 = 4 + 2).
- **The diagnostics keep their order:** contested claims, `ExclusiveOnly`, `DroppedUnattributed`,
  `UnattributedInteractions`.

### 3.3 A contested request keeps its response (R2)

In `AttributeByClaimsNamingContests`, a request that two tests claim records its pair id together with its contest. A
response whose request was contested is not judged on its own content. It stays as it is, for the window pass, which
judges the call by its request and gives the response the same answer (§2.2). The response is counted under its
request's contest, so the contested line and its "most contested" list count the records of contested calls.

- **A response whose request matched no claim** is still judged on its own content, as today. Whether that claim
  should claim the whole call is Q6 (Q8 of the earlier plan), and that is the owner's decision.
- **A response read before its request still finds it**, because the pass reads every record that is not a response
  first (`:301`).
- **The line's text stays, and is then true of the call.** It reads `{n} interaction record(s) matched the claims of
  more than one in-flight test and were left for window attribution; most contested: ...` (`IngestPipeline.cs:813`).
  A response that holds no claim (c1) did not itself match two claimants; its call did, judged by its request. This
  is the same reading R1 gives the window line for an a2 response, whose own timestamp one window holds. The docs say
  so (§6).
- **The contested line has no F3 fault.** It is also written before the merge, but it says the records "were left for
  window attribution", which stays true when a span twin then names them.
- **A contested request's response is counted with it** even when it has no timestamp or sits outside every claim
  window, since it is a record of a contested call. The doc says so.
- **Shared pair ids.** When one id is both placed and contested, the placement wins, as the window pass's placed
  request overwrites its map entry (`:183`). Of two contests under one id, the first stays.
- **b1 after R2** writes C(2). Under `InnermostWins` the whole call goes to `t2` (the window pass's guess). Under
  `ExclusiveOnly` both halves stay unattributed, with E(2) U(2).

### 3.4 What does not change

- **Every line's text, its kind (`Other`), and the order the lines are written in.**
- **The signatures** of both `AttributeByWindow` overloads and of `AttributeByClaims`, and `IngestResult`'s members.
- **Placement.** R1 changes none. R2 changes only where a contested call's response goes.
- **The CLI's attribution**, which sets neither mode (see the TL;DR). F13's fix does reach it.
- **The success line** `--attribute-by-window: N interaction record(s) attributed to a test by time window.`
  (`IngestCommand.cs:450`). It says what the pass did, and that stays true after a merge (Q9).

### 3.5 What a reader sees

| Capture | 4.26.9 | R1 | R1 and R2 |
|---|---|---|---|
| The issue's repro | E(1) U(2) | E(2) U(2) | E(2) U(2) |
| Probe a, every case | E(6) U(16) | E(11) U(16) | the same |
| d1, merge on | E(1), the call in `t1` | no line, the call in `t1` | the same |
| d2, merge on | E(2) U(2) | E(2) U(2): now the untwinned call's two records | the same |
| e1 | E(3) D(4) U(2) | E(6) D(4) U(2) | the same |
| b1, `ExclusiveOnly` | C(1) E(1) U(1), the response in `t1` | the same | C(2) E(2) U(2), the whole call unattributed |
| b1, `InnermostWins` | C(1), the request in `t2`, the response in `t1` | the same | C(2), the whole call in `t2` |
| c1, `ExclusiveOnly` | C(1) E(1) U(2) | C(1) E(2) U(2) | C(2) E(2) U(2) |
| g2, a call under the test id `" "` | U(2) and an orphaned-calls U(1) | U(2) | the same |

The R1 and R2 columns were run on a prototype of both releases (§4.6), and every cell held.

### 3.6 Kronikol4J

Kronikol4J has no ingest layer (READ: no tracked file in it names one, and 4.14.9's changelog said the same). Each
release gets a ledger line saying that nothing is ported.

### 3.7 A whitespace test id is counted once (R1, F13)

The ingest hands the report a test id that is only whitespace as an empty one. Before the replay, after the fold
(`Order`, `IngestPipeline.cs:1131-1148`), a record whose id is only whitespace gets the empty id. Every ingest pass
already reads it that way (`IngestAttribution.cs:383-385`), and the report's orphaned-calls check leaves an empty id
to the ingest that counted it (`Reports/OrphanedCalls.cs:20-21`, `:29`). Nothing else changes: the synthesizer gives
neither id a scenario (`FeatureSynthesizer.cs:149-150`), and the fold reads both as unknown.

The check itself does not change. In an in-process run no ingest counts such a call, and the check is its only report
(its summary names a test-id header given some other id, `:10-18`). Making the check skip whitespace would hide those.
Kronikol4J ports only the console warning (`ReportDiagnostics.java:67-69`), not this check, so nothing is ported.

## 4. Tests, in the order they are written

Every fact is written before the code and run red on `6f6043e2`, each failing on its own assertion. Guards (G) pass
there, and the table says what each one guards.

### 4.1 Facts for R1

| # | Fact | File | On `6f6043e2` |
|---|---|---|---|
| 1 | `Under_exclusive_only_a_response_whose_request_two_windows_held_stays_with_it`: `ambiguous` is 2, not 1, and the comment says what the code does since 4.14.9 | `IngestAttributionTests.cs:183-204` | red (1) |
| 2 | `Exclusive_only_counts_both_halves_of_a_call_two_windows_held`, a theory over the file order (request first, response first) | same | red (1 in both cases) |
| 3 | `A_response_whose_request_no_window_held_is_not_counted_even_inside_an_overlap` (a3): 0. The `ExclusiveOnly` form of `:166-181`, which runs `InnermostWins` and reads no `Ambiguous` | same | G, against 4.14.8's rule |
| 4 | `A_response_with_no_request_in_an_overlap_is_counted_on_its_own` (a4): 1. The `ExclusiveOnly` form of `:206-216` | same | G |
| 5 | `A_call_whose_request_has_no_timestamp_is_not_counted` (a5b): 0, both halves unattributed. Changes if Q3 is taken | same | G |
| 6 | `The_window_pass_counts_agree_with_an_independent_reading` (§4.3), in both modes | same | red |
| 7 | `The_exclusive_only_line_counts_the_records_the_unattributed_line_counts`: the issue's repro through `IngestPipeline.Run`, comparing whole messages (E 2, U 2) | same | red (E 1) |
| 8 | `A_call_a_span_twin_names_is_not_counted_as_ambiguous` (d1): no `ExclusiveOnly` line | `MergeBeforeDropTests.cs` | red (E 1) |
| 9 | `A_call_captured_from_both_sides_is_counted_once`: an ambiguous wire pair whose span twin names no test either, merged; E is 2 | same | G. Today's code gives 2 too, by counting the two requests, so this fact kills M5 and M6 rather than proving R1 |
| 10 | `A_rescued_record_is_not_counted_as_dropped_or_unattributed` also asserts that no `ExclusiveOnly` line is written | `MergeBeforeDropTests.cs:230-245` | red (E 1). Its wire call, at T0+10 s, is inside worker-a's window (T0 to T0+20 s) and sweep's (T0+1 s to T0+60 s), set by `Contested` (`:189-212`) (READ; RUN as probe f) |
| 11 | `The_exclusive_only_line_explains_the_dropped_records_too` (e1): E 6, D 4, U 2 | `IngestAttributionTests.cs` | red (E 3) |
| 12 | `The_attribution_lines_keep_their_order`: contested, E, D, U | same | G |
| 18 | `A_call_under_a_whitespace_test_id_is_still_reported_without_an_ingest`: the check counts an in-process call under `" "` (F13) | `Reports/OrphanedCallsTests.cs` | G, against fixing the check instead of the ingest |
| 19 | `A_call_under_a_whitespace_test_id_is_counted_once` (g2): one `UnattributedInteractions` entry, through `IngestPipeline.Run` | `IngestAttributionTests.cs` | red (two) |
| 20 | `A_pair_id_two_calls_share_is_counted_as_one_call` (x3): `Ambiguous` 3, and E 4 with merge off | same | red (1 and 1) |

### 4.2 Facts for R2

| # | Fact | File | On `6f6043e2` |
|---|---|---|---|
| 13 | `A_contested_request_keeps_its_response` (b1, `AttributeByClaims`): both halves unattributed, `Ambiguous` 2 | `IngestAttributionTests.cs` | red (the response in `t1`) |
| 14 | `A_contested_call_is_judged_by_the_window_pass_as_one`, a theory over the two modes, through `IngestPipeline.Run`: both halves in one scenario, or both unattributed, and no scenario holds half a call | same | red |
| 15 | `A_contested_request_s_response_is_counted_under_its_contest` (c1): C 2, with "(2)" in the most-contested list. `The_contested_claims_diagnostic_names_the_tests_and_the_claim` (`MergeBeforeDropTests.cs:214-228`), whose halves both hold the claim (c2), asserts "(2)" today and stays green | same | red (1) |
| 16 | `A_response_read_before_its_contested_request_stays_with_it` | same | red |
| 17 | `A_response_whose_request_matched_no_claim_is_judged_on_its_own_content` (`:910-926`), unchanged | same | G, until Q6 is decided |

### 4.3 The independent reading (fact 6)

The fact contains its own reading of the rule, written from the docs and not from the pass. For each record that
needs a test:

- **Which record decides.** The call's request, when the capture holds one (a record that is not a response, with the
  same non-empty pair id). Otherwise the record itself.
- **What it decides.** Whether that record's timestamp is inside no window, one, or two or more, or has no timestamp.
  A window holds both its ends (`IngestAttribution.cs:399`, `:422`; `IngestAttributionTests.cs:65-74`). Under
  `InnermostWins` the window that started latest wins, and on a tie the window built first, which is the test whose
  first tests record comes first (`BuildWindows`, `IngestAttribution.cs:45-86`; `IngestAttributionTests.cs:95-110`).

The reading gives each record its test and its outcome. The fact compares `Attributed`, `Ambiguous` and every record's
test with what the pass returns.

**The corpus** is 500 captures from a seeded generator (`new Random(179)`):

- two to five tests, with random overlaps, and calls with random gaps;
- a tenth of the calls with no request in the capture, a tenth unpaired, a twentieth with no timestamp, and a tenth
  that name their test; the rest carry the fallback id or none;
- three file orders: in order, responses first, and shuffled.

Pair ids are unique per call; §10 covers shared ids. On `6f6043e2` the fact fails on any capture that holds an
ambiguous call with both its halves.

### 4.4 Mutations

| # | Mutation | Killed by |
|---|---|---|
| M1 | Count only the records judged on their own timestamp (today's code) | 1, 2, 6, 7, 11 |
| M2 | Judge a response on its own timestamp although its request is in the capture (4.14.8's rule) | 3, 6 |
| M3 | Write the line before the merge (where it is today) | 8, 10 |
| M4 | Write the line after `DropUnattributed` | 11 |
| M5 | Track the ambiguous records by reference only | 9, 20 |
| M6 | Count both twins of a merged call | 9 |
| M7 | Count `Placed` for requests only | `IngestCallPairTests.cs:46-85` (expects 2), 6 |
| M8 | Store `Outside` for an ambiguous request | 1, 2, 6 |
| M9 (R2) | Judge a contested request's response on its own content (today's code) | 13, 14, 16 |
| M10 (R2) | Leave the response out of the contested count | 15 |
| M11 (R2) | Keep a response with its request when the request matched no claim | 17 |
| M12 | Leave a whitespace id as it is on the way to the replay (today's code) | 19 |
| M13 | Skip whitespace ids in the orphaned-calls check instead | 18 |

Each mutation must turn its own facts red and no others. The script and its results go in the harness
(`mutations/`), as `PHASE_FROM_STEPS_PLAN.harness/audit/` did.

### 4.5 Proofs before the tag

- **The facts, red first** on `6f6043e2`, each on its own assertion, with the guards green there.
- **The mutations.**
- **The harness, re-run** against each release's package from a local feed. The repro must print E(2) U(2), and
  probes a to g and x1 to x3 must print what the prototype printed (§4.6). The output is saved under `results/r1/` and
  `results/r2/`.
- **The release checklist's suites:** the core suite, the Playwright suite and the search-engine suite, plus
  `release.slnf` built in Release for every target. Nothing in the UI changes, so no Playwright fact is added; CLAUDE.md
  asks for one only for UI features.

### 4.6 The prototype (RUN)

R1 and then R2 were implemented as §3 describes, in a copy of `6f6043e2` extracted with `git archive` into a scratch
folder, and built for `net10.0` only. The diffs are `results/proto/r1.diff` and `r2.diff`; they apply to a clean
extract and give the prototype's files byte for byte. The probes ran against it through `#:project`, with three extra
probes (`results/proto/extra-probes.cs`): x1 is fact 9's capture, x2 fact 12's, and x3 a pair id two calls share.

- **Every cell of §3.5 and of §2.3's R1 column held.** Placement changed only where R2 meant it to, in probes b and c.
  Probe f's `ExclusiveOnly` line is gone under R1, as fact 10 expects, and its contested line still reads "(2)".
- **Fact 9's capture (x1)** prints E(2) on `6f6043e2`, R1 and R2. **Fact 12's (x2)** writes the lines in the order
  contested, `ExclusiveOnly`, dropped, unattributed on all three, and under R1 E = D + U (4 = 2 + 2).
- **The existing facts.** The 393 under `Kronikol.Tests.Ingestion` all pass on `6f6043e2`. On R1, and on R1 and R2,
  392 pass. The one failure is fact 1's, F2's fact (`IngestAttributionTests.cs:203`: expected 1, actual 2), as planned.
  R2 turns no existing fact red, because none covers a contested request whose response holds one claimant's claim.
  `IngestCommandTests`, which reads the window pass's success count, passes 43 of 43 on both.
- **What it changed in the plan:** §3.2's shared-id sentence and fact 20 (x3), and §3.3's two bullets on a contested
  call's response. It also showed that the shortcut for no windows (`IngestAttribution.cs:134-135`) can go: the loop
  returns the same records and zero counts.

Commands, for whoever repeats it: `dotnet build src/Kronikol/Kronikol.csproj -c Release -f net10.0 -m:1` (under
10 s), and `dotnet test tests/Kronikol.Tests/Kronikol.Tests.csproj -f net10.0 -m:1 --filter
"FullyQualifiedName~Kronikol.Tests.Ingestion"` (under a minute after the build). A script run through `#:project`
prints the build's warnings on its first run, so each was run twice.

## 5. Releases and bumps

| Release | Contents | Bump | Why |
|---|---|---|---|
| R1 | §3.1, §3.2 and §3.7, facts 1 to 12 and 18 to 20, F11's help text and wiki lines | patch: the next free one at push | Bug fixes. The public method's `Ambiguous` returns what its doc says, and the changelog states the behaviour change (CLAUDE.md: a fix that changes observable behaviour is still a patch) |
| R2 | §3.3, facts 13 to 17 | patch, after R1 | A bug fix, with no public surface |

R1 and R2 can also ship as one patch (Q4). Version numbers are claimed at push, after reading the other worktrees'
`Directory.Build.props`.

R1's changelog says which versions printed what. From 4.14.9 to the release before R1, the line printed the number of
calls held by two windows, so a count compared across that range reads half. From R1 it counts records again, and a
call a span twin names is no longer counted.

## 6. Documentation

| Where | Change | Release |
|---|---|---|
| `IngestAttribution.cs:18-24` (`ExclusiveOnly`), `:93-108` (remarks), `:119-124` (`Ambiguous`) | ambiguity is counted per record, with a response counted alongside its request | R1 |
| `IngestPipeline.cs:119-127` (`WindowAttribution`), and the comment at `:823-824` | the line counts records and is taken after the merge | R1 |
| `IngestCommand.cs:681-684` (help) | "to the test that was running when their call began; a response follows its request" | R1 |
| Wiki: Ingesting-External-Captures.md:266, :431-433 and :471-472 | the help text; the line taken after the merge; what it counts | R1 |
| Wiki: Integration-TcpTap-Extension.md:124 | a response follows its request | R1 |
| `IngestAttribution.cs:249-266`, `IngestPipeline.cs:129-137`, `TestRunRecord.cs:119-127` | a contested request keeps its response | R2 |
| Wiki: Ingesting-External-Captures.md:456-461, :474 and :476 | the pair rule holds with claims on, except in Q6's case; what the contested count counts | R2 |
| `CHANGELOG.md` | each release, with the history above | R1, R2 |
| `PHASE_FROM_STEPS_PLAN.md`, its Log | a line saying that F12's count is this plan's F1, and that its Q8 is restated here as Q6 | R1 |
| `Reports/OrphanedCalls.cs:20-21`; wiki: Diagnostics-and-Debugging.md:105 | in an ingest, an id that is only whitespace is counted by the ingest once, as an empty one is | R1 |
| Kronikol4J ledger | nothing is ported | R1, R2 |
| `PLANS_STATUS.md` | this plan's row | every step |

The wiki line numbers are for `450844e`, and hold at `21914fa`. Whoever executes this edits the wiki in a worktree of
their own and commits straight away.

## 7. Where it sits in the roadmap

Not placed yet. Placing it edits `ROADMAP.md`, which other sessions are editing too, so it is placed when it is
green-lit. Its neighbours are the stage 1 rows for ingest fixes, such as #130's 1.20 (`ROADMAP.md:255`).

## 8. Found on the way, not in this plan

- **A record with no timestamp is stamped with the ingest's own clock** on replay (`RequestResponseLogger.cs:81-84`).
  This happens after attribution, so the record is drawn last in its scenario.
- **`--attribute-by-window`'s success count is taken before the merge and the attempt filter**
  (`IngestPipeline.cs:486-487`, `:821`, `:839`). So it can count span twins that the merge later removes, and the
  records of an earlier attempt (Q9).
- **A capturer's fallback marker without a fold becomes a scenario** (RUN, probe g1). With `"session"` as the marker
  and no `--fold-unknown`, the two records the ingest calls unattributed are drawn in a scenario named `Session` under
  a feature `Ingested`, which `ResultDefaulted` reports as passed. TcpTap's default marker is `unknown`
  (Integration-TcpTap-Extension.md:142), which the report lists as background calls instead, and the wiki tells
  `--attribute-by-window` users to fold (Integration-TcpTap-Extension.md:124). Observed, not judged: whether a marker
  other than `unknown` should be folded by default is a question for its own issue.
- **The unattributed line counts records a fold then moves** (probe g4), as the wiki says it does
  (Ingesting-External-Captures.md:471).

## 9. What is not known

- **What R1 prints on the owner's capture** (§2.3): 1,076 less the lone responses in an overlap. The owner runs it.
- **How often the claims pass splits a call on a real suite** (F4), and how often Q6's case happens. This needs a suite
  that uses claims, which means the owner's.
- **Whether a host outside this repo reads `Ambiguous`.** None in `src/`, the extensions, `examples/`, `templates/`,
  `tools/` or the wiki does (READ).
- **Whether a capturer outside this repo writes a request with no timestamp** (Q3). None in it does (READ):
  - TcpTap stamps both halves from the tap's clock as the bytes pass (`IProtocolDecoder.cs:76-77`, `TcpTap.cs:594`).
  - ProxyTap stamps the request when it arrives (`ProxyTap.cs:529`).
  - OtlpTap takes the span's own start, and clamps a response stamped before its request (`OtlpSpan.cs:99`).

  The public helper `InteractionRecord.Pair` writes one when its caller passes no request timestamp, which is its
  default (`InteractionRecord.cs:556`, `:578`).

## 10. Risks and traps

- **Pair ids that two calls share.** The window pass already reads a pair id as one call wherever it occurs (the map
  at `IngestAttribution.cs:142`), and counting by pair id after the merge inherits that reading: for responses
  exactly, and for requests as §3.2's x3 shows. The taps mint ids that do not collide: TcpTap and ProxyTap a new GUID
  per call (`TcpTap.cs:976`, `ProxyTap.cs:598`), and OtlpTap a hash of the span id (`MappedSpan.cs:74`). So two calls
  share an id only when a producer reuses span ids, or writes its own ids (READ).
  The independent reading's corpus keeps ids unique. One fact pins today's reading of a shared id: a placed request
  overwrites the map entry (`:183`), and an unplaced one only adds (`:177`).
- **The merge reorders.** `ByTimestamp` sorts the records before the merge (`IngestPipeline.cs:839`), so nothing after
  it may rely on positions.
- **Fact 1 is the 4.14.9 audit's own proof.** It keeps its name, its count and comment change, and the commit says why.
- **Substrings.** The fact at `IngestAttributionTests.cs:1100` matches the line by substring. The new facts compare
  whole messages.
- **The query header.** It hides the line whenever another `Other` comes first (F8). A fact that reads the line through
  `kronikol query` with claims on fails for that reason, not because of R1.
- **Line endings.** A worktree made without `-c core.autocrlf=false -c core.eol=lf` writes CRLF, and its report bytes
  then differ from CI's.
- **The help text** may be pinned by a usage fact. Changing the text changes that fact.

## 11. Questions, with recommendations

| # | Question | Recommendation |
|---|---|---|
| Q1 | What the line counts, and its text | **Records, with the text unchanged** (the issue's first suggestion). Every line beside it counts records, and the prefix is what a reader searches for. "Fell inside more than one test window" is then said of each record's call, judged by its request: an a2 response's own timestamp is in one window, and the docs say how a response is counted. The alternative is the issue's second suggestion, "N call(s) (M records)"; it would change a text that every version since 3.0.49 has printed |
| Q2 | Where the line is taken | **After the merge, before the drop** (§3.2). Taken at the window pass (today), it names records a twin later named. Taken after the drop, it would no longer explain the dropped records, which on the owner's run numbered 1,028 |
| Q3 | Judge a call by its pair's earliest timestamp, as three other passes do (F9) | **Not in R1.** It changes placement only for a request with no timestamp, or a response stamped before its request. No tap in this repo writes either (§9). Only `InteractionRecord.Pair`, with its default, and capturers outside the repo can. Make it a patch of its own if the owner wants the four passes to agree |
| Q4 | One release or two | **Two patches, R1 then R2.** They change different passes, and R2 changes placement where R1 changes only counts |
| Q5 | Where a contested request's response goes (R2) | **With its request** (§3.3), which leaves the call honestly contested. The alternative lets the claims both halves share decide (`t1` in b1). That is a guess: a request that names two tests' data may belong to either |
| Q6 | (`PHASE_FROM_STEPS_PLAN.md` Q8, `:463`, open since 4.14.9) Should a claim found only in a response claim the whole call? | **The owner's decision.** First measure on a suite that uses claims, as that plan says. If it splits calls there, let the response's claim claim the whole call, since the request carried no claim and a claim names its owner. R2 is right either way |
| Q7 | `DropUnattributed` counting an attributed partner (F10) | **No change.** After R2, only Q6's case and a capturer that names the test on a response but not on its request can reach it |
| Q8 | The query header shows one message per kind (F8) | **Not here.** This is `PHASE_FROM_STEPS_PLAN.md` §8 item 4's question (`:429`), left there as a design question; this plan adds a case to it, a real loss hidden behind the contested line |
| Q9 | Take the success line after the merge too | **No.** It says what the pass did, which a merge does not undo, and the CLI's `InnermostWins` cannot write the `ExclusiveOnly` line at all |
| Q10 | A comment on #130 (closed 2026-10-07) | **Yes**, one line naming R1, since F1 came with that issue's audit |

## Appendix A. Edit sites

| File | Release | Change |
|---|---|---|
| `src/Kronikol/Ingestion/IngestAttribution.cs:9-25` | R1 | the `ExclusiveOnly` doc; `WindowOutcome` (internal) |
| `src/Kronikol/Ingestion/IngestAttribution.cs:93-190` | R1 | the outcome map; the internal method; both overloads read their counts from it; the docs |
| `src/Kronikol/Ingestion/IngestAttribution.cs:249-367` | R2 | contested pair ids; the response stays; it is counted under its contest; the docs |
| `src/Kronikol/Ingestion/IngestPipeline.cs:119-137` | R1, R2 | the docs |
| `src/Kronikol/Ingestion/IngestPipeline.cs:817-845` | R1 | keep the ambiguous calls; write the line after the merge |
| `src/Kronikol.Tool/IngestCommand.cs:681-684` | R1 | the help text |
| `src/Kronikol/Ingestion/TestRunRecord.cs:119-127` | R2 | the claims doc |
| `tests/Kronikol.Tests/Ingestion/IngestAttributionTests.cs` | R1, R2 | facts 1 to 7, 11 to 17, 19, 20 |
| `tests/Kronikol.Tests/Reports/OrphanedCallsTests.cs` | R1 | fact 18 |
| `src/Kronikol/Ingestion/IngestPipeline.cs:1131-1148` | R1 | a whitespace test id reaches the replay empty (F13) |
| `src/Kronikol/Reports/OrphanedCalls.cs:20-21` | R1 | the remarks: in an ingest, an id that is only whitespace is no id |
| `tests/Kronikol.Tests/Ingestion/MergeBeforeDropTests.cs` | R1 | facts 8 to 10 |
| `CHANGELOG.md`, every package's version (`Directory.Build.props`), the history action's `VERSION`, the templates' pin | R1, R2 | the release |
| Wiki: Ingesting-External-Captures.md, Integration-TcpTap-Extension.md | R1, R2 | §6 |

## Log

- 2026-10-19, **written** at the owner's ask ("critically analyse 179 and create a detailed, well researched plan to fix
  its underlying issue(s)"). It was written in a worktree of its own on `6f6043e2`, with other sessions running.
  - The repro and the probes were run against published packages only (`ATTRIBUTION_COUNTS_PLAN.harness/`). Nothing
    was built, and no shared checkout was changed.
  - The wiki was read at `450844e`, without updating its shared checkout.
  - Every file:line reference was read on `6f6043e2`.
- 2026-10-19, **verified and extended** at the owner's ask ("make sure the plan is complete and fully accurate, and do
  any deep dives that might change the plan"), in the same worktree, with nothing outside it changed but scratch
  folders:
  - Every reference was read again. Corrected: §3.2's account of the merge (a call's twins carry different pair ids;
    the design holds), §2.3's sums (an a7 call counts 0 on 4.26.9) and its R1 figure (a span twin can name a call),
    §2.4's count for a call captured from both sides, the window bounds and tie rule the independent reading needs
    (§4.3), and four line ranges.
  - Added from runs: 4.27.0 (prints what 4.26.9 prints), probe f (fact 10 is red, RUN), probe g (F13, a double count,
    now in R1, with facts 18 and 19), and a prototype of R1 and R2 (§4.6). Every prediction held, R1 turns only fact
    1's test red, and x3 showed that a shared pair id makes the line count more than `Ambiguous` (§3.2, fact 20).
  - Added from reading: the contested line's text and why it has no F3 fault (§3.3), what the taps write for
    timestamps and pair ids (Q3, §9, §10), the issue's state (open, no comments), and the wiki's head (the cited pages
    are unchanged).
