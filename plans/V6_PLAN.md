# V6 Plan: Mermaid CI Summaries, No Server-Side Rendering

**Renamed 2026-10-18** from `V5_PLAN.md`, when the owner made 5.0.0 the report data file and Option C and moved the
rest of the old v5 to v6 (`ROADMAP.md` D39). [`V5_PLAN.md`](V5_PLAN.md) is now the index of 5.0.0. Below, "v5" and
"5.0.0" have been changed to v6 and 6.0.0, except in these two notes and in the spike branch name
`v4-mermaid-spike`, which is a real branch.

**Renamed 2026-09-29** from `V4_PLAN.md`, when the owner split the old v4 (`ROADMAP.md` D30). Changes 1 and 2 below
became v5 then, with the rest of the old 4.0.0 scope in `ROADMAP.md` stages 11 and 12. Changes 3 and 4 (Phase 4) and
open question 7 (the monospace control, dropped) moved to the new [`V4_PLAN.md`](V4_PLAN.md), which is about the
size of `TestRunReport.json`. At that rename "v4" was changed to v5 throughout, except in the spike branch name.

Version 6.0.0. Two coordinated changes, both breaking (the plan had four):

1. **CI summaries switch to Mermaid** (autonumber sequence diagram + numbered payload legend) — no more plantuml.com image URLs.
2. **All server-side rendering is removed**: `PlantUmlRendering.Server`, `PlantUmlRendering.Local`, the `Kronikol.PlantUml.Ikvm` package, and every option that exists only for them. Surviving renderers: `BrowserJs` (default) and `NodeJs`.
3. ~~Headers hidden by default~~: moved to `V4_PLAN.md`.
4. ~~YAML notes by default~~: moved to `V4_PLAN.md`.

Also for 6.0.0, as a default moving is a major: **`kronikol ingest` stops guessing a Background**, so a stream with keyworded steps gets one only by saying `background: true` (`BACKGROUND_AS_WRITTEN_PLAN.md` section 5.8, its R3 and Q2). Each scenario already keeps its own steps, and removing the call fails one of 591 ingest facts, the one that section names. `[Obsolete]` on `BackgroundStepsDetector`, if it is to go, belongs here too (its Q5).

Investigated 2026-08-30. All file:line references verified against the working tree at that date.

---

## Why (recorded for the changelog / migration guide)

- The CI summary is the **only** remaining consumer of server-side rendering: it emits
  `![diagram](https://plantuml.com/plantuml/svg/{encoded})` ([CiSummaryGenerator.cs:183](src/Kronikol/Reports/CiSummaryGenerator.cs)) regardless of `PlantUmlRendering`. GitHub markdown cannot display locally-rendered images (no data URIs, no inline SVG, no auth-gated artifact URLs — Camo only proxies anonymous http(s)), so the fix is to stop needing an image: GitHub renders ```` ```mermaid ```` fences natively in step summaries.
- Removing the plantuml.com URLs also closes a quiet data leak: today every summary encodes captured request/response content into URLs fetched by plantuml.com and cached by GitHub Camo.
- IKVM exists only to power `PlantUmlRendering.Local`. Its PNG capability has no JS replacement (the TeaVM `@plantuml/core` build is SVG-only — the old CheerpJ `plantuml-core` had `convertPng` but is discontinued; the "PNG" strings in the TeaVM bundle are vestigial `FileFormat` enum constants with no raster pipeline). v6 accepts SVG-only; canvas/`resvg-js` rasterisation is the documented escape hatch if PNG demand ever returns.

---

## Phase 0 — Spikes (before any code)

**0a. Prove Mermaid in a real step summary — RUN, awaiting eyeball (2026-08-31).** Sample summary at `tools/mermaid-spike/sample-summary.md` (6 labelled probes: fence rendering with `autonumber`/`rect`/`loop`/`Note over`; numbered `<details>`+```` ```json ```` legend with one `open`; bare & four-backtick fences; `autonumber 15` continuation; label edge characters; ~120-arrow size probe), emitted by `.github/workflows/mermaid-spike.yml` on branch `v4-mermaid-spike`. Run: https://github.com/lemonlion/Kronikol/actions/runs/33308470844 — **eyeball each probe on the run page** (summaries aren't fetchable via API). Gotcha found: `workflow_dispatch` needs the workflow on the default branch, hence the branch-scoped push trigger. Local pre-validation via `@mermaid-js/mermaid-cli` (latest mermaid, Edge): all 4 diagram blocks parse and render; `autonumber 15` numbers arrows 15/16; the 120-arrow diagram renders completely (~3.4 KB source, far under mermaid's 50 000-char default `maxTextSize`); quotes in participant display names render *literally* (emitter must not emit surrounding quotes); `&`/unicode fine. GitHub pins its own mermaid version, so the run page remains the authoritative check. Delete the spike branch + workflow after Phase 1 lands.

**0b. Component-diagram C4 decision — RESOLVED (2026-08-30): drop C4 in v6.** Spiked against the production pipeline (cached `v1.2026.6-patched` engine via `plantuml-render.js`): `!include <C4/C4_Component>` hangs to the script's 20 s timeout with no SVG, while the plain component syntax renders fine — the TeaVM engine bundles no stdlib, confirming the existing comment at ComponentDiagramReportGenerator.cs:43 on the current build. C4 was only reachable via Server/Local (the modes being deleted; [ComponentDiagramReportTests.cs:277](tests/Kronikol.Tests/ComponentDiagram/ComponentDiagramReportTests.cs) is the sole C4 test and asserts a server URL), and BrowserJs/NodeJs already use plain component syntax, so no surviving mode loses anything. Actions: delete `useC4` plumbing + the C4 branch of `ComponentDiagramGenerator.GeneratePlantUml`, delete the :277 test, list "C4-flavoured component diagrams removed" as a breaking change.

---

## Phase 1 — Mermaid emitter (new code, TDD)

### Architecture

There is **no intermediate diagram model** to reuse: `PlantUmlCreator.CreatePlantUml` ([PlantUmlCreator.cs:111](src/Kronikol/PlantUml/PlantUmlCreator.cs)) is a monolithic `StringBuilder` emitter switching on `trace.Type`. The Mermaid emitter is therefore a **parallel emitter from `RequestResponseLog[]`** — new class, suggested `src/Kronikol/PlantUml/MermaidCiSequenceCreator.cs` (internal; CI-summary-only, not a general `DiagramFormat`).

Do NOT translate emitted PlantUML. Two reasons pinned by investigation:
- Note content at PlantUML-emit time is already PlantUML-flavoured (creole escaping, `<color:gray>` header lines, `WrapUnbreakableRuns` hard breaks). For clean fences, call the structured formatters directly: `TryFormatAsJson` (:869), `TryFormatTruncatedJson` (:896), `GraphQlBodyFormatter.TryFormat`, `JsonFocusFormatter` — and skip `EscapeCreoleMarkup` / `WrapUnbreakableRuns` / `BatchGray`.
- User-injected raw PlantUML (`RequestResponseLog.PlantUml`, spliced verbatim at :199/:226 — step bars from `StepCollector.cs:81`, assertion bars from `Track.cs:447`, tabular bands, test delimiters, `InsertPlantUml`) cannot be translated. Re-render from the structured fields, keyed by `DiagramMarkerKind` ([RequestResponseLog.cs:129](src/Kronikol/Tracking/RequestResponseLog.cs)). Truly opaque user PlantUML (no marker kind) is dropped from the mermaid diagram (documented limitation; the HTML report keeps it).

Reusable as-is: `SequenceCollapser.Apply` (collapse runs + `MaxArrowsPerDiagram` cap), `DependencyPalette` (participant categorisation), the pre/mid/post formatting processors.

### Output contract

Per test, the emitter returns:

```
MermaidCiDiagram(
    string MermaidSource,                  // sequenceDiagram + autonumber + participants + arrows + notes
    IReadOnlyList<MermaidPayload> Payloads // (int Number, string From, string To, string Label, string? Body, bool IsJson)
)
```

`DiagramAsCode` has no payload field — return this new type from a sibling of `GetCiSummaryDiagrams` rather than widening `DiagramAsCode`.

**Numbering invariant (the critical correctness detail):** Mermaid `autonumber` numbers *every arrow line* in source order. The legend must be numbered by counting the emitter's own emitted arrow lines — never by reusing PlantUML's `_stepNumber` or trace indices. Markers become `Note`/`rect` lines (not arrows) so they consume no number, same as PlantUML today (markers `continue` before the increment at :363). A unit test must pin: for a fixture with markers + collapsed loops interleaved, legend numbers == rendered autonumber for first/middle/last arrows.

### Statement mapping (complete inventory from the CI path)

| PlantUML (CI path emits) | Mermaid |
|---|---|
| `!theme`, `!pragma teoz`, `skinparam wrapWidth`, `<style>` blocks | omit (no equivalent needed) |
| `autonumber N` (reseeded per part) | `autonumber` (per-part reseed: `autonumber N` is supported) |
| `entity/database/collections/queue/control/actor/participant "X" as x` (shape from `DependencyPalette.GetSequenceShape`) | **1:1 via mermaid typed participants**: `actor` for User; `participant x@{ "type": "entity" \| "database" \| "collections" \| "queue" \| "control", "alias": "X" }` for HttpApi/Database/Cache/MessageQueue/AI; plain `participant` for Unknown. Verified rendering on latest mermaid (PROBE 7, spike run 33309938739 — stickman + distinct symbols); **if GitHub's pinned mermaid rejects the `@{}` syntax the whole block errors, so gate on the PROBE 7 eyeball**: fallback = plain participants. Display names must be emitted *unquoted* (quotes render literally) |
| participant colour suffix (`#E74C3C`, off by default) | omit (mermaid participant colour needs init-directive theming; not worth it) |
| Request arrow `a -[#438DD5]> b: POST: /x` | `a->>b: POST /x` (colours dropped; GitHub theme provides contrast) |
| Response arrow `b -[#438DD5]-> a: Created` | `b-->>a: 201 Created` — prefer status-code+text if available; `(Redirect)` suffix kept |
| User action `user -[#7D3C98]> web: Click "…"` | `user->>web: Click "…"` |
| Internal-flow link-wrapped label `[[#iflow-… GET: /x]]` | plain label (links don't work in summary SVG) |
| `note left/right` + body (payload) | **no note emitted** — payload goes to the legend, keyed by arrow number |
| Step bar `hnote across <<stepDelimiter>> #black:...` | `Note over <firstParticipant>,<lastParticipant>: <step text>` |
| Assertion bar `hnote across <<assertionNote>> #ccffcc / ✓ …` | `Note over <first>,<last>: ✓ …` (✅/❌ prefix by pass/fail colour) |
| Tabular row band / test delimiter hnotes | `Note over` first,last with the row/test text |
| Setup `partition #F6F6F6 Setup` … `end` | `rect rgb(246,246,246)` … `end` |
| Collapsed run `loop ×5 · 12–48 ms` … `end` | `loop x5 - 12-48 ms` … `end` (mermaid has native `loop`) |
| Arrow-cap `...+7 more calls omitted...` | `Note over <first>,<last>: +7 more calls omitted` |
| Render-error placeholder diagram | single-participant diagram + `Note over` with the ⚠ message |
| Assertion source-location comment `'__^*__:…` | omit |

**Escaping rules for mermaid text** (unit-test each): strip/replace `;` and `#` in labels (`#` starts an entity, `#59;` emits `;` if ever needed); no raw newlines in a message (use `<br/>` only if a label must wrap — normally labels are one line); participant aliases restricted to `[A-Za-z0-9_]` (generate `p1…pN`, display names carry the real text); display names containing mermaid-reserved tokens get quoted-safe handling. `EscapeHtml` (exists in CiSummaryGenerator) still applies to anything landing inside `<summary>`.

### Payloads (legend content)

- Source: the same content that becomes `noteContent` today, but formatted via the JSON/GraphQL formatters directly — **no creole escaping, no wrap-runs, no header lines** (headers excluded from CI summaries entirely; matches both today's truncated CI variant and the headers-hidden default of 4.0.0).
- Fence language: ```` ```json ```` when `TryFormatAsJson` succeeded, bare fence otherwise. If a body contains ```` ``` ````, use a four-backtick fence.
- Truncation: cap each payload at `truncateNotesAfterLines` real lines (default stays 10 via the existing parameter; now they're *JSON* lines, not wrapped display lines — an improvement worth a changelog sentence) with a `… (+N more lines — see full report)` trailer.
- **The truncated/full dual-pass dies.** It existed because notes lived inside the rendered image. v6: one pass, one diagram, one legend. `GetCiSummaryDiagrams`'s two-pass shape, the `wasTruncated` content-comparison heuristic (:170-171), and the `Truncated/Full Sequence Diagram` details structure all go.
- Size guard: `GITHUB_STEP_SUMMARY` caps at 1 MiB. Track emitted bytes; when the budget (say 768 KiB) is exhausted, stop emitting payload bodies (keep the numbered summaries with a "budget exceeded — see full report" line) and finally stop emitting scenarios (existing `*N more not shown*` line).

### Splitting

- URL-length splitting (`maxEncodedDiagramLength`, `EncodedDiagramExceedsMaxLength`) is irrelevant to fenced mermaid — not carried over. `PlantUmlTextEncoder` itself **stays** (the HTML report path still uses encoded length as its splitting heuristic at PlantUmlCreator.cs:1294).
- Keep a simple per-part **arrow cap** for GitHub's mermaid renderer limits, threshold from spike 0a (expect ~100+ arrows fine; pick conservatively). Parts continue `autonumber <next>` and the legend runs continuously across parts.

### Tests (red first, per TDD)

New `tests/Kronikol.Tests/PlantUml/MermaidCiSequenceCreatorTests.cs`: participant mapping per category; request/response/user-action arrows; status titleising + redirect suffix; marker mapping (step/assertion/tabular/delimiter → Note over); setup rect; collapsed loop; arrow-cap note; numbering invariant with interleaved markers; escaping (`;`, `#`, newline, backticks-in-payload → 4-fence); JSON vs non-JSON fence choice; per-payload truncation; part splitting + autonumber reseed; render-error placeholder; opaque user PlantUML dropped.

---

## Phase 2 — CiSummaryGenerator rewrite

### Shape of the new markdown

Unchanged: `# Diagrammed Test Run Summary`, the metric table, failed-scenario `<details>` with `**Error:**` + stack trace, `## ❌ Failed Scenarios (N)` / `## Sequence Diagrams` split, `MaxCiSummaryDiagrams` cap, `*N more not shown*` lines.

Replaced (`AppendDiagramImages`, :159-255): per scenario →

````
```mermaid
sequenceDiagram
    autonumber
    ...
```

<details><summary><strong>3</strong> Orders → Inventory · POST /inventory/reservations</summary>

```json
{ ... }
```

</details>
...
````

For a **failed** scenario, emit the payload `<details>` nearest the failure `<details open>` (heuristic: the last arrows before the failure, or all when ≤4) — restores the "failure at a glance" value the old `<details open>` truncated image had.

Dropped: `![diagram]` images, `PlantUmlTextEncoder.Encode` calls, `plantUmlServerBaseUrl` parameter, the dead `diagramFormat` + `localDiagramRenderer` parameters (never read — confirmed), `DeactivateUrls` + `UrlProtocolRegex` + the `partial` keyword + `System.Text.RegularExpressions`/`Kronikol.PlantUml` usings, the ```` ```plantuml ```` source fences (mermaid fence is the source; full fidelity lives in the HTML report artifact). Kept: `EscapeHtml` (summaries), `EscapeMarkdown` (error line), `FormatDuration`.

### Azure DevOps

Verified 2026-08-30: Azure DevOps **does** support Mermaid, but per surface, and the pipeline summary tab is the one surface with no evidence of support:

- **Wiki**: long-standing support; both `::: mermaid` containers and standard ```` ```mermaid ```` fences render (current markdown-guidance doc). Sequence diagrams supported, with "limited syntax support" caveats (most HTML tags unsupported, etc.).
- **Repo markdown file previews** (README/ADRs): native Mermaid since the December 2025 release (previously wiki-only / third-party extensions).
- **Pipeline run summary tab** (`##vso[task.uploadsummary]`): Microsoft's logging-commands doc says this tab's markdown rendering "is different from wiki rendering" and documents only a limited subset; no documentation or community report shows Mermaid rendering there.

**Design consequence — no environment seam needed.** Emit standard ```` ```mermaid ```` fences unconditionally: GitHub renders them; Azure wiki/file surfaces render them; on the Azure summary tab they degrade gracefully to a plain code block (readable source, not breakage), and they light up automatically if Microsoft extends Mermaid to that surface — the December 2025 expansion suggests the direction of travel. This is simpler than the environment-branching alternative (today Detect() runs *after* generation anyway — ReportGenerator.cs:305 vs :312 — and the identical markdown already goes to both targets, HTML `<details>` included). If Azure summary fidelity ever matters, the fix is a rendering check on a real org first (Azure's Mermaid syntax subset — e.g. `autonumber` — should be verified where it *does* render before assuming parity with GitHub).

### Wiki screenshot blocker

`WikiGifTests.Feature09_CI_Summary_Screenshot` ([WikiGifTests.cs:1103-1165](tests/Kronikol.Tests.EndToEnd/WikiGifTests.cs)) renders the summary via `marked.min.js` and scrolls to the first `<img>`. Fix when regenerating assets: add `mermaid.min.js` from jsDelivr to the preview page (it already loads marked from jsDelivr), run `mermaid.run()` over rendered `code.language-mermaid` blocks, scroll target → the first `.mermaid svg` / rendered diagram. Regenerate `whats-new-ci-summary.png`.

### Test changes

- Rewrite the URL-coupled facts in `CiSummaryGeneratorTests` (:40, :60, :107, :137, :156, :231 — assert mermaid fence content / legend entries instead of `Encoded(...)`); delete :289/:301 (`DeactivateUrls`); rewrite the fence-structure facts (:311-:382) for the new single-pass shape; keep the format-agnostic facts (:29-:278) as-is.
- `CiSummaryWriterTests`, `ReportGeneratorCiSummaryTests`, `ReportGeneratorCiArtifactTests`, `ReportsFolderPathTests:59` — unaffected (verified format-agnostic).
- New facts: failed-scenario payload `<details open>`; 1 MiB budget guard.
- **Close a discovered coverage gap:** `GetCiSummaryDiagrams` has exactly one caller (ReportGenerator.cs:304) and no direct tests — every existing test hand-builds `DiagramAsCode` arrays for `GenerateMarkdown`, so nothing pins `truncateNotesAfterLines: 10`, `excludeAllHeaders: true`, or the encoded-length budget at the fetcher layer. The replacement fetcher method (the Mermaid sibling) gets direct unit coverage for payload production, truncation default, and header exclusion — a regression there today would land silently.
- CiPreview example projects unchanged (they only set `WriteCiSummary = true`); push and eyeball via `ci-summary-preview.yml` — this is the real acceptance test.

---

## Phase 3 — Remove Server + Local/IKVM

### Enum & options (public API breaks)

- `PlantUmlRendering`: delete `Server` (ordinal 0!) and `Local` → `BrowserJs` becomes ordinal 0, so `default(PlantUmlRendering)` lands on the v6 default. Current defaults are already `BrowserJs` everywhere (DiagramsFetcherOptions.cs:28, ReportConfigurationOptions.cs:86, IngestPipeline.cs:283, IngestCommand.cs:23, ReportGenerator.cs:415) — no default changes needed.
- Delete options: `PlantUmlServerBaseUrl`, `LocalDiagramRenderer`, `LocalDiagramImageDirectory`, **`PlantUmlImageFormat` (entire enum + both options)**. Verified: Png/Base64Png are unreachable without Server/Local; NodeJs and BrowserJs ignore the option entirely; the sole internal use (component diagram base64-vs-file choice, ComponentDiagramReportGenerator.cs:31-33/76-95) becomes a bool or hard-coded file output. `NodeJsPlantUmlRenderer.Render`'s format parameter → drop or reduce to a bool base64 flag.
- Keep `InlineSvgRendering` (NodeJs-only semantic; the `InternalFlowTracking` force-set at ReportGenerator.cs:135-142 simplifies to NodeJs-only).

### Code deletions/edits

- `DefaultDiagramsFetcher`: delete `GetServerRenderedDiagrams` (:181), `GetServerRenderedInlineSvgDiagrams` (:201, the file's only HttpClient), `GetLocallyRenderedDiagrams` (:217), `RenderLocally` (:291), `RenderLocallyAsInlineSvg` (:418). Switch (:39-45): `BrowserJs` / `NodeJs` arms + default→BrowserJs. `maxEncodedDiagramLength` ternary (:235) → unconditional 8000.
- `ComponentDiagramReportGenerator`: delete the server-URL branch (:97-103) + `plantUmlServerBaseUrl` param; `useJsEngine` → `!useBrowserJs`; apply the Phase-0b C4 decision.
- `PlantUmlCreator`: delete the dead `ImageTags` machinery (`GetPlantUmlImageTag` :1339, record member :1350, `plantUmlServerRendererUrl` :34 — produced but consumed only by tests).
- CLI: `--render` accepts `browserjs|nodejs` only (IngestCommand.cs:68-73, :391-400, help :405/:416). Removing `local` fixes a latent bug (`--render local` currently throws — CLI never sets the delegate). Env hook `KRONIKOL_PLANTUML_SERVER_BASE_URL` (Example.Api.Tests.Component.Shared/IntegrationTestConfiguration.cs:38-42) dies.
- Stale user-facing strings: plantuml-browser-render-script.js:110 & :1012 ("Use PlantUmlRendering.Server or .Local for large diagrams" → rewrite advice, keep the first sentence — DiagramContextMenuTests:973 and BrowserRenderWorkerTests:329 pin it); DefaultDiagramsFetcher.cs:185/:221 IKVM install hints (methods die anyway); internal-flow-popup-script.js:124 comment; ReportConfigurationOptions.cs:76; PlantUmlRendering.cs:8; PlantUmlCreator.cs:399/:638 comments.

### IKVM package removal

- Delete `src/Kronikol.PlantUml.Ikvm/` (incl. `PlantUml/plantuml-mit-1.2024.6.jar`) and `tests/Kronikol.Tests.PlantUml.Ikvm/`.
- `Kronikol.sln` (:32, :34, config blocks :396-419), `release.slnf:53` (drops it from `dotnet pack`/push in release.yml).
- `ci.yml`: delete the `PlantUml IKVM Tests` matrix entry (:77-79), the `Free disk space (IKVM)` step (:172-180, exists solely for this job), and the `Kronikol.Tests.PlantUml.Ikvm` entry in the auto-discovery SKIP list (:244). Leave the unrelated disk-space steps in release.yml/codeql.yml.
- **Statement-limit ground truth**: `IkvmStatementLimitTests` is the executable evidence behind `PlantUmlStatementLimits` (which caps are real PlantUML's vs TeaVM-build artifacts). Preserve as documentation: copy the four findings (2,000-char message limit is PlantUML's own; block-opener ~1,476 and coloured-note-bar ~1,458 are JS-build artifacts; long-note behaviour) into `PlantUmlStatementLimits.cs` XML docs (fixing the :68 citation) and the wiki. If re-verification is ever needed, a plain `java -jar plantuml.jar` script beats resurrecting IKVM — note this in the doc comment.

### Test changes

- Delete: `LocalDiagramRenderingTests` (9 facts), `DefaultDiagramsFetcherTests` (3 server-URL facts), `ComponentDiagramReportTests` server/local facts (:127, :157, :170, :183, :238; :277 per Phase-0b), `ConfigurationOverrideTests.CustomPlantUmlServerBaseUrl_AppearsInDiagramImgSrc` (:188-210), IngestCommandTests `server` parse assert (:137), PlantUmlCreatorTests ImageTags/server-URL block (:915-:971, :1518-:1533, :2701-:2724).
- Re-point `DiagramFailureIsolationTests` (:64-98): it uses a throwing `LocalDiagramRenderer` as the cheap failing-renderer seam. The per-scenario isolation behaviour must survive — replace with a NodeJs-path seam (e.g. an internal render-func hook on `RenderNodeBatchIsolated`, or an unrenderable diagram fixture).
- Swap the `PlantUmlServerBaseUrl = "http://custom-server.com"` smoke values in the four LightBDD options tests for another property.

---

## Phase 4: moved to v4

The two default flips this phase held (4a, headers hidden; 4b, YAML notes) moved to `V4_PLAN.md` on 2026-09-29,
rewritten there against today's code: `ReportToggleDefaults.HeadersShown` has existed since 3.0.80, so 4a is a
flip, a CLI flag and an end-to-end proof. The text as it stood is `git show a8abc614:plans/V4_PLAN.md`.

---

## Phase 5 — Docs, versioning, release

**Wiki (`../Kronikol.wiki`)** — no page mentions "mermaid" today:
- `CI-Summary-Integration.md`: full rewrite (it currently documents behaviour that never existed — NodeJs/Local inline-base64 summaries at :56/:105/:112-137/:140-149, `PlantUmlRendering` as a CI knob at :189, plantuml URL examples at :213/:219, `darkred` markup at :242-266, the Azure "content is the same" claim at :279 which becomes actively wrong).
- Delete/redirect: `Integration-PlantUML-IKVM.md`, `PlantUml-Server-Configuration.md`. Consistency pass: `PlantUML-Browser-Rendering.md` (references a nonexistent `CiSummaryPlantUmlRendering` option at :182), `Inline-SVG-Rendering.md`, `Large-Response-and-Diagram-Handling.md`, `Component-Diagrams.md`, `Generated-Reports.md` (:13, :446-464), `Report-Configuration.md`, `API-Reference.md` (:86 stale signature), `FAQ.md`, `Diagram-Customisation.md`, ~15 `Integration-*.md` quick-starts naming plantuml.com, `Home.md`/`_Sidebar.md`/`How-To-Guides.md` nav.
- New page: **Migrating to v6** (table: removed API → replacement). The default flips' page is v4's.
- README.md (:102, :134-140, :284 package table, :311 wiki link), nuget-readme.md (:47 row).
- Regenerate `whats-new-ci-summary.png` (Phase 2).

**Kronikol4J**: report-asset byte-compat diverges further (already diverged since 3.0.45); the Java port keeps its own summary/rendering. Note in its README parity section — no code action in this repo.

**Release**: bump **all** packages to 6.0.0 (same number everywhere per project convention), CHANGELOG with an explicit **Breaking changes** section (removed: `PlantUmlRendering.Server/.Local`, `PlantUmlServerBaseUrl`, `LocalDiagramRenderer`, `LocalDiagramImageDirectory`, `PlantUmlImageFormat`, `Kronikol.PlantUml.Ikvm` package, `--render server|local`, `KRONIKOL_PLANTUML_SERVER_BASE_URL`; changed: CI summary format; possibly C4 per Phase 0b), full test suite, commit, tag `v6.0.0`, push commit + tag.

---

## Open questions (decide during implementation)

1. ~~Phase 0b outcome — C4 component diagrams~~: resolved, drop (see Phase 0b).
2. ~~Participant category signalling~~: resolved pending PROBE 7 eyeball — mermaid typed participants (`@{ "type": "database" }` etc.) map 1:1 onto Kronikol's PlantUML shape set; fallback to plain participants only if GitHub's mermaid version rejects the syntax (the error takes down the whole block, so this is all-or-nothing per GitHub's version).
3. Failed-scenario `<details open>` payload heuristic — last-N-before-failure vs all-when-few.
4. Azure DevOps summary-tab fidelity: fences are emitted unconditionally (degrade to code blocks there today) — if an Azure user reports wanting rendered diagrams, options are an Azure wiki-publish step or waiting on Microsoft extending Mermaid to the summary tab (wiki + file previews already render it as of Dec 2025).
5. *(Moved to `V4_PLAN.md` §3.4 with Phase 4.)* Whether the parameterless `GetCollapsibleNotesScript()` overload should exist at all post-v6 (it exists for tests; consider deleting in favour of the explicit overload).
6. **Toggle-defaults unification (from TOGGLE_DEFAULTS_PLAN, shipped 3.0.80).** Two candidates:
   (a) fold the flat `NotePayloadFormat` option into the `ReportToggleDefaults` group (breaking —
   today the group value wins when set and the flat property stays the simple both-reports knob);
   note items 3/4 above become one-liners via the group built-ins once folded. (b) Unify the two
   coexisting Specifications conventions: the old flat pairs (`SpecificationsShowStepNumbers`,
   `SpecificationsDataFormat`, …) are independent values that do NOT inherit, while
   `SpecificationsToggleDefaults` inherits-unless-overridden — converting the flat pairs to the
   inheriting group model is a breaking change deferred to v6.
7. **Decided 2026-09-29: dropped in v4** (`V4_PLAN.md` §3.4). **The monospace note control (from NOTE_APPEARANCE_CONTROLS_PLAN, 3.22.0).** Shipped default-visible in
   3.0.85 on a plan recommendation, withdrawn to opt-in behind `ShowNoteFontControls` in 3.22.0. Two candidates:
   drop it outright (removes `ShowNoteFontControls`, `NoteFontFamily`, `ReportToggleDefaults.NoteFont`, the
   `kronNoteMono` class and both handlers; breaking, so only here), or keep it opt-in as it is. Decide on
   whether anyone has set the option by then. No recommendation yet.
8. **The five component diagram options nothing reads** (from `HISTORY_AND_DIAGNOSTICS_MOVE_PLAN.md` F10, 4.5.1):
   `ShowRelationshipFlows`, `RelationshipFlowStyle`, `ShowSystemFlameChart`, `LowCoverageThreshold` and
   `MaxFlameChartTests` on `ComponentDiagramOptions`. The features they configured left in 2.0.92-beta (74b9763c); since
   4.5.1 their docs say they have no effect. Remove them here (breaking), unless the owner's `ROADMAP.md` Appendix C
   choice restores relationship stats in reports first, in which case `LowCoverageThreshold` could be wired to
   `ComputeRelationshipStats` instead. Recommendation: remove the other four either way.
9. **The `CurrentStepTypeFetcher` options nothing reads** (from `GRPC_IDENTITY_PROPAGATION_PLAN.md` Q8 and section 3, F12).
   Only `TestTrackingMessageHandlerOptions.CurrentStepTypeFetcher` is read: it drives the HTTP handler's implicit start
   of the action phase, and the BDDfy, LightBDD and ReqNRoll handler options set it. The property of the same name on
   `GrpcTrackingOptions`, `MessageTrackerOptions` and `SqlTrackingInterceptorOptions` (which
   `SqlTrackingInterceptorOptionsExtensions` copies from the HTTP options), and on the options of 22 other extension
   packages (AtlasDataApi, BigQuery, Bigtable, BlobStorage, CloudStorage, CosmosDB, Dapper, DynamoDB, Elasticsearch,
   EventBridge, EventHubs, Kafka, MassTransit, MongoDB, PubSub, Redis, S3, SNS, SQS, ServiceBus, Spanner and
   StorageQueues), does nothing; their docs say so. Remove them here (breaking), unless one of those trackers gains
   the implicit action start first. Recommendation: remove them.
10. **`CompressTestRunReportPayloads` and `kronikol ingest --payloads`** (from `REPORT_FORMAT_PLAN.md` Q14). Both are
    obsolete from 5.0.0: `TestRunReport.krkl`, the default data file, holds every payload as text inside a file
    compressed whole, so they reach only the `TestRunReport.json` a run writes with `CompressTestRunReport` off. Remove
    them here (breaking), and with them the writer's `$z` path (`ReportPayloads` in its compressing mode). The readers
    keep reading `$z`, which a JSON file written by 3.35.0 or later with the option on holds.
11. **The internal flow source names nothing reads** (from `INTERNAL_FLOW_SOURCES_PLAN.md` R4, #138). Obsolete from
    5.34.0: `TestTrackingMessageHandlerOptions.InternalFlowActivitySources`, the `InternalFlowActivityListener` constructor
    that takes `params string[]`, and the `AddActivityListenerForInternalFlowTracking` overload that takes
    `params string[]`. The listener hears every source but the runtime's connection-level ones whatever they hold, so
    none of them ever changed what was captured. Each has an overload with no names, which stays.
    `ReportConfigurationOptions.InternalFlowActivitySources` is not one of them: under `Manual` it filters what a
    report draws. Remove the three here (breaking).
12. **Whether the data file holds a call's address escaped** (from `RECORDED_ADDRESS_PLAN.md` Q3, #233). The data files, the ingest feed and
    history's keys hold `Uri.ToString()`'s unescaped text. It reads well and is no URI: a program that parses it loses a space at its end, which
    Kronikol's own readers escape first since 5.35.4. Storing `AbsoluteUri` would let any parser read it. It would change the text of every address
    with a space or a non-ASCII character, and with it history's keys (a rule and a bridge), `--group-by route`, the service card's operations and
    every `HistoryShapeTemplates` rule written against the documented unescaped path, and files already written would need the reader there is all
    the same. Recommendation: only together with another change that moves history's keys.
13. **`IngestRequest.DropUnattributed` is asked about the calls two tests contested** (from `UNATTRIBUTED_REASON_PLAN.md` Q2, #181). A rule
    that drops a tap's noise drops the tests' own calls with it, unless it is a `DropUnattributedWhen` (5.46.0), which is told why a
    call has no test. Not asking the older option about a contested call would put every host right at once, and changes what an
    existing option does (breaking, so only here). Recommendation: do it, or retire the older option.
14. **Whether diagram markers stay in the public log** (from `MARKERS_IN_THE_LOG_PLAN.md` Q3, #137). A step's bar, an assertion's note and the
    Setup/Action boundary are `RequestResponseLog`s of type `Request` to `http://override.com`, so every reader of `RequestAndResponseLogs` has to
    leave them out, and six releases have each fixed one that did not. Two candidates: a type of their own beside the calls, or a log that hands
    them out only when asked. Either breaks a host that replays the log into a capture file. `"override.com"` can leave `ExcludedHosts`' default
    with it, since no client ever called that address. Recommendation: none yet. From 5.46.2 a fact compares every file of a run with its
    markers and without, so a new output that takes one for a call fails a test.
