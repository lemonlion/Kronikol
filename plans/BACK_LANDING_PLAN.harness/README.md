# Harness of BACK_LANDING_PLAN.md

What was run for #235, how to run it again, and what the raw output says. The plan has the conclusions.

## Run it again

1. Copy `probes/fixtures-writer.cs` into `tests/Kronikol.Tests.EndToEnd/`, build, and run it with `KRONIKOL_235_OUT` set to
   a folder named `pages` beside the probes (`Kronikol.Tests.EndToEnd.exe -class Kronikol.Tests.EndToEnd.Probe235Fixtures`).
   Delete it again: it is not to be committed there. The `before.html` and `other.html` some probes open are any two small
   pages.
2. The probes use Playwright 1.59's own package from the NuGet cache (its path is on their first lines) and its bundled
   browsers, never an installed Chrome or Edge (CLAUDE.md). Each prints its use on its first lines.
3. For WebKit 27.2: Playwright 1.64.1's package with `--pkg`, its browser installed to a folder of its own and named in
   `PLAYWRIGHT_BROWSERS_PATH`.

**In WebKit, read nothing while the page settles.** A probe that reads a box in every frame makes WebKit draw a scenario
and remember its size in one frame, and the fault is gone: 0 of 125 runs. `r16.js` needs `--rec 0` there, and learns
what is drawn from the `contentvisibilityautostatechange` event, which lays nothing out.

**On a busy machine** wait for the thing itself (the picture, the note), not for the page to stand still: three Firefox rows
of `tall.js` read the page before its diagram was drawn, 2.8 to 4.8 s after the landing, and looked like faults.

**A mutation is caught only if the fact ran.** A clean-up of the disk took the browsers' folder away, and ten mutations
then counted as caught because nothing could start. `mutate-in-place.py` calls such a run invalid. It also needs no build:
the page's scripts are plain text inside `Kronikol.dll`, so it blanks a rule out in a copy of the library.

## The files

- `prototype/r1-the-saved-place.patch`: R1's source, on 16559d9f (5.35.2). Builds and passes its facts alone.
- `prototype/r2-the-landing.patch`: R2's source, on top of R1.
- `prototype/both.patch`: the two together. `prototype/facts.patch`: the tests of both.
- `prototype/f8-scroll-padding.patch`: F8's rule and its two facts, on top of both. Left out of the plan (its 4.5): it
  breaks five facts of three other classes.
- `probes/mutate.py`, `probes/mutate-in-place.py`: take one rule at a time out of the prototype and run the facts that
  should notice, the first with a build each time.
- `probes/runfacts.sh`, `runrep.sh`, `suite.sh`, `show.sh`: the facts on one build, one fact many times, the whole suite in
  parts, and a short reading of their logs. They look for the builds and the pages in the folder `KRONIKOL_235` names.
- `results/`: raw output.

| Results | From |
|---|---|
| `s-*.json`, `fs-*.json`, `v-*.json` | `r16.js` with the fact's own wait: stale notes by engine, and the first two fixes tried |
| `s-cv.json` | the run whose timeline is in the plan's 2.3 |
| `f6b-*.json` | `r16.js --rec 0 --short 1 --still 250`: 5.35.2, 5.35.2 with a closed row's height, the prototype, WebKit 27.2 |
| `whole-*.json` | `r16.js --rec 0 --still 250`, the whole flow |
| `probes.txt` | the short output of the other probes, by name |
| `facts.txt`, `mutations.txt`, `core-suite.txt` | a line for each fact and mutation run, by build |
