"""#240 R1's wiki edits, as exact replacements, applied to a wiki worktree. {{V240}} is the release's version, filled at push.

    python -I wiki_edits.py <wiki dir> [version]
"""
import os
import sys

wiki = sys.argv[1]
version = sys.argv[2] if len(sys.argv) > 2 else '{{V240}}'

WINDOWS = """### Which step a call was made in

From {{V240}} `kronikol ingest` works out which step of the tests file each call was made in, at any depth, from the steps'
times (#240). `stepPath`, `kronikol query steps`, `failures`, `flow`, `interactions --step`, `--group-by step` and
`Failures.md` name that sub-step. Until then an ingested call named a top-level step at most. (`Failures.md` names the step
that failed at its depth, and its table of calls keeps those of the steps around it.)

What to write in a `step` record for it:

| Field | What it does |
|---|---|
| `timestamp` | Starts the step. Write it to the millisecond or finer, from the clock that stamps the capture: where two clocks differ, every call is off by the difference, and nothing reports it. A step without one is listed after the step before it in the file, and no call is read into it |
| `durationMs` | Ends the step. **Write it on nested steps**: one without it takes no call, as nothing says when it ended, so its calls read the nearest step above it that has one, or the top-level step. A top-level step without one runs to the next top-level step |
| `level` | The step's depth, 0 for the top. A step goes under the step running at the level above it, so a grandchild is `0.0.0` |

Write the steps depth first: a step and then its sub-steps, as the reference Playwright reporter does, or the sub-steps and
then the step, as a producer that writes each step when it ends does. A file sorted by time reads the same unless steps ran at
once: their order in the file is all that says which sub-step is whose. Write an assertion where it was made among the steps.

How a call finds its step:

- It is placed at its request's timestamp, or at its response's where the request has none. With neither it reads no step. Of
  the steps running then, the one that started last is the call's.
- A step's first instant is its own, and its last is the next thing's, as a step waits for its own calls. A step ends no later
  than the step around it.
- A call made between two steps reads the last top-level step before it, a Background step included. One made before the first
  step reads none, and so does one made after the Background where the scenario's first step has no `timestamp`, as it may be
  that step's.
- **Steps that ran at once.** Playwright runs `test.step`s under `Promise.all`, and time cannot say which of two steps running
  at once made a call. The call reads the step they ran under, or none where they are top-level steps. A sub-step that began
  while a step beside its parent ran takes no call either, even once that step has ended. `kronikol ingest` prints one line
  that names up to ten such scenarios and counts the rest. Durations that run more than a millisecond past the next step's
  start read the same way, so that line also finds a producer whose durations are wrong.
- An assertion goes under the step it was made in, found the same way. One step can end and the next begin in its millisecond.
  At the top level the file's order then says whose it is: the next step's where it is written after that step, or in a file
  that writes steps as they end after the one that ended. Where the file writes its assertions before the steps, as the
  reference Playwright reporter does, or shows that it writes them after, it is always the one's that ended. Among sub-steps it
  goes under the step around both, unless the file shows that it writes assertions as they are made: one written before a step
  that begins in its millisecond, and after another, shows it.
  Where top-level steps ran at once, or none did, an assertion goes under the last one that began, and never under a skipped
  one. Before the scenario's first step it is a row of its own, after a Background too.
- A call or a step written in whole milliseconds shares its millisecond with what else happened in it, so within a millisecond
  of a step's start or end a call can read the step beside its own.

Values with a meaning of their own: a nested step with a `durationMs` of 0 is one instant, and holds a call made then only if
it was answered in the same instant, or never. A negative one, which Playwright leaves in a step the test timed out in, and one
longer than any time span measure nothing: the step runs to the next step at its level or above, and shows no duration. A
negative `level` reads as 0, one that jumps, as from 0 to 2, goes one level down, and one above 25 reads as 25. A step inside
a playwright-bdd Background step is a Background step, with or without its `background` flag.

Where a call's step is not found by the tests file's times:

- **A capture that draws its own step bars** (`marker` records of kind `Step`, or `kind: "step"` records): its calls are read
  against those bars in turn, so they name a top-level step at most, and none from the first bar on that is not the next
  top-level step's. Its steps below level 1 still nest.
- **Scenarios the Cucumber messages own** keep the messages' steps: a nested step of the tests file is not listed, and its
  calls read the Gherkin step.
- **A call the step did not wait for** (a debounced search, a poll, an analytics beacon) reads the step running when it was
  sent, not the one that caused it.

"""

EDITS = {
    'Ingesting-External-Captures.md': [
        ("under the **user action** in flight at that moment (a `kind: \"ui\"` record whose interval contains the timestamp), otherwise at top level",
         "under the **user action** in flight at that moment (a `kind: \"ui\"` record whose interval contains the timestamp and, from {{V240}}, goes on for more than a millisecond after it: one that ends as the next step begins is over), otherwise at top level"),
        ("nested steps (`level` > 0) are sub-steps in the step list only.",
         "nested steps (`level` > 0) are sub-steps in the step list, each under the step open at the level above it, and draw no bar."),
        ("A call made in a nested step reads its top-level step, where an adapter's reads the sub-step it was made in, as a capture has no flow to read (#240).",
         "From {{V240}} a call made in a nested step carries that step's whole path (`0.1.0`), as an adapter's does: see [Which step a call was made in](#which-step-a-call-was-made-in). Until then it read its top-level step (#240)."),
        ("and appear as sub-steps of the enclosing step (`StepTrackingOptions.IncludeTrackedAssertionsInStepList`).",
         "and appear as sub-steps of the step they were made in (`StepTrackingOptions.IncludeTrackedAssertionsInStepList`; until {{V240}}, of the last top-level step before them)."),
        ('"text":"the button is clicked","level":1,"timestamp":"2026-08-21T10:00:05.9Z","status":"passed"}',
         '"text":"the button is clicked","level":1,"timestamp":"2026-08-21T10:00:05.9Z","durationMs":250,"status":"passed"}'),
        ("steps written without `durationMs` are instants, so no call falls inside one.",
         "until {{V240}} steps written without `durationMs` were instants, so no call fell inside one, and where the capture draws its own step bars they still are."),
        ("### The full step and scenario vocabulary\n", WINDOWS + "### The full step and scenario vocabulary\n"),
        ("A step's window is its `timestamp` plus its\n`durationMs`.",
         "A step's window is its `timestamp` plus its\n`durationMs`. From {{V240}} a step with no `durationMs` runs to the test's next top-level step, as it does for a call's\nstep, unless the capture draws its own step bars. (Until then it was one instant, so its calls took no phase, while\n`--separate-setup` drew them in Setup.) A call made between two steps or in a Background step takes none."),
        ("The walk that gives a call its step leaves such a row out, as it does an assertion's row and a step with no time, so the calls after it read their own steps (5.28.4; before that, every call in the scenario read no step).",
         "From {{V240}} a call made in it reads its address (`b0`), by its time; it read none before. The calls after it read their own steps from 5.28.4 (before that, every call in the scenario read no step)."),
        ("- **Parity.** The same schema is the contract for the Java (`Kronikol4J`) and Node (`@kronikol/*`) ports — see `plans/JAVA_PORT_PLAN.md` / `plans/NODE_PORT_PLAN.md` in the repo.",
         "- **Parity.** `plans/JAVA_PORT_PLAN.md` and `plans/NODE_PORT_PLAN.md` in the repo name this schema as their ports' contract. Kronikol4J writes its own reports, with no NDJSON writer and no `ingest`, and the Node port (`@kronikol/*`) is not built."),
    ],
    'Integration-Playwright.md': [
        ("| black step delimiter bar (top level) / sub-step |",
         "| black step delimiter bar (top level) / sub-step, at its depth; a call made in it names it (from {{V240}}), and one made while `Promise.all` steps ran names the step they ran under, or none where those are top-level steps |"),
    ],
    'Step-Tracking.md': [
        ("A call from `kronikol ingest` reads the top-level step, as a capture has no flow to read.",
         "A call from `kronikol ingest` reads its sub-step too from {{V240}}, placed by the tests file's step times, as a capture has no flow to read: where the capture draws its own step bars it reads a top-level step at most, and a call made while sibling steps ran at once reads the step they ran under, or none where they are top-level steps ([[Ingesting External Captures|Ingesting-External-Captures#which-step-a-call-was-made-in]])."),
        ("A call made in a sub-step still reads that sub-step's `stepPath`.\n",
         "A call made in a sub-step still reads that sub-step's `stepPath`, an ingested one too from {{V240}}.\n"),
    ],
    'Generated-Reports.md': [
        ("Steps read against their bars (an ingest, steps built by hand, or steps an adapter could only pair by position)",
         "An ingest whose tests file draws the bars names each call's step by its time from {{V240}}, and none for a call made while top-level steps ran at once (see [Ingesting External Captures](Ingesting-External-Captures#which-step-a-call-was-made-in)). Steps read against their bars (an ingest whose capture draws its own step bars, steps built by hand, or steps an adapter could only pair by position)"),
    ],
}

for page, edits in EDITS.items():
    path = os.path.join(wiki, page)
    text = open(path, encoding='utf-8', newline='').read()
    for old, new in edits:
        if text.count(old) != 1:
            raise SystemExit(f'{page}: {text.count(old)} matches for {old[:60]!r}')
        text = text.replace(old, new.replace('{{V240}}', version))
    open(path, 'w', encoding='utf-8', newline='').write(text)
    print('edited', page)
