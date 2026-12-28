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
