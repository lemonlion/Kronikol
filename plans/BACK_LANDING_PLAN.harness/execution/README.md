# BACK_LANDING_PLAN, the building of it (2026-12-28)

What was run while R1 to R3 were built, beside the plan's own probes and results. The scripts look for the builds and the
sources in the folder `KRONIKOL_235` names.

- `swap.ps1`: puts the scripts and styles of a folder into a built `Kronikol.dll`, in ten seconds and without a compile. The
  page's scripts are embedded in it as they are. Every build below is the released 5.37.0 library with one release's sources
  swapped in.
- `par.sh`: facts, each in a process of its own, with a line for every row.
- `mut.py` with `muts_r1.py`, `muts_r2.py`: one rule at a time taken out of a release's sources, swapped in, and the facts
  that should notice are run. Its results are in `results.md`.
- `p9b.js`: a reload frame by frame. It showed the restore stopped 43 px early by a page still too short for the place.
- `hidden.js`: what a page can tell of itself in a frame its viewer hides, in each engine.
- `controls.js`: the report's own controls on 2,000 scenarios, with a closed one at a placeholder and laid out for real.
- `blank.js`, `collapse4.js`: F11 on a report. `bare-close.js`: the same on a bare page, with thirteen rules tried against it.
- `lib.js`, `builder-cost.js`, `glide-click.js`, `glide-click-ff.js`: the independent review's probes of its first two
  findings (typing in the search's dialog; a filter pressed while the page glides).
- `release.py`: fills a release's version in.

For R2:

- `swapall.js`: the same as `swap.ps1` for a report that is already written, in its compressed page.
- `land.js`, `tall.js`: the plan's probes again, with `--dir` for the folder of pages and a way back within the page.
- `last.js`: links to the last scenario, where the page's end is in the window. They stand right without the status line's rule
  (P10), which had it taken for useless; `end.js` is the case it is for, a reload near the end of the page, with every hold, let
  go and scroll written down and what called each. `oof.js`: which elements Chromium can take for an anchor though the root says
  there are none.
- `rotate.js`: a phone turned on its side right after a link has landed.
- `press-grows.js`: the page growing at the very press. `drift.js`: where a title stands after each of several reloads.
- `review-r2/`: the independent review's probes. `lib.js` serves the diagram engine from this machine's copy, `make.js` makes the
  page with three diagrams in each scenario.

For R3:

- `muts_r3.py`: its rules, for `mut.py`. `feat.js`: that features closed all at once keep no height, only scenarios do.
- `supports.js`: what each engine says to the tests that could tell WebKit from the others.
- `marks.js`: one scenario through Expand all after Collapse all, frame by frame: what it computes and what it counts at (P21). `quick.js`:
  Collapse all and, a frame on, Expand all, over and over, with what was said of each scenario. `endjump.js`: the End key after both,
  frame by frame. `tallframe.js`: a report in a frame as tall as itself. `scrollwork.js`: what a step of
  scrolling costs and how much it lays out, on a first reading, a second one, and after everything was closed and opened.
- `before-load.js`: which ways of going somewhere add an entry while the page's own load is still to come (R32 in WebKit).
- `review-r2/heights.js`, `review-r2/fold-parts.js`: how tall a page is once everything is closed, and what a press spends its
  time on.
