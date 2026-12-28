# Producers of ingest input: do they know which step a call was made in?

Research for #240 (a call made in a nested step reads its top-level step; nested steps flatten one level).
Question: can a producer name the step on the call record, or does it only know times?

Read on 2026-11-07, read-only:

- Kronikol worktree `C:/Code/Kronikol-240` at 55999241 (5.31.2).
- Wiki `C:/Code/Kronikol.wiki`, `origin/master` after `git fetch -q` (pages read with `git show`).
- Kronikol4J `C:/Code/Kronikol4J`: its local `main` is at 92d6b28 (2026-10-12), behind `origin/main` at bd47938
  (2026-11-07). Everything below is read from `origin/main` with `git show`, nothing fetched or checked out.
- The reference Playwright reporter: a local snapshot at `C:/Code/sidekick-wt-routeload/tests/` (not a git
  checkout; files dated 2026-08-22). The wiki says the reference lives in the sidekick-intelligence-e2e repo
  (`Integration-Playwright.md:102`); this copy may be older than that repo.
- Playwright: docs on playwright.dev, source on GitHub `main`, and the installed 1.62.1 under the sidekick
  snapshot's `node_modules` (`@playwright/test` and `playwright-core` both 1.62.1).

Nothing was run: no browser launched, no tests executed. Statements marked *inferred* come from reading code
and were not measured.

---

## 1. Verdicts

| Producer | Writes `level`? | Writes step time? | Step on a call? | Knows the call's step at capture time? |
|---|---|---|---|---|
| Sidekick Playwright reporter (tests file, `ui` records) | **yes**, depth among emitted `test.step`s | yes: `startTime`, `duration` | no | It sees no backend call. It reads the whole step tree post hoc at `onTestEnd`; for `pw:api` actions it has the exact parent `test.step` but does not write it. |
| Sidekick fixture + proxy/TCP/OTLP taps (the calls) | n/a | n/a | no | **no**: headers and `traceparent` are set once per browser context; taps get test id and trace only. |
| Kronikol ProxyTap / TcpTap / OtlpTap via `NdjsonInteractionWriter` | n/a | n/a | no | **no**: the header contract has no step; taps attribute by test id, trace id, or window. |
| Jest harness (wiki recipe, `plans/INGEST_FIDELITY_PLAN.harness/otel-jest/recipe`) | **no** | yes: `timestamp`, `durationMs` to the next step | no | **could, trivially**: steps are its own sequential lifecycle steps, and the capture points already read the test id from a global and an `AsyncLocalStorage` scope; a step would ride the same channel. Not written today. |
| Cucumber Messages lane (playwright-bdd, cucumber-js, Cucumber-JVM, via Kronikol's importer) | importer writes `Level = 0` always | yes: `testStepStarted`, step duration | no | Cucumber has no nested steps; cucumber-js runs a scenario's steps one after another and its `BeforeStep` hook gets `testStepId`/`pickleStep`, so an in-process capture point could name the step. The messages carry no calls. |
| LightBDD example's `KRONIKOL_PROJECT_NDJSON` hook (in-process store through `NdjsonInteractionWriter`) | no tests file | step bars as `marker` records, top level only | no | **yes in process, dropped on the wire**: every log carries the in-process `OpenStep` stamp, which `FromLog` does not write, and a test pins that the ingest feed never carries it (a per-process counter). |
| Probe reporters in plan harnesses | no / hand-written | partly | no | not producers of steps (start/attachment/end only, or fixed fixtures). |
| Kronikol4J | n/a | n/a | n/a | **not a producer**: no NDJSON writer, no ingest. Its own attribution is positional, top level only, and its logs carry no step. |
| Kronikol.Playwright (.NET) | n/a | n/a | n/a | not a producer: stamps headers only; Playwright .NET has no reporter/step API. |

Templates, `tools/`, `templates/skills` and `.claude/skills` reference files contain no producer of ingest input
(the skill files are about reading reports).

---

## 2. What the formats let a producer say today

- **Tests file `step`**: `level` is the only structure. `TestRunRecord.cs:85-86`: "nesting depth. 0 / absent = top
  level (draws a delimiter); > 0 = sub-step of the preceding top-level step." No step id, no parent, no path. Only
  a level-0 step with a timestamp draws a bar (`TestRunRecord.cs:237-241`).
- **The synthesiser flattens**: `FeatureSynthesizer.BuildStepTree` (`FeatureSynthesizer.cs:409-461`) sorts the
  records by timestamp (`:430`, a stable sort) and hangs every `level > 0` record, and every assertion, under the
  most recent top-level step (`:438-452`). Level 2 and level 1 are the same thing today.
- **Interaction record**: no step field of any kind (`InteractionRecord.cs:37-235`: type, method, uri, names,
  content, headers, status, error, testDouble, traceId, requestResponseId, timestamp, testId, testName, categories,
  phase, metaType, kind, durationMs, text, keyword, table, docString, passed, message, sourceFile, sourceLine,
  markerKind, plantUml, markerEnd, activityTraceId, activitySpanId, trackingIgnore, capturedBy).
- **The one existing step reference**: an `attachment` record's `step`, "0-based index of the **top-level** step"
  (`TestRunRecord.cs:169-170`; wiki `Ingesting-External-Captures.md:218`). The sidekick reporter files a nested
  step's attachment under its top-level ancestor because that is all the field can say
  (`kronikol-reporter.ts:418-446`).
- **Header contract**: `Constants/HttpHeaders.cs:8-12` has ignore, test name, test id, caller name and trace id. No
  step. The taps read nothing step-like (grep of `Kronikol.Extensions.{ProxyTap,TcpTap,Otlp}`).
- **In-process stamp is deliberately not on the wire**: `RequestResponseLog.OpenStep` is internal, "Never written
  to a report" (`RequestResponseLog.cs:36-46`); `InteractionRecord.FromLog` (`InteractionRecord.cs:251-291`) does
  not write it; `StepIdentityIsNeverWrittenTests.cs:7-10` explains why ("A step's id comes from one counter per
  process, so a report that wrote it would differ on every run") and `:70-75`
  (`Nor_does_a_record_on_the_ingest_feed`) pins that `FromLog(...).ToJson()` does not contain it. Any new field on
  the call would have to be a stable reference (a path such as `0.1`), not that id.

---

## 3. Producers, one by one

### 3.1 Sidekick Playwright reporter (the wiki's reference implementation)

`C:/Code/sidekick-wt-routeload/tests/kronikol-reporter.ts` (465 lines) and `kronikol.ts` (461 lines). The wiki
calls it "~150 lines" (`Integration-Playwright.md:102`).

- Reads Playwright's step tree once, at `onTestEnd`: "Zero spec changes: the source is Playwright's own step tree
  (`TestResult.steps`), read once at `onTestEnd`" (`:14-15`, `:95`).
- `walk` (`:117-162`) recurses the tree. Hook and fixture subtrees are skipped except Gherkin Background steps that
  playwright-bdd generates into `beforeEach`, readmitted by source line (`:109-122`). Only `test.step` increments
  depth (`:127-133`); `expect` and `pw:api` steps do not.
- **Writes `level`**: `steps.push({ step, level: stepDepth, ... })` (`:130`) and `emitStep` writes `level`,
  `timestamp: step.startTime`, `durationMs: step.duration`, status and error (`:227-245`, fields at `:239-241`).
  Top-level steps are emitted only when `stepDelimiters` is on, which defaults to true (`config.ts:145`); nested
  ones always (`:129`).
- **Records are written in pre-order of the tree, after the walk**; assertions are written during the walk
  (`:134-145`), so in the file they precede the step records. Ingest re-sorts by timestamp, stably, so
  same-millisecond ties fall back to file order. *Inferred* risk: an assertion at the same millisecond as a step's
  start sorts before that step.
- **`ui` records** (`kind: "ui"`) for `pw:api` actions: start time, current URL, and `durationMs` "until the next
  action (or the end of the test)" (`:175-196`), so action windows never overlap by construction. The walk has each
  action's parent `test.step` in hand (recursion; `TestStep.parent`) but does not write it.
- Writes no step reference on any call; it never sees backend calls.
- Writes `testrun` records at `onEnd`/`onError` (`:360-390`). Its type comment says Kronikol ignores `testrun`
  (`kronikol.ts:150-156`); stale since ingest reads it for the run window (`TestRunRecord.cs:215-221`; wiki
  `Ingesting-External-Captures.md:559-562`).

### 3.2 Sidekick fixture and the taps (where the calls come from)

- One identity per test, minted in an auto fixture; `context.setExtraHTTPHeaders(trackingHeaders(identity))` once,
  before the test runs (`fixtures.ts:164-184`, the call at `:172`). The `request` fixture gets the same static
  headers with caller `playwright` (`fixtures.ts:129-150`).
- The headers are the four `test-tracking-*` ones and `traceparent: 00-{testId}-{rootSpanId}-01`
  (`kronikol.ts:47-64`): one root span per test, the same for every request.
- The only span the suite exports is that root, after the test (`otel.ts:42-96`). No step spans.
- Proxy taps on each hop attribute "by those headers, or, on a hop that dropped them, by the `traceparent` trace
  id" (`kronikol.ts:4-10`). Custom headers do not survive an uninstrumented hop: "the header dies at dojo-web, which
  won't forward what it doesn't know" (`otel.ts:4-5`).
- So for every tapped call the producer side knows: test id, trace id, the tap's timestamps. Not the step.

### 3.3 Kronikol's taps

`ProxyTap`, `TcpTap` and `OtlpTap` write through `NdjsonInteractionWriter` when out of process (wiki
`Integration-ProxyTap-Extension.md:254`, `Integration-TcpTap-Extension.md:276`, `Integration-Otlp-Extension.md:232`).
Identity comes from headers, `traceparent`, a resolver, or `--attribute-by-window`
(`Ingesting-External-Captures.md:489-534`). The OTLP tap maps each client span to a call with `TestId` = trace id
and the span's own ids (`Integration-Otlp-Extension.md:33`). None knows a step.

### 3.4 Jest harness

Wiki `Ingesting-From-Jest.md`; the same files ran as `plans/INGEST_FIDELITY_PLAN.harness/otel-jest/recipe/kronikol/`.

- Steps are the lifecycle's: the first `beforeEach` `hook_start` opens `Given`, `test_fn_start` opens `When`
  (wiki `:104-110`; repo `environment.js:53-58`). They are kept and written at `test_done` with
  `durationMs: (next?.started ?? Date.now()) - step.started` (wiki `:111-122`; repo `environment.js:60-68`):
  contiguous, non-overlapping windows. **No `level`.**
- The capture points stamp each call with the test id from an `AsyncLocalStorage` scope or the environment's
  global (`capture.js:15-18`; wiki `:169-172`), and with `trace.getActiveSpan()`'s ids (`capture.js:26-28`). The
  inbound hook runs the rest of the request inside the scope "so a call the service makes after the test moved on
  keeps its test" (wiki `:144-147`; `capture.js:43`). Under MSW "the listener runs inside the span the service made
  the call in" (wiki `:150-152`): async context flows from the service's code into the outbound listener.
- So a step could be carried exactly as the test id is: a global for the lifecycle steps (sequential, so a global is
  exact), or an `AsyncLocalStorage` scope opened by a `step(name, fn)` wrapper for nested or concurrent steps.
  Nothing writes it today. The wiki's only planned addition is flat named steps: "`step('When the card is charged')`
  between sections of a test, closing one step and opening the next" (`:469-470`).
- Jest has no native step. jest-cucumber runs Given/When/Then as plain calls inside one Jest test (its README);
  Allure's Jest integrations offer nested step callbacks. Any of these runs in the same process as the capture
  points, so the harness owns the step and can expose it.
- `test.concurrent` breaks the global: "would need the id in a scope of its own" (wiki `:466-468`). The same holds
  for a step.

### 3.5 Cucumber Messages lane

- Kronikol's importer turns each Gherkin step into a tests-format record with `Level = 0`, `Timestamp` from
  `testStepStarted`, `DurationMs` from the result (`CucumberFeatureSynthesizer.cs:793-810`, `Level = 0` at `:807`).
  Gherkin has no nested steps.
- With `--tests` too, "the reporter's own `step` events for that scenario are therefore dropped"
  (`CucumberFeatureMerger.cs:14-19`; wiki `Integration-Cucumber-Messages.md:190-197`). In the playwright-bdd lane
  this drops every nested `test.step` the reporter wrote, so sub-steps of Gherkin steps vanish there entirely.
  Assertions are placed by time: "nested under the Gherkin step whose time window contains them" (`:198-199`).
- cucumber-js runs a test case's steps strictly in order: `for (const testStep of this.testCase.testSteps) { await
  this.aroundTestStep(...)` in `runAttempt()` (`src/runtime/test_case_runner.ts`, main). `BeforeStep`/`AfterStep`
  receive `{pickle, pickleStep, gherkinDocument, result, testCaseStartedId, testStepId}` (`docs/support_files/
  api_reference.md`; `BeforeStep` without `result`). Parallelism is per scenario across workers
  (`docs/parallel.md`: "Cucumber supports running scenarios in parallel"; on main the workers are threads in the
  main process). So an in-process capture point can know the current step; a tap cannot.
- Timestamps are not always trustworthy: "playwright-bdd 9.2 stamps a step it never reached (`SKIPPED` after a
  failure) with the *test case's* start time, and stamps `testCaseFinished` before the last step reports back"
  (wiki `Integration-Cucumber-Messages.md:263-267`).

### 3.6 LightBDD example's projection hook

- `ConfiguredLightBddScope.cs:40, 44-57`: at global tear-down, if `KRONIKOL_PROJECT_NDJSON` names a file, every
  entry of `RequestResponseLogger.RequestAndResponseLogs` goes through `NdjsonInteractionWriter`. No tests file is
  written. "Test-only ... Not a library feature" (`:44-49`).
- In process, each log was stamped when logged: `RequestResponseLogger.cs:90-92` sets `OpenStep` from
  `StepCollector.OpenStepOf`, the flow's own step (`StepCollector.cs:105-124`). So this producer knows every call's
  step, including sub-steps, at capture time.
- On the wire: step bars are `kind: marker`, `markerKind: Step` records for top-level steps only (the in-process
  rule, wiki `Step-Tracking.md:778`), and `OpenStep` is not written (section 2). A sub-step's call ingested from a
  projection reads its top-level step.
- `RequestResponseLogRoundTripTests` cannot see `OpenStep` (it reads public members; its lists at `:21-82` have no
  step member), so this loss is not on the round-trip gate's list of known gaps.

### 3.7 Other writers in the repo

- `plans/ATTACHMENT_MERGE_PLAN.harness/probe/kronikol-reporter.js:1-26`: start, attachment, end only.
- `plans/BACKGROUND_AS_WRITTEN_PLAN.harness/probes/review-9/ingest-case.js:11-21`: fixed records, no `level`.
- Unit-test fixtures under `tests/Kronikol.Tests/Ingestion/` write records by hand.
- No other example project writes ingest input (grep of `examples/` for `NdjsonInteractionWriter`, `tests.ndjson`,
  `TestRunRecord`).

### 3.8 Kronikol4J (origin/main bd47938)

- No ingest and no NDJSON: "no ingest of external captures and no out-of-process taps ... with no NDJSON writer and
  no ingest layer behind it" (`README.md:8-14`). `kronikol4j-cli` holds `Main.java` and `MergeCommand.java` only;
  no Java source mentions NDJSON.
- Nested steps exist in process: `StepCollector` keeps a per-test stack, "if a step is already active, this becomes
  a sub-step of it" (`kronikol4j-report/.../step/StepCollector.java:59-75`, `record` at `:269-275`). Per test, not
  per flow: concurrent steps in one test would nest under whichever is on top of the stack (*inferred*).
- `InteractionAttribution.java` (`kronikol4j-report/.../report/data/`): positional, "the nth step marker opens the
  nth step in document order, background steps first" (`:21-27`), with a loose text check (`:117-128`); only
  top-level steps are addressed, "a step delimiter is emitted for those alone" (`:96-115`). A sub-step's call reads
  its top-level step.
- `RequestResponseLog.java:20-56`: no step field on a call.

### 3.9 Planned ports

`plans/NODE_PORT_PLAN.md` §3.14 (`:431-462`) ports `StepCollector` with `AsyncLocalStorage` ("Map + stack + ALS",
`:434-438`) and lists Playwright native `test.step()` as a tier-1 step source (`:449`). That is an in-process
design (calls and steps in one process); it is not built. `plans/JAVA_PORT_PLAN.md` Appendix C (`:622`,
`:634-637`) asks the Java port to mirror the NDJSON contract, `level` included; not built either.

---

## 4. Playwright: what a reporter or fixture can know

### 4.1 Public API

- `TestStep` (playwright.dev/docs/api/class-teststep): `title`, `titlePath()` ("from the root step down to this
  step"), `parent` ("Parent step, if any"), `steps`, `startTime` (a `Date`), `duration` (ms), `category`,
  `location`, `error`, `attachments` (1.50), `annotations` (1.51), `params` and `subtitle` (1.63). Categories:
  `expect`, `fixture`, `hook`, `pw:api`, `test.step`, `test.attach`. **No id.** A producer must make its own path.
- `test.step(title, body, options)`: options `box` (1.39: "errors thrown from the step internals point to the step
  call site"), `location` (1.48), `timeout` (1.50), `params`/`subtitle` (1.63). Nesting is by calling `test.step`
  inside a body. A boxed step's children still appear in the reporter's tree (Playwright's own test "should step w/
  box": `expect | Expect "toBe"` indented under `test.step | boxed step`).
- `TestStepInfo` (the body's argument): `attach`, `skip` (1.51), `annotations` (1.58), `titlePath` (1.55). No id, no
  parent. Only the step's own body gets it.
- `TestInfo` (what a fixture has): no member returns the running step (checked against the full member list on
  playwright.dev/docs/api/class-testinfo).
- `Reporter`: "Test runner notifies the reporter about various events during test execution"; `onStepBegin` is
  "Called when a test step started in the worker process". The reporter observes steps; it is never told about the
  browser's network.

### 4.2 How Playwright itself parents steps: an async-context zone

- `test.step` (`packages/playwright/src/common/testType.ts`, `_step`): `testInfo._addStep({ category: 'test.step',
  ... })`, then `return await currentZone().with('stepZone', step).run(async () => ...)`.
- `_parentStep()` (`packages/playwright/src/worker/testInfo.ts`): `currentZone().data<TestStepInternal>('stepZone')
  ?? this._findLastPredefinedStep(this._steps)`. Hooks and fixtures use the predefined hierarchy instead.
- Zones are `AsyncLocalStorage`: installed 1.62.1, `playwright-core/lib/coreBundle.js`, `packages/utils/zones.ts`:
  `function currentZone() { return asyncLocalStorage.getStore() ?? emptyZone; }`, `asyncLocalStorage = new
  import_async_hooks.AsyncLocalStorage()`.
- Every Playwright API call the test makes becomes a `pw:api` step parented from that zone: installed
  `playwright/lib/index.js`, `csiListener.onApiCallBegin` reads `currentZone().data("stepZone")` and calls
  `testInfo2._addStep({ category: "pw:api", title: renderTitle(...), params: channel.params, ... })`, then sets
  `data.stepId = step.stepId` on the call.
- A test-made HTTP request through `APIRequestContext` is such a step: Playwright's test "should report api steps"
  (`tests/playwright-test/test-step.spec.ts`) expects `pw:api | GET ${server.HOST}/empty.html` for both
  `page.request.get` and `request.get`. Inside a `test.step` it would sit under that step.
- Browser-originated network requests are **not** steps: the test "reading network request / response should not be
  listed as step" shows only `Wait for event "request"`, `Wait for event "response"`, `Navigate ...`.

### 4.3 Could a fixture stamp the step at capture time?

| Call | Who sees it in Playwright | Step known? |
|---|---|---|
| Test-made API request (`request.get`, `page.request.*`) | the worker, as a `pw:api` step under the exact enclosing step | **Yes, inside Playwright** (zone). Public route: a producer's own `test.step` wrapper with its own `AsyncLocalStorage`, read by a wrapped request fixture that adds a header. The header reaches the first hop only (`otel.ts:4-5`). The reporter could also match the `pw:api` step to the tapped call by method, URL and time, post hoc. |
| Browser `fetch`/XHR, navigation subresources | `page.on('request')`, `page.route` in the worker; taps on the wire | **No.** Not steps. *Inferred*: listeners run outside the step's zone, because the in-process connection delivers server events with `setImmediate(() => clientConnection.dispatch(message))` (installed 1.62.1 `coreBundle.js:63586`, `createInProcessPlaywright`), scheduled from the browser transport, not from the step. A producer can only read a "current step" variable at that moment, which is a time window. Worth one probe if the plan leans on it. |
| Backend hops behind the app | taps, out of process | **No.** Headers are per context, set once (`fixtures.ts:172`); re-setting them per step is context-wide, racy for in-flight and timer-driven requests, and impossible under concurrent steps. |

Playwright's own tools relate network to actions by time: in the trace viewer, double-clicking an action "will
filter the network requests to only show the requests that were made during that action", and a timeline
selection does the same (playwright.dev/docs/trace-viewer).

---

## 5. OpenTelemetry: does a span tree already name a call's step?

- Ingest uses `--spans` for internal flow only (`IngestPipeline.cs:449`, `:698`). The join is by trace id and time:
  "A call takes the spans of the trace its `activityTraceId` names that started from 50 ms before its request to its
  response" (wiki `Ingesting-External-Captures.md:417-424`).
- The reader keeps parent ids (`OtlpTraceReader.cs:227`, `OtlpSpan.cs:63`, carried by `ToFlowSpan` at `:128`), and
  each call carries the span it was made under (`activitySpanId`). So the tree is there to walk.
- But no documented producer emits step spans:
  - Jest recipe: only the service's instrumentations (Fastify, GraphQL, undici; wiki `Ingesting-From-Jest.md:268-318`).
    The test itself is not traced, so a request span from `fastify.inject` has no test or step ancestor (*inferred*).
  - Sidekick: one root span per test (`otel.ts:42-96`); the browser's static `traceparent` names it, so service spans
    hang straight off the root.
  - Kronikol in process: `StepCollector` has no `ActivitySource`; `kronikol export` writes flat spans: "Exported traces
    are flat: no `parentSpanId` is emitted" (wiki `Exporting-to-OpenTelemetry.md:102`).
- It would work for an in-process producer that opens a span per step (`tracer.startActiveSpan` inside a step
  wrapper): calls made under it would have the step span among their ancestors. For browser calls the same limit as
  4.3 applies (one static `traceparent` per context).

---

## 6. Can steps overlap?

- **Playwright: yes, supported and tested.** "should nest steps based on zones" (`tests/playwright-test/
  test-step.spec.ts`) runs `await test.step('grand', async () => { await Promise.all([test.step('parent1', ...),
  test.step('parent2', ...)]) })` and expects `child1` with `Click locator('body')` under `parent1`, and `child2`
  with `Expect "toBeVisible"` under `parent2`. The tree is exact; the time windows of `parent1` and `parent2`
  overlap, so a call in the overlap is ambiguous by time. The docs' examples are all sequential.
- Steps from `expect.poll`/`toPass` and hooks add more nesting. Browser requests are concurrent with each other
  regardless of steps.
- `level` plus time order cannot rebuild such a tree: with `parent2` starting before `child1`, a level-based rebuild
  hangs `child1` under `parent2` (*inferred*; today's flattening hides it). The reporter has `TestStep.parent` but
  the format has nowhere to write it.
- The sidekick reporter's `ui` windows are made non-overlapping (`kronikol-reporter.ts:175-180`), which hides
  overlap between actions.
- Jest: tests in a file run one at a time unless `test.concurrent`; the recipe's steps are sequential.
- Cucumber-JS: a scenario's steps are strictly sequential (section 3.5); parallelism is between scenarios.
- In process, Kronikol already has a rule for a call that is not in a step's flow: "the deepest step when one chain
  is open, and the nearest step they share when several run at once ... With several running and nothing shared it
  reads no step ... With nothing open it stays with the last top-level step" (`StepCollector.cs:633-665`,
  `OrdinalOfOpenStep`). That is the natural rule for a time-window attribution in ingest, given the tree.
- Clocks: the run window advice is "Take the windows from the clock the taps use" (wiki
  `Ingesting-External-Captures.md:625-627`); the Jest recipe measured agreement "to within a millisecond"
  (`Ingesting-From-Jest.md:463-465`). Playwright step times are `Date`s (ms), taps write ticks, so boundary calls and
  parent/first-child ties sit at millisecond resolution.

---

## 7. Strongest evidence

**For "a producer can name the step on the call":**

1. Playwright parents every API call it makes under the exact `test.step` through an `AsyncLocalStorage` zone,
   correct under `Promise.all` (installed 1.62.1 `index.js` `onApiCallBegin` → `_addStep` → `_parentStep()`;
   test "should nest steps based on zones"). For test-made `APIRequestContext` requests the step is known at call
   time, though only through internals; a producer needs its own wrapper to read it.
2. In-process harnesses already carry the test id to every capture point through a global and an
   `AsyncLocalStorage` scope (Jest `capture.js:15-18`, `:43`); a step rides the same channel.
3. Kronikol's own store knows each call's step (`RequestResponseLogger.cs:90-92`).

**Against (the decisive part for most ingested calls):**

1. In the documented browser lane, calls are captured out of process by taps that receive only static, per-context
   headers and one root `traceparent` (`fixtures.ts:172`, `kronikol.ts:47-64`, `HttpHeaders.cs:8-12`). Browser
   requests are not Playwright steps, and Playwright's own trace viewer relates them to actions by time.
2. The one producer that knows the step tree, the reporter, runs post hoc at `onTestEnd` and never sees a backend
   call (`kronikol-reporter.ts:14-15`).
3. The wire has no step field, and the in-process step id is pinned off the ingest feed
   (`StepIdentityIsNeverWrittenTests.cs:70-75`).
4. Kronikol4J produces no ingest input at all.

So: time windows are the only mechanism every producer can feed, and they need the tree, which `level` cannot
carry under concurrency. An optional explicit step reference on a call is something in-process producers (Jest
harness, cucumber-js with an in-process capture, a store projection) could fill; taps cannot.

---

## 8. Doc and code contradictions found

1. `Step-Tracking.md:778` (wiki): "Delimiters are only injected for top-level steps; nested sub-steps do not produce
   additional delimiters. A call made in a sub-step still reads that sub-step's `stepPath`." It sits right under the
   list that includes "Ingested captures (v3.0.44+)" (`:776`). For ingest it is false: `Step-Tracking.md:399` and
   `Ingesting-External-Captures.md:113` say an ingested call reads its top-level step.
2. `Ingesting-External-Captures.md:837`: "The same schema is the contract for the Java (`Kronikol4J`) and Node
   (`@kronikol/*`) ports". Kronikol4J has no NDJSON writer and no ingest (`README.md:8-14` on origin/main), and the
   Node port is unbuilt.
3. `Integration-Playwright.md:97`: `test.step` → `level` = nesting depth, drawn as a sub-step. Depth beyond 1 is
   flattened under the top-level step (`FeatureSynthesizer.cs:438-452`); the wiki never says so. Only the code doc
   (`TestRunRecord.cs:85`, "sub-step of the preceding top-level step") implies it.
4. `Integration-Playwright.md:102` calls the reference reporter "~150 lines"; the local snapshot is 465 + 461 lines.
5. The reference reporter's type comment (`kronikol.ts:150-156`) says ingest ignores `testrun`; ingest reads it for
   the run window (`TestRunRecord.cs:215-221`).
6. `Integration-Playwright.md:100` says hook and fixture steps are skipped; the reporter readmits Background steps
   that run inside `beforeEach` (`kronikol-reporter.ts:109-122`). A nuance, not an error.

---

## 9. Sources (external)

- playwright.dev/docs/api/class-teststep, class-test#test-step, class-teststepinfo, class-testinfo, class-reporter,
  trace-viewer
- github.com/microsoft/playwright (main): `packages/playwright/src/common/testType.ts`,
  `packages/playwright/src/worker/testInfo.ts`, `tests/playwright-test/test-step.spec.ts`
- Installed 1.62.1: `C:/Code/sidekick-wt-routeload/tests/node_modules/playwright/lib/{index.js,common/index.js,
  worker/workerProcessEntry.js}`, `.../playwright-core/lib/coreBundle.js` (zones; `createInProcessPlaywright`)
- github.com/cucumber/cucumber-js (main): `docs/support_files/hooks.md`, `docs/support_files/api_reference.md`,
  `docs/parallel.md`, `src/runtime/test_case_runner.ts`
- github.com/bencompton/jest-cucumber (README); wix-incubator.github.io/jest-allure2-reporter/docs/api/steps/;
  allurereport.org/docs/jest-reference/
