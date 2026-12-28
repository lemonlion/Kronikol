# Probe M: a real Playwright run through the reference reporter (notes)

Run 2026-11-07 on the owner's Windows machine. The findings are in `RESULT.md`. This file says what was run, what was
adapted and how to run it again.

## What ran

- `@playwright/test` 1.62.1, read-only from `C:/Code/sidekick-wt-routeload/tests/node_modules` (`NODE_PATH`, CLI run from
  there as `node .../@playwright/test/cli.js test -c <pw-probe>/playwright.config.ts`). Node v25.9.0. No browser: the
  tests use the `request` fixture alone. Playwright's own tree shows the only fixtures that ran were `offlineRoutes`
  and `request` (`run*/pw-tree.jsonl`), and nothing sets `channel` or `executablePath`.
- The reference reporter and the modules it imports, copied **verbatim** (sha256 equal to the originals) into
  `<pw-probe>/tests/`. They are not copied into this harness, as they are another repository's code:

  | File | sha256 |
  |---|---|
  | `kronikol-reporter.ts` | `be80f5dcf42ee2203e0808e1fd48e878a72e60da7c5a2a0e1bd0857ab8ebe4b1` |
  | `kronikol.ts` | `01d2ba76f3545958d75138a2c1fb1bbf5347f3edd1a572d1e766343f4680233f` |
  | `bdd-data.ts` | `8520e6db7345e071233a7ec20913dcb49fe5886dd049cd7d25475441a8dd41ef` |
  | `config.ts` | `6e0f803538ac0fe95b94412590afc6518e11074b7d549f465f47ebd971e2afb3` |
  | `otel.ts` | `465df1e633100a491f86140891f5c8622c2385f304860cbce3cebae913cc95a9` |
  | `fixtures.ts` (original, adapted below) | `06c482c8aab65b1178207699efa54b7b3040cdd0f100f50993278c77d8a68c08` |

- Kronikol.Tool 5.31.2 (the published tool, `scratchpad/ingest-probe/tool-5.31.2/kronikol.exe`), through
  `../run_cases.py` unchanged, with `KRONIKOL_HISTORY=off` and its working directory in `<pw-probe>/ingest/work`.
- The R1 model, `../../spec/r1d_rule.py` unchanged, imported by `tools/model_m.py` and `tools/extra_m.py` with bytecode
  writing off (`python -I -B`), so nothing was written under `spec/`.

`<pw-probe>` is `<scratch>/pw-probe`.

## Adaptations

1. **`fixtures.ts`** (adapted copy in `<pw-probe>/tests/fixtures.ts`, sha256 `a7071730...35ce8cc7`). Kept as written:
   `describeTest`, the identity minting, the `kronikol-test-id` attachment, the fixture's own `start` and `end`
   records, `exportTestRootSpan`, the annotations, and the `request` fixture override (tracking headers, `playwright`
   as the caller). Removed, because no browser runs: the auto fixture's `{ context, page }` dependency and with it
   `page.on(...)`, `applyOfflineRoutes(context)` and `context.setExtraHTTPHeaders(...)`; the `screenshots`, `plainPage` and
   `anonymousPage` fixtures; `captureScreenshot`. `test` extends `@playwright/test`'s `test` instead of playwright-bdd's
   (no features here). The auto fixture keeps its name `offlineRoutes`, so the `request` override is unchanged.
2. **Config: no code change.** `config.ts` reads `run-sidekick-intelligence-locally-config.json` from its parent folder
   and `.logs/seed-plan.json`, and throws without them, so `src/` holds both with made-up values:
   `observability.enabled` true, `uiActions` `{ enabled: true, labelStyle: "trimmed", assertions: true,
   stepDelimiters: true }`, screenshots off, `otlpHttpPort` and `ports.web` 47240 (the tap). `BASE_URL` is set to
   `http://127.0.0.1:47240/` in the environment.
3. **Output location: no code change.** `kronikol.ts` writes `path.resolve(__dirname, '..', '.logs', 'taps', ...)`, which
   is `<pw-probe>/.logs/taps/` once the modules sit in `<pw-probe>/tests/`. The reporter truncates `ui.ndjson` at
   `onBegin` but only appends to `tests.jsonl`, so `run-probe.js` deletes `.logs/taps` before each run.
4. **`playwright.config.ts`** (`src/`) is the probe's own. It follows the reference where the tests file depends on it:
   one worker, no retries, not fully parallel, `forbidOnly`, the reporter registered by path, and `use` with
   `trace: 'retain-on-failure'`, `screenshot: 'only-on-failure'`, `video: 'retain-on-failure'`. Left out:
   playwright-bdd, `globalSetup`, the html, json and cucumber reporters, the Desktop Chrome project, `storageState`,
   locale. Added: `dump-reporter.ts`, and `outputDir` per run, so the attachment paths a run's tests file names
   (`error-context.md`, `trace.zip` of test f) stay valid after the next run.
5. **The tap** is `run-probe.js`'s HTTP server on 127.0.0.1:47240 (loopback only), in a different process from
   Playwright's runner and worker. Per call it appends a `Request` line when the request head arrives and a `Response`
   line just before the answer is written, with the fields ProxyTap writes: `testId` from
   `test-tracking-current-test-id`, `testName`, `callerName` from `test-tracking-caller-name`, `traceId` from
   `test-tracking-trace-id`, a fresh `requestResponseId`, `serviceName` `probe-api`, `statusCode` `"200"`, ISO
   timestamps with milliseconds from `Date`, the same clock Playwright stamps steps with. It answers after a delay:
   3 ms in run1 and run2, 0 ms (next timer tick) in run3-fast. The fixture's OTLP root-span POSTs land on the same port
   and are counted in `otlp-posts.ndjson`, never written as calls.
6. **The ground truth** is `dump-reporter.ts`: Playwright's whole step tree per test (every category, nesting kept), as
   `pw-tree.jsonl`. `tools/make_case.py` computes each call's true address from it (the nearest enclosing `test.step`
   of the call's `pw:api` step, hooks and fixtures left out, rows numbered as a correct report numbers them) and checks
   it against the path the call's URL declares (`/t/<test>/<path>/<label>`): 0 differences in all three runs
   (`run*/expected-check.txt`).

## Folders

- `src/`: the probe's own sources (`tests/probe.spec.ts`, `playwright.config.ts`, `dump-reporter.ts`, `run-probe.js`, the
  made-up config and seed plan).
- `tools/`: `make_case.py` (a run into a case folder and `expected.json`), `analyze_m.py` (records in file order, the
  three trees, overlaps, call timing: `analysis.txt`), `model_m.py` (the model, `model-r1d.txt` and `compare.txt`),
  `extra_m.py` (boundary margins and the file-order variant: `extra.txt`), `summarize_m.py` (`summary.txt`).
- `run1/`, `run2/` (tap delay 3 ms) and `run3-fast/` (0 ms): each a case folder in the shape `run_cases.py` and
  `r1d_rule.load_any` read (`tests.ndjson`, `interactions.ndjson`, `expected.json`), with `pw-tree.jsonl`, `ui.ndjson`,
  `playwright-output.txt`, and `default/` from `run_cases.py`. `tests.ndjson` and `interactions.ndjson` are the
  reporter's and the tap's files byte for byte; `tests.ndjson` names the failing test's attachments by absolute
  scratch path.
- `summary.txt`: every call across the three runs, and the counts.

## To run it again

```bash
P=<pw-probe>; H=C:/Code/Kronikol-240/plans/INGEST_STEP_TREE_PLAN.harness/probes; M=$H/M-playwright
# <pw-probe> needs: the five reference modules copied verbatim into tests/, the adapted fixtures.ts, and src/'s files.
cd $P && node run-probe.js run1 3 && node run-probe.js run2 3 && node run-probe.js run3-fast 0
for r in run1 run2 run3-fast; do python -I -B $M/tools/make_case.py $P/runs/$r $M/$r; done
cd $P/ingest && KRONIKOL_HISTORY=off python -I $H/run_cases.py <kronikol 5.31.2> $P/ingest $M/run1 $M/run2 $M/run3-fast
python -I -B $M/tools/model_m.py $M/run1 $M/run2 $M/run3-fast
python -I -B $M/tools/analyze_m.py $M/run1 $M/run2 $M/run3-fast
python -I -B $M/tools/extra_m.py $M/run1 $M/run2 $M/run3-fast
python -I -B $M/tools/summarize_m.py $M run1 run2 run3-fast
```

A new run mints new test ids and new times, so its answers can differ where a call lands within a millisecond of a
boundary (`RESULT.md`, finding 4).

## Traps in reading `default/observed.txt`

`run_cases.py` was used unchanged. Three of its readings are wrong for this input, and `compare.txt` does not use them:

- Ingest prints a banner on every `query steps` ("! 8 test(s) had more than one start ..."), and `step_tree` reads it as
  a row with path `8`. So every scenario says "tree paths DIFFER". Compare the rows in `sN-steps.txt` instead.
- An expected `-` against `stepPath=null` prints `DIFFERS`, though both mean no step (`r1d_rule.observed` reads null as
  `-`, which is what `compare.txt` uses).
- The phase column reads `?` for every call; phases were not part of this probe.

## Housekeeping

- The repository's `.gitignore` ignores `*.log`, so the three `run*/default/ingest.log` files need `git add -f`, like the
  other probes' (harness README).
- Nothing was written outside `<pw-probe>` and this folder: `find C:/Code/sidekick-wt-routeload -newer <start marker>`
  lists nothing, `spec/` has no `__pycache__`, and no git command was run. The tool's reports are under
  `<pw-probe>/ingest/out/5.31.2/`; no `TestRunReport.*` file was opened.
- The worktree's `src/` holds an R1 implementation in progress (`src/Kronikol/Ingestion/IngestStepTree.cs`, and `#240`
  comments in `IngestPipeline.cs` and `FeatureSynthesizer.cs`). It was read, not built or run. Every answer here is
  published 5.31.2 or the model.
