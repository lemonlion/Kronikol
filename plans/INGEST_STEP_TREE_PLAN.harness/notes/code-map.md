# Code map: how `kronikol ingest` builds steps and gives a call its step

Read-only sweep at 55999241 (5.31.2), 2026-11-07, by a research agent; saved here by the plan's session. Every citation is
a line at that commit. Re-read a cited line before acting on it.

## File aliases

| Alias | File |
|---|---|
| TRR | src/Kronikol/Ingestion/TestRunRecord.cs |
| IR | src/Kronikol/Ingestion/InteractionRecord.cs |
| FS | src/Kronikol/Ingestion/FeatureSynthesizer.cs |
| IA | src/Kronikol/Ingestion/IngestAttribution.cs |
| IP | src/Kronikol/Ingestion/IngestPipeline.cs |
| TA | src/Kronikol/Ingestion/TestAttempts.cs |
| NIW | src/Kronikol/Ingestion/NdjsonInteractionWriter.cs |
| CFS | src/Kronikol/Ingestion/Cucumber/CucumberFeatureSynthesizer.cs |
| CFM | src/Kronikol/Ingestion/Cucumber/CucumberFeatureMerger.cs |
| CTB | src/Kronikol/Ingestion/Cucumber/CucumberTestsFileBypass.cs |
| RG | src/Kronikol/Reports/ReportGenerator.cs |
| SS | src/Kronikol/Reports/ScenarioStep.cs |
| SC | src/Kronikol/Reports/Scenario.cs |
| FDG | src/Kronikol/Reports/FailuresDigestGenerator.cs |
| RRL | src/Kronikol/Tracking/RequestResponseLog.cs |
| RRLr | src/Kronikol/Tracking/RequestResponseLogger.cs |
| STC | src/Kronikol/Tracking/StepCollector.cs |
| QN, QP, QG | src/Kronikol/Query/QueryCommand.Narrative.cs, .Payloads.cs, .GroupBy.cs |
| MRR | src/Kronikol/Reports/Merge/MergeableReportReader.cs |
| IC | src/Kronikol.Tool/IngestCommand.cs |
| SWT | tests/Kronikol.Tests/Ingestion/StepWalkTests.cs |
| SWD | tests/Kronikol.Tests/TestData/StepWalk/ |

## Summary

Two defects, one cause underneath.

1. **The tree.** `FeatureSynthesizer.BuildStepTree` (FS:421-461) keeps only the last top-level step (`currentTop`, FS:428).
   `nested = isAssertion || (record.Level ?? 0) > 0` (FS:438) hangs every level of 1 or more under it (FS:439-444), so a
   grandchild is listed as `0.1`. The contract says no more than that: "> 0 = sub-step of the preceding top-level step"
   (TRR:85). A step record has no id, parent or path field.
2. **Which step a call reads.** The bars are not the cause: in-process steps also draw a bar only at the top level
   (STC:251-252). The resolver picks stamp or walk per scenario: `CollectedStepPaths` returns null when
   `rows.Any(step => step.CollectedId is null && !step.DidNotRun)` (RG:5580). Nothing under `src/Kronikol/Ingestion`
   names `CollectedId` or `OpenStep`. The only code that stamps a call is `RequestResponseLogger.Log` asking
   `StepCollector.OpenStepOf` (RRLr:91-92), which holds no state for ingested test ids. So every ingested scenario takes the
   walk, whose own doc says "A walk reads no deeper" (RG:5551).
   - Nothing on the wire can name a step. `InteractionRecord` has no such field and ignores unknown properties (IR:23).
   - `FromLog` does not write `OpenStep` (IR:251-291). An in-process store written by `NdjsonInteractionWriter` and
     ingested again loses its sub-step paths: case S10 pins `/seed=0` (SWT:420). A second path to the same fault.

**`BuildStepWindows` cannot be reused as it is** (IA:468-490): it reads level 0 only and skips background and untimed steps
(IA:476); a step with no keyword resolves to phase `Unknown` and gets no window (IA:482-483), which is every Playwright
`test.step`; a missing or zero duration gives a zero-width window (IA:485); its only output is Setup/Action.

## Surprises

- **Fixture durations overlap the next step.** [timestamp, timestamp+durationMs] with "deepest window wins" would break pins:
  in N the child's window [.130,.230] runs into the next top-level step, so `/send=1` would become `0.0`; in J8 an orphan
  child holds `/b` and "sub" [.150,.250] holds `/p`; in S10 the top-level steps overlap each other. Windows must be clipped
  to the parent and to the next sibling or bar.
- **A negative `level` is read three ways:** a top-level row in the tree (FS:438), no bar (TRR:241), no window (IA:476).
  J8 pins it as `/n=1`.
- **Untimed rows move to the front of the step list** (FS:98, FS:430). X4 pins it.
- **Replay stamps `UtcNow` on any record without a timestamp** (RRLr:87-88): a time-based stamp must be computed before
  `Replay` (IP:595).
- **Minted ids:** the walk's `latestOpen` assumes ids increase in start order (RG:5439-5443). Every top-level row, barless and
  assertion rows included, needs an id, or the scenario falls back to the walk.
- **Assertions on ingest always go under the last top-level step** (FS:438-444); in-process under the deepest open step
  (STC:630-631).
- **Cucumber lane:** drops every tests-file `step` record of a scenario it owns, at any level (CFM:109-116, IP:548), so a
  reporter's sub-steps vanish there; writes its own step markers with `Level = 0` (CFS:807); has a third kind of window,
  extended to the next step's start (CFS:699-707), used only to place assertions (CFM:401-413).
- **The docs promise more than ingest delivers:** `.claude/skills/kronikol-test-debugging/SKILL.md:173`,
  `references/commands.md:21`, the data-file schema text (RG:8296) and 5.30.0's "Added" entry all say a call's `stepPath`
  names the deepest step it was made in. Only CHANGELOG.md:223 says ingest stays at the top level. `level` is in no
  schema, no CLI help (IC:873), no skill file; only TRR's XML comments (TRR:13-18, 85), FS:409-415, CHANGELOG.md:223 and
  CALLS_UNDER_THEIR_STEP_PLAN.md.
- **The fixture for #240's shapes exists but is not pinned:** `labels/all` holds `nested` (s0) and `deep` (s1), and
  SWT:36-61 asserts only s2 to s19.
- **An attachment's `step` index can only point at a top-level step** (TRR:169-170, FS:355-356).
- **A library host's StepCollector can stamp ingested records:** Replay goes through `RequestResponseLogger.Log`, which asks
  `StepCollector.OpenStepOf(testId)` (RRLr:91-92); a host with state under the same test id gives stale stamps
  (STC:640-664). The gate ignores them, but they still trigger the onward-call rule at RG:5508.

## 1. The wire contract

**Tests file.** `--tests` (IC:82-84) -> `IngestRequest.TestsFile` (IP:16-17), or in-memory `TestRecords` (IP:35-36).
`ReadTestRecords` (IP:807-824) -> `NdjsonTestRunReader` (TRR:257-279) -> `FromJson` (TRR:247-249) with `IR.JsonOptions`
(IR:29-34: Web defaults, camelCase, case-insensitive), then `NormaliseSources` (IP:1189-1217).

A `step` record's fields: `event`, `testId` (required, TRR:34, 37); `testName` (40), `feature` (43), `timestamp` (46,
`DateTimeOffset?`), `status` (49), `durationMs` (52, `double?`), `error` (58), `stackTrace` (66), `text` (71), `keyword`
(74), `keywordType` (83), `level` (86, `int?`), `background` (94), `docString` (97), `docStringMediaType` (100), `table`
(103), `bypassReason` (110), `attempt` (181), `sourceFile` (190), `sourceLine` (196). No id, parent, path or end time.
`step` (TRR:169-170) belongs to attachments only, a 0-based top-level index. `level` is read at TRR:241 (`== 0`), FS:438
(`> 0`), IA:476 (`!= 0`), CTB:56 (`> 0`); CFS:807 writes 0.

**Capture records.** `InteractionRecord` has no step reference. `phase` (IR:102) is the only field that comes from a step.
Unknown properties are ignored (IR:23). `kind:step` carries `text`, `keyword`, `table`, `docString` (IR:129-138) and
becomes an override pair (IR:425-435), with no level or status, `durationMs` unused (`OverrideLog`, IR:508-517).
`kind:marker` carries `markerKind`, `plantUml`, `markerEnd` (IR:174-188), replayed at IR:403-422. `FromLog` (IR:251-291)
and `ToLog` (IR:298-363) never carry `OpenStep` (RRL:41, 47, both internal). The round-trip guard covers public members
only (`RequestResponseLogRoundTripTests.cs:237-242`).

**Documentation.** The only schema in the repo is `schemas/service-card.v1.schema.json`; no `docs/` folder; README links the
wiki (README.md:182-184); CLI help names no fields (IC:873).

## 2. How level > 0 is handled

**Bars.** `IsDiagramMarker` (TRR:237-241) needs a timestamp and either an assertion or a non-background step with
`Level ?? 0 == 0`. `AddDiagramMarkers` (IP:1309-1338) applies it at IP:1326. When the capture has its own raw Step markers,
the capture's bars are used instead (IP:1313-1317). `kind:step` capture records draw bars beside the tests file's
(IP:1319-1322).

**Tree.** FS:192-193 call `BuildStepTree`: sorts by `Timestamp ?? MinValue`, untimed first (FS:430); level 1, 2, 3 all
become children of `currentTop`; an orphan or negative-level step becomes a root row listed as drawing no bar
(FS:445-448); only a level-0 root moves `currentTop` (FS:450-451). Rows are built at FS:481-506 with no `CollectedId` and no
start time. `ScenarioStep` has `Duration` only (SS:38) and `CollectedId` (SS:9, internal). `BarlessRows` set at FS:212-214
(SC:15).

**Addresses** come from tree position when the report is read: `ReportIndex.AllSteps` (Query/ReportIndex.cs:269-291),
`CollectedStepPaths` (RG:5585-5598), the walk over top-level rows only (RG:5553-5568).

## 3. How an ingested call gets its stepPath

**`RunCore` order:** read interactions (IP:505) and tests records (IP:506); Cucumber messages (IP:523-557) and attempts
(IP:562-569); `DropOutsideRunWindow` (IP:572), `Attribute` (IP:573 -> 1094-1151); `DropEarlierAttempts` (IP:574),
`AddDiagramMarkers` (IP:579), `AddSetupBoundaries` (IP:580-587); `Order` (IP:594 -> 1445-1466); `Replay` (IP:595 -> 1497 ->
RRLr:91-92); `FeatureSynthesizer.Build` (IP:598-599), Cucumber `Merge` (IP:616), report generation (IP:694). In
ReportGenerator: store snapshot (RG:271), `dataLogs` (RG:390-392), the attribution `Lazy` (RG:539-544),
`AttributeInteractionsToSteps` (RG:5397-5488).

**The gate that sends a scenario to the walk** (RG:5577-5581):

```csharp
var rows = background.Concat(own).ToArray();
if (rows.Length == 0 || rows.Any(step => step.CollectedId is null && !step.DidNotRun))
    return null;
```

**Per record:** a stamp is read only `if (collected is not null && log.OpenStep is { } open)` (RG:5436); a stamped bar at
RG:5458; otherwise positional, `StepMarkerMatches` against `ordered[n]` (RG:5464-5466), mismatch diagnostic (RG:5468-5471).
`ThroughTheirCalls` (RG:5499-5524): a response takes its request's path; the onward-call rule depends on `OpenStep`
(RG:5508).

**Order effects:** call-tree ordering nests a bar only under a UI action in flight (IP:1610-1630); `--chronological` sets
`CallTreeOrdering = false` (IC:208-209, 573) and sorts by timestamp, untimed first (IP:1439).

## 4. Time-based assignment on ingest

- `BuildStepWindows` (IA:468-490), phase from `PhaseForStep` (IA:445-455). `ApplyPhaseFromSteps` (IA:504-558;
  `--phase-from-steps` IC:296 -> IP:1133-1139): a pair judged at its earliest timestamp (IA:516-530); a capturer's phase
  wins (IA:525-529, 538); windows inclusive (IA:576), latest-started wins (IA:578); no timestamp, no phase.
- `AddSetupBoundaries` (IP:1357-1417; `--separate-setup` IC:299, 536): boundary at the first Action window after a Setup
  window (IP:1369-1377), only if a call came strictly before it (IP:1393), else from the calls' phases (IP:1398-1411).
- Calls to tests: `BuildWindows` (IA:45-86), a test ends at its `end` record or its last timestamp; `AttributeByWindow`
  (IA:110-190), inclusive (IA:399, 422), latest-started wins or only an exclusive match counts; responses follow requests;
  wired at IC:289-295, IP:1120-1131. Claims: IA:224-367, inclusive (IA:324).
- Run, setup and other-run windows: IP:981-1080; pairs judged at their start (IP:1018-1023, 1037); inclusive (IP:1038, 1045,
  1051); untimed kept; an open run window closes exclusively at the next run's start (IP:231-234).
- Attempts: TA:80-114; IP:1158-1183 drops an earlier attempt's calls. Call tree: interval containment, inclusive (IP:1623).
  `MergeDuplicateInteractions`: IP:101-104, 1141-1142.
- `--spans`: a span counts for a call if it starts within 50 ms before the request and before the response (IP:276-277;
  InternalFlow/InternalFlowSegmentBuilder.cs:31, 497). Spans under calls, not calls under steps.
- `BackgroundAttribution.Expire` (Reports/BackgroundAttribution.cs:59-109) changes nothing on ingest.
- Clock: `DateTimeOffset` instants; `durationMs` a double via `AddMilliseconds`; no skew correction, the docs only warn
  (IP:215-217, 236); untimed records get `UtcNow` at replay (RRLr:87-88).

## 5. The Cucumber lane

`BuildFromFiles` (IP:523-532) turns messages into start/step/end records (CFS:502-511, 584, 663-664, 753-763), every step
`Level = 0` (CFS:793-810). The tests file's own `step` records are dropped for every scenario the messages own, at any
level (IP:548, CFM:109-116); a bypass is read first, level 0 only (CTB:30-63). Markers then go through the same bars, the
same phase windows (`KeywordType` from the pickle, CFS:660-664) and the same walk. `Steps` = hooks before + Gherkin steps +
hooks after (CFS:734); hooks only with `IncludeHooks` (CFS:554-567); Background kept apart (CFS:653-656); no `CollectedId`,
no `BarlessRows`. Nesting only for assertions: `GraftAssertions` (CFM:345-393), extended windows (CFS:57-67, 699-707),
`FindHost` (CFM:401-413). Not run: with `IncludeHooks` and a Background, bars are hook, background, steps, while the walk
lists background rows first (RG:5565-5566 vs CFS:580); a Gherkin step with no `testStepStarted` draws no bar (CFS:658) yet
counts as a row.

## 6. Readers of a call's stepPath

- `attribution.Value` (RG:539-544) feeds JSON (RG:5850-5852 -> `MapLogJson` 6173/6203), mergeable (RG:581), XML (RG:6502,
  6597, 6602-6603), YAML (RG:6866, 7030-7031), Failures.md (RG:628 -> FDG:163; `BuildCalls` 327-387; 361-370; `Covers`
  412-413). Schema text RG:8296.
- Merge: MRR:616, MergeableReportMerger.cs:73/379/479, MergedRunOutputs.cs:85, MergeableReportRenderer.cs:236.
- Query: ReportScanner.cs:872-878; ReportIndex.cs:363; Address.cs:105-107, 123-127, 138-141; VerbTable.cs:326; `failures`
  QN:150, 190-194; `steps` QN:423-440, 485-488; `flow` QN:685, 712, 734-747; step address check QN:898-905;
  `interactions --step` QP:147, 191; `http` QP:341-342; `--group-by step` QG:116-119, 161; old-report note
  QueryCommand.cs:436.
- Skill script: .claude/skills/kronikol-test-debugging/scripts/query.py:229, 388, 544, with a copy under templates/skills.

## 7. Tests that touch level > 0

- SWD has 174 `tests.ndjson` cases; seven carry level > 0: N4, `labels/all`, N, Z4, J8, K1, S10 (J8 also level -1). Only
  the unpinned `labels/all` `deep` scenario has level 2.
- SWT pins: Z4 `/inner=- /basket=1 /check=2` (SWT:200); J8 `/o=- /b=1 /sb=1 /n=1 /p=3` (SWT:203); K1 rows `0, 0.0, 1, 1.0`
  (SWT:323-329) and `/x=1` (SWT:372); N4 rows (SWT:332-338); N `/inner=0` (SWT:357); S10 `/seed=0` (SWT:420); `labels/all`
  only s2 to s19 (SWT:36-61) plus no mismatch over the fixture (SWT:63-69).
- IngestPipelineTests.cs:342-418 (a level-1 step draws no bar, becomes a sub-step listed before the assertions);
  IngestAttributionTests.cs:497-510 (a nested step gets no phase window); FeatureSynthesizerBypassTests.cs:52-58 (a bypassed
  sub-step rolls up); CucumberBypassIngestTests.cs:177-184 (a level-1 bypass matches no Gherkin step).
- A window stamp would move N, S10, J8 and K1 (`/x=1` -> `1.0`), and possibly Z4 and K5.
