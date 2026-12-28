# INGEST_STEP_TREE_PLAN harness (#240)

Everything the plan measured: at 5.31.2 (`55999241`) on 2026-11-07, and at 5.35.0 and 5.35.2 since (`round-3/`, `round-4/`). `round-5/` is the
released code.

- `notes/code-map.md`: every code site the plan cites, with line numbers.
- `notes/producers.md`: what each producer of ingest input knows about steps.
- `notes/review-1.md`: the independent review of the plan's first form, and what it changed (plan §12).
- `notes/review-2.md`: the second independent review, after probe M and the prototype, and what it changed (plan §12).
- `probes/N-bdd-background-child/`: review 2's case, a playwright-bdd Background step's child written without the flag.
- `probes/`: cases A to L. `gen_cases.py` writes the inputs, and `run_cases.py` runs each case through the published
  `kronikol ingest` and reads it back with `kronikol query`. Each `probes/<case>/<variant>/` holds `cmd.txt`,
  `ingest.log`, `observed.txt`, `Failures.md` and the query answers. Run from a scratch folder with
  `KRONIKOL_HISTORY=off`, never from a checkout, or the tool appends to that checkout's `.kronikol/history.jsonl`.
- `probes/M-playwright/`: a real Playwright 1.62.1 run through the reference reporter, three runs (`run1`, `run2`,
  `run3-fast`), each a probe-shaped case folder whose `expected.json` holds each call's true step from Playwright's own
  tree. `RESULT.md` is the finding, `NOTES.md` how it was run (the reporter's files were copied unchanged; the adapted
  fixture is described, not kept), `src/` the probe suite and tap, `tools/` the scripts.
- `results/probe-5.31.x.txt`: the probe table for A to L.
- `spec/`: the Python model of R1's rule. `r1f_rule.py` is the rule as the plan writes it, with the corrections of rounds 3 and 4;
  `r1_rule.py` to `r1e_rule.py` are the forms before it (`r1e` patches `r1d` in place, and `r1f` patches `r1e`). `run_all.py` runs the fixtures of
  `tests/Kronikol.Tests/TestData/StepWalk/`. Run with `python -I -B`, so no bytecode is written here.
- `results/spec-r1*.txt`: the model's answers per form. `spec-r1f.txt` (fixtures), `spec-r1f-probes.txt` (A to L, and N) and
  `spec-r1f-playwright.txt` (probe M) are the answers R1's built tool must give. They differ from `spec-r1e*.txt` in one probe call.
- `prototype/`: R1 built on 5.31.2 and thrown away. `r1.patch` is R1 with probe M's two rules, `r1d.patch` the form
  before them; both apply to `v5.31.2`. Two places differ from the plan as revised after review 2: it ranks every Setup boundary first, and it has no Background rule for an unflagged child
  (probe N, which the model covers). `NOTES.md` has the test results before and after, every probe through the built
  tool, F14, scale, skew, and the five claims of the plan it found wrong.

- `round-3/late-calls/`: a page that sends calls no step awaits, in Playwright's bundled Chromium (2026-11-08). `trial.txt` is
  the run that was read back, on 5.35.0 (`pub`) and the build (`new`). The other files are the probe's sources, which sit
  beside probe M's.
- `round-3/jest/`: the Jest gate of plan §8.4 (2026-11-08). `RESULT.md` has every moved call.
- `round-3/adversarial/`: `adv2.py` writes 16 inputs and reads each back on three builds; `adversarial.txt` is their answers on
  2026-12-27, run again in round 4 after two faults in the script were put right (it dropped every response, and one call whole). `trim.py` is F29's fix as measured, and applies to R1 as built.
  `trim_reach.py` shows that no fixture is near enough to 1 ms for the trim to move it.
- `round-4/` (2026-12-27):
  - `round4.py`: the corrections as measured, letters a to h, applied to the build after `round-3/adversarial/trim.py`.
    `answered-rejected.py` is the rule for a shared millisecond that was tried and not taken (F37).
  - `tool/`: a small program that runs many ingests and queries of one build in one process, and its driver. Every script below uses it:
    build `inproc.csproj`, set `PROBE_INPROC` to `inproc.exe` and `PROBE_TOOLS` to a JSON file naming each build's folder.
  - `sim/`: `sim.py` writes simulated suites whose every call's step is known and grades each build. `results.txt` has every run.
    `model_vs_build.py` compares the model with a build call by call, `worse.py` checks where a build reads worse than 5.35.2, and
    `why.py` prints the steps around a wrong call.
  - `stuck/`: Playwright tests that time out, retry, loop, skip or leave a step running. `run-a` and `run-b` are the reporter's and the
    tap's files as written, `result.txt` the read-back.
  - `late-calls/`: the page probe's second run, kept whole this time, and its read-back (`run2.txt`).
  - `edges/`: seven real Playwright runs whose steps end with an `expect`, a quick sub-step or a quick branch (`q1` to `q7`, their spec beside them;
    Playwright's trees cut to what the reader uses), read back by `read_pw.py`, and `short.py`'s three narrow cases. `results.txt` has both.
  - `clock/`: how far apart processes' clocks read, and whose a call in a shared millisecond is (`results.txt`).
  - `adversarial/`: 14 more inputs (`more_cases.py`, one of them `untagged` again), and all 29 on four builds (`results.txt`).
  - `limits/`: very deep trees and many steps at once (`depth-and-cost.txt`), the phase rule's lanes (`phase.txt`), and an upgrade
    read by `query history` and `query diff` (`upgrade.txt`).
  - `cites.py`: reads every `file:line` of the plan at its commit and at main's tip.
  - `sim/cut_truth.py`, `edges/cut_fixture.py` and `stuck/cut_fixture.py` cut the fixtures under `tests/Kronikol.Tests/TestData/StepWalk/known/` out of
    these runs, each with a `truth.txt` that says where every step and call ran.
- `round-5/` (2026-12-27 and 28), the code as released:
  - `gates.py`: every gate of plan 8.4 on a fresh checkout, 5.35.2 beside the checkout's own build: the simulation on five seeds, the same with assertions written
    in every order a producer might (`sim.py`'s `asserts-*` sets, graded by the step each is listed under and the bar its note is drawn below), the model
    row by row and call by call, the seven Playwright runs, the tests that end badly, the 29 written inputs (`inputs.py`), very deep and overlapping trees, and processor time
    (`cost.py`, Linux only). `gates.txt` is what it printed on a GitHub runner.
  - `kinds.py` and `kinds/`: the last code review's own simulation, one of these gates: 147 kinds of tests file, by the order of the records, how finely times
    and durations are written and what lacks them, levels that jump, failing tests, steps at once, user actions and the command's flags. It grades each build
    against the truth and holds the last one to the model.
  - `mutations.txt`: `release-drafts/mutate.py` over every mutant, in shards on GitHub runners. One was still alive there; the fact that catches it was
    written after that run, and its line is from a run of that mutant alone.
  - `red.txt`: the facts that fail on 5.36.4 and on R1 as first built.
- `release-drafts/`: R1's changelog, wiki and roadmap edits, seven issue drafts and the mutation script. The files under
  `late-calls`, `jest` and `release-drafts` were recovered from the session's transcript after its scratch folder was
  lost, with that folder written as `<scratch>`.

**Before committing:** the repo's `.gitignore` ignores `*.log`, which drops the `ingest.log` files the probe tables cite
(30 under cases A to L, 3 under probe M). Add them with `git add -f plans/INGEST_STEP_TREE_PLAN.harness/probes`.
