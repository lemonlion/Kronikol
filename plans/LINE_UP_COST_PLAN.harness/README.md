# Harness: LINE_UP_COST_PLAN.md (#234)

Run on 2026-12-27 against `16559d9f` (5.35.2) on the owner's Windows 11 machine (13th Gen i9, 20 logical processors, Node 25.9, .NET
SDK 10.0.405), which ten other sessions kept at 98 to 100% throughout. Read the times with that in mind; the counts do not depend on
it. The browser is the end-to-end suite's own, Playwright 1.59's headless Chromium (`probe/lib.js` takes it from the NuGet package;
`PW_PACKAGE` names another copy). "Linux" is `mcr.microsoft.com/playwright:v1.59.1-noble` in podman, `--cpus 4`, four or five
browsers at once. CI's logs and the generated reports are not kept: the scripts fetch and make them again.

## CI's logs (`ci/`, each `node <script> <folder>`)

The folder holds `ci-runs.json`, from `gh run list --workflow ci.yml --branch main --limit 200 --json databaseId,headSha,conclusion,status,createdAt,displayTitle,attempt,number`.

| Script | What it does | Its output | Plan |
|---|---|---|---|
| `fetch-jobs.js`, `fetch-logs.js` | every attempt's jobs of runs 1233 to 1363, and the `E2E (Remainder)` logs (138, 42 MB) | | 2.1 |
| `parse-fact.js` | the fact's outcome, time and numbers in each job; run first, the others read what it writes | `results/ci-history.txt` | 2.1, 2.8 |
| `rate.js` | whether one failure rate could have made both stretches | `results/failure-rates.txt` | 2.1 |
| `failed.js` | every test that failed the lane | `results/lane-failures.txt` | 2.1 |
| `estimators.js` | the issue's proposals on the failing runs' own toggles, and what each budget can see | `results/estimators.txt` | 2.2, 2.3 |
| `analyse-failures.js` | the statistic's spread, run by run and round by round | `results/failing-runs.txt` | 2.2 |
| `sequence.js`, `detrend2.js` | the toggles in the order they ran, and what of their shape repeats | `results/failing-runs-in-order.txt` | 2.7 |
| `chain.js`, `lane.js` | each collection's time and what ends the lane (this one also takes the tests' folder), and what ran beside the fact | `results/lane.txt` | 2.8 |

## The pages (`gen/`, `pipeline/`)

`dotnet run --project gen/gen.csproj -c Release -- <folder>` writes the fact's page (`bench17`) and the same shape at 48 calls
(`bench6`), each also as a plain page whose scripts a probe can edit. `dotnet run --project pipeline/pipeline.csproj -c
Release -- <folder> 40 200` writes diagrams through the whole report pipeline (`dense40`, `dense200`). For 5.7.2 and 5.7.3, `git archive v5.7.2 src/Kronikol Directory.Build.props
global.json` into a folder and point `gen.csproj` at it.

## The probes (`probe/`, each `node <script> <plain page> …`)

| Script | What it reads | Its output | Plan |
|---|---|---|---|
| `lib.js` | opens a page, toggles it, reads one toggle every way at once | | all |
| `run.js`, `mutate.js` | the timing fact's protocol and verdict, on the page as it is and broken one way at a time | `results/broken-on-purpose.txt` | 2.5, 2.6 |
| `own.js`, `share.js`, `real.js` | what lining up takes of a toggle: the first and the later ones, the tail over many, and diagrams from the pipeline | `results/share.txt` | 2.4 |
| `layouts.js` | whether a state always reads one layout count, lined up and not (option g, set aside) | `results/layouts-signature.txt` | 4 |
| `after.js` | layouts against the number of parts, and once the toggle is over | `results/layouts-signature.txt` | 2.4, 2.5, 5.1 |
| `layout-causes.js` | which script asked for each layout of a toggle, from a browser trace | `results/slider-once.txt` | 2.4, F4 |
| `slider.js`, `slider-once.js` | the slider made again for every part, and a copy that makes it once | `results/slider-once.txt` | F4 |

`layouts.js`'s runs were first labelled "4 parts"; the page is drawn in 6 (4 when collapsed), and the labels in the results say so.

## The fact

It is fact 10 of `tests/Kronikol.Tests.EndToEnd/LinedUpPartsTests.cs`. These are its proofs (plan section 6).

| File | What it does | Its output |
|---|---|---|
| `mutate-facts.js` | breaks the page scripts one way at a time, each in a copy of `src/`, and runs the line-up facts on each, several at once: which failed, and why | `results/mutations.txt` |
| the same, `none*10` | the facts on the code as it is, ten times, four at once | `results/ten-runs.txt` |
| `linux-facts.sh` | the facts in a Linux container of four CPUs, four processes at once, twice over | `results/linux.txt` |
| | the fact on the pages of 5.7.2 and 5.7.3, beside the old fact on today's code, started together. Run on the prototype, which the fact in the tests differs from by one comment | `results/old-and-new-fact.txt` |
