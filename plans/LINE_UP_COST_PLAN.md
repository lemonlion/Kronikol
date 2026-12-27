# Line-up cost plan: #234

**Written:** 2026-12-27, at 5.35.2 (`16559d9f`). **Status: executed the same day**, on the owner's word ("implement the plan in
full (and yes to both recommendations)"): the timing fact is gone (Q1) and the rule is in `CLAUDE.md` (Q2). One commit to the
tests, no version bump. §6 has the proofs, and §10 what the work changed from the plan as first written.

Evidence labels: **RUN** (measured here or read out of CI's logs by a script in the harness), **READ** (in the source, `file:line`
at `16559d9f`), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #234), **DOC** (an outside source, listed
in 2.9). RS is `src/Kronikol/Reports/plantuml-browser-render-script.js`, CN is `src/Kronikol/Reports/collapsible-notes-script.js`,
LU is `tests/Kronikol.Tests.EndToEnd/LinedUpPartsTests.cs`. Every RUN line has its script and its output in
[`LINE_UP_COST_PLAN.harness/`](LINE_UP_COST_PLAN.harness/README.md).

#234 reports that a test holding a cost to five percent failed CI on a commit that changed no code. The test is the tenth fact of
`LinedUpPartsTests`: it times the toggles of a 17-part diagram with the parts lined up against the same toggles with lining up
off. The issue calls it noise and suggests more rounds, pairing the toggles, or widening the budget with the machine's load.

The issue is right that nothing got slower and right about why the margin was too small. The third suggestion has since been
applied, and it stopped the failures. It did not fix the test. The cost the test guards is 0.2% of a toggle, and the test reads it
as the difference between two sums of about 6,000 ms, on a machine that runs three other tests beside it. No margin, pairing or
number of rounds that CI can afford reads 0.2% that way. On the releases where lining up really did make toggles slower, 5.7.0 to
5.7.2, the test passed.

## 0. Summary

1. **The issue holds up (RUN).** Its numbers are the log's. After it was filed the fact failed seven more times: 8 of the 117
   lane jobs that ran it up to 2026-11-07, the most of any test in that lane (§1, §2.1).
2. **The fix applied since stops the failures by stopping the test (RUN).** `7aa5fe54` (2026-11-07) made the five percent grow
   with the machine's load. The fact has not failed in the 11 jobs since. On CI its budget is now 19 to 22%, so lining up would
   have to cost about a hundred times what it costs before the fact failed half the time (§2.3).
3. **Its reason does not stand (RUN).** The commit says lining up measures 7 to 10% slower on CI. The fact prints its numbers only
   when it fails, and it fails above about 7%, so every CI number anyone had seen was about 7% or more. The same toggles,
   resampled, put the test's own standard error at 5.8%: with no real cost at all, the five percent budget fails about 1 run in
   12 (§2.2).
4. **The root cause: the test measures the wrong thing, not the right thing badly (RUN).** Read directly, lining up holds a toggle
   back by 0.2 to 0.4% of its time once a state has been drawn, the same at any load. Both ways the toggle does the same work: no
   engine drawing, no outline, the same number of page layouts (§2.4, §3).
5. **It cannot see the fault it was written for (RUN).** Lining up did cost toggles about 14% once, on the owner's report, from
   5.7.0 to 5.7.2, and the fact passed CI on each of those releases. Run again here on 5.7.2's own code it reads -0.3%. The work it
   missed came after its clock had stopped, and came with lining up on and off alike (§2.5).
6. **The fix: read the cost where it arises.** One fact takes the timing fact's place, on the same 17-part page, always lined up.
   In five toggles it holds what lining up asks the engine for (one small outline for a new state, nothing for one drawn before),
   what its own functions take of the toggle they are part of (2% at most, for 0.2% read), and how often the page is laid out
   (three times a part and ten more). These do not move with load. It fails on each of eight faults put into the line-up code, six
   of which no other fact about lining up sees, and its layout count fails on 5.7.2. It took 31 s where the old fact, run at the
   same moment, took 143 (§5, §2.6).
7. **No product code changes, so no version bump.** One commit to the tests, with the plan's records.
8. **Two questions for the owner** (§8), both answered yes: the timing fact goes rather than staying beside the new one, and
   `CLAUDE.md`'s Playwright rules get one line.

## 1. The report, claim by claim

| The issue says | What was found |
|---|---|
| The fact failed the `E2E (Remainder)` lane on `9d994a4b`, which changes only plan files and a date in the changelog | True. CI run 41561127296; `git show --stat` lists `CHANGELOG.md` and files under `plans/` (RUN) |
| It passed on the commit before, with the same code | True: `c394d17f`, run 41558786754, passed in 2 m 30 s (RUN) |
| "the test's noise and not a slower toggle" | True that no toggle got slower. "Noise" is not the whole of it: part of the load the fact meets is the same from run to run (§2.7) |
| It is the first time in the 24 most recent failed runs | True on the day. Seven more followed, up to 2026-11-07 (§2.1) |
| 9.8% over, against a budget of 7% | True: 6117 against 5573 ms, budget 5966 (RUN) |
| The stretch scales only the frame allowance, so the margin (393 ms) is smaller than the spread of any one kind | True of that commit: the four kinds spread by 1,987, 1,051, 1,440 and 1,533 ms (RUN) |
| More rounds would fix it | Not at a price CI can pay: one percent either way takes 125 to 270 rounds where the fact has 7 (§2.2) |
| Pairing "is the natural next step" | Two of the eight failing runs would still have failed, and the standard error stays at 4 to 6% (§2.2) |
| Or widen the budget with the stretch "as the other timing facts do" | Applied in `7aa5fe54`. The other facts hold a time to a budget in milliseconds, which load does stretch. This one holds a ratio, whose two halves were timed under the same load, so the load is counted twice (§2.3) |

## 2. What was measured

### 2.1 CI's history (RUN)

The logs of every `E2E (Remainder)` job on `main` since the fact got its present name (`635d787e`, 2026-10-24), re-runs included.

| Jobs | Fact ran | Failed |
|---|---|---|
| 2026-10-24 to 11-02, 5.7.3 to 5.27.14 | 75 | 0 |
| 2026-11-02 to 11-05, 5.28.0 to 5.30.2 | 24 | 2 |
| 2026-11-05 to 11-07, 5.30.3 to 5.34.2 | 18 | 6 |
| after `7aa5fe54` | 11 | 0 |

- One failure rate does not make both 0 of 75 and 6 of 18 (Fisher's exact test, p = 2.4e-5). The three scripts the toggles run
  (RS, CN and `context-menu-script.js`) did not change between them: `git log 9829a73f..300e6f83` lists no commit to any. The
  tests around it did: 1,596 lines in 12 end-to-end files between `9829a73f` and `896ddad3`. So the rate moved with the lane or
  its runners, not with lining up. Which of the two is not shown.
- 21 of the 138 lane jobs since 5.7.0 had a failed test, and in 8 it was this one. The next most frequent failed 3 times.

### 2.2 What the failing runs' own toggles say (RUN)

The fact prints its 28 timed toggles when it fails, so eight runs can be read again.

| Estimator, on the same toggles | Reads, run by run (%) | Would still fail | Standard error | Rounds for ±1% |
|---|---|---|---|---|
| the quicker four of seven (the fact) | 9.8, 7.4, 8.4, 9.4, 6.8, 10.2, 7.2, 10.6 | 8 of 8 | 5.8% | 233 |
| the fastest of each kind | 19.5, 4.8, 4.3, 4.6, 3.5, 12.9, 10.7, 0.3 | 3 of 8 | 6.2% | 272 |
| pairs, the median ratio | 6.8, 8.6, 3.9, 0.0, 11.4, 5.3, 2.4, 6.0 | 2 of 8 | 6.2% | 269 |
| pairs, the mean of the log ratios | 8.7, 4.6, 6.7, 7.8, 9.3, 5.3, 1.2, 6.8 | 3 of 8 | 4.2% | 125 |
| whole rounds paired, the median | 8.2, 3.4, 6.0, 10.6, 4.6, 3.7, 3.0, 6.1 | 2 of 8 | 5.4% | 207 |

- The standard error is a bootstrap that resamples whole rounds, so each round keeps its pairing. "Would still fail" is against
  the budget the issue quotes, five percent and two frames.
- The fact takes 3 minutes on CI for its 7 rounds and one warm-up, so 125 rounds is three quarters of an hour.
- With the runs' own offset taken out, that is, with lining up costing nothing, the five percent budget fails 8% of resampled
  runs. CI's rate was 8 of 117, 6.8%. Noise of this size needs no help to fail as often as it did.

### 2.3 What the scaled budget can still see (RUN)

The same resampling, with the lined-up toggles made slower on purpose:

| Lining up really costs | On a CI toggle of 3,131 ms | Today's budget fails | The five percent one failed |
|---|---|---|---|
| nothing | 0 ms | 0% of runs | 8% |
| 5% | 157 ms | 1% | 27% |
| 10% | 313 ms | 4% | 61% |
| 15% | 470 ms | 14% | 87% |
| 20% | 626 ms | 36% | 98% |
| 25% | 783 ms | 68% | 100% |
| 30% | 939 ms | 88% | 100% |

Scaling is right for a budget in milliseconds: load stretches the time and the budget must stretch with it. A ratio of two times
taken under one load has the load in both halves already. What load does to a ratio is widen its spread, and the stretch does not
measure that.

### 2.4 What lining up costs a toggle, read directly (RUN)

Lining up is four steps in a toggle (READ): `_lineUpParts` builds the engine texts, from an outline it draws or remembers (CN
L3774, RS L1484); `_lineUpCheck` compares the drawn parts' gaps (CN L3672); `_lineUpPlace` places them (CN L3680); and
`_sizeHiddenParts` sizes them while hidden, lined up or not (CN L3697). The first three were timed from outside, with the wait
until the first one's promise answers, and the engine's drawings, outlines and page layouts were counted.

| Diagram | Toggle to a state drawn before | Lining up takes | Drawn again |
|---|---|---|---|
| the fact's: 17 parts, 7,361 rows | 1.4 to 2.7 s | 3 to 5 ms, 0.16 to 0.32% | nothing |
| the same shape at 48 calls: 6 parts, 491 rows | 149 ms | 0.5 ms, 0.36% (0.72% at most in 204 toggles) | nothing |
| the whole pipeline's: 11 parts, 100,214 rows (steps, database, events) | 1.0 to 1.1 s | 2 ms, 0.2% | nothing |

- Ten other sessions kept the machine at 98 to 100% while this was measured, and the share did not move with load: 0.38% with the
  browser slowed six times against 0.36% without, and 0.19% on the 17-part page in a Linux container of 4 CPUs with five browsers
  in it, where a toggle took 7.4 s.
- The first toggle to a state not drawn before draws one outline: 47 rows for the 7,361-row diagram, 75 to 87 for the 100,214-row
  one. It holds the parts back by 16 to 76 ms. This is the only part a reader could notice, and the fact leaves it out: its first
  round "is not counted" (LU L452).
- Every toggle to a state drawn before laid the page out three times a part and five more, on both pages, in both states, on
  Windows and Linux, at every load: 164 toggles of 164. The suite's own page reads one more, because its second diagram has notes
  that the toggle draws again too: 92 toggles of 92. A trace says which three: one for the part's role colours (`tagRoles`), two
  for the diagram's zoom slider, made again after each part (`addZoomButton`; F4).

### 2.5 The one time lining up did cost something (RUN, READ)

`ZOOM_EVERY_DIAGRAM_PLAN.md`'s audit (5.7.3) found toggles in the owner's longest feature 17% slower than on 5.6.1, and 3% slower
with lining up off. The parts were lined up only once shown, and each was laid out again in the frames after. The fact, under its
first name, had passed CI on 5.7.0, on both attempts of 5.7.1 and on 5.7.2 (runs 1233 to 1235). 5.7.2 and 5.7.3 were built again
here and their pages measured:

| | 5.7.2 (the fault) | 5.7.3 (fixed) | today |
|---|---|---|---|
| The timing fact reads | -0.3%, pass | 1.1%, pass | -5.6%, pass |
| Main-thread work after its clock stops | 120 to 400 ms a toggle | 1 to 75 ms | 1 to 80 ms |
| Layouts a toggle, 17 parts, lined up / not | 45 to 71 / 43 to 60, moving | 34 and 55 / 34 and 55 | 35 and 56 / 35 and 56 |
| Layouts past three a part, 17 parts: Windows | 13 to 23 collapsed, 6 to 20 truncated | 4 | 5 |
| the same, Linux with 4 CPUs and four browsers | 13 collapsed, 20 truncated | 4 | 5 |
| Layouts once the toggle is over, 17 parts, both systems | 1 to 15, never none | 0 | 0 |

The fact missed it for two reasons. It stops its clock in the first animation frame after the new parts are in (LU L414), and the
work came later. And on its fixture the work came with lining up on and off alike, so a comparison of the two on one page could
not show it. The timing row is one short reading of each (three or four counted rounds). The whole fact, run once on today's code,
read 0.4%.

### 2.6 The line-up code broken on purpose (RUN)

Each fault was put into the page's scripts and the page toggled as the fact does. The timing column is one reading of three
counted rounds on this loaded machine, so read it for its verdicts, not its digits.

| Fault | The timing fact reads | Five percent | Today's budget | What a direct reading shows |
|---|---|---|---|---|
| none | -5.6% | pass | pass | no outline, no drawing, one pass, 0.1%, 5 layouts past three a part |
| the outline is drawn on every toggle | 14.2% | fail | fail | 1 outline a toggle |
| every part is drawn twice | 11.3% | fail | fail | pass 2 |
| the row changes each time, so nothing is ever in the cache | 5.6% | **pass** | **pass** | 10 to 17 engine drawings a toggle |
| 100 ms more script on every toggle | 6.6% | **pass** | **pass** | 4.6% of the toggle, for 0.1% |
| the 5.7.3 fix taken out: parts sized once shown | -3.9% | **pass** | **pass** | 14 to 21 layouts past three a part |
| 5.7.2's own code | -0.3% | **pass** | **pass** | 6 to 23 layouts past three a part |

Then the new fact (§5) and the rest of its class were run against faults built into the page scripts, with
`ZoomRobustnessTests`' fact on the first frame of a redraw beside them: 14 facts, all green on the code as it is. The table is from
the fact as committed.

| Fault | The new fact | The 13 others |
|---|---|---|
| the outline drawn on every toggle | fails: an outline of 59 rows for a state drawn before | all pass |
| every part drawn twice | fails: pass 2 | all pass |
| the row different each time | fails: 17 engine drawings | all pass |
| 100 ms more script | fails: 3.8% of the toggles | all pass |
| the outline holding every message of the diagram | fails: the engine is asked for two outlines | all pass |
| the outline holding every tenth message as well | fails: one outline, of 339 rows | the fact on a gap wider than any label fails, 12 pass |
| lined-up parts placed once shown, each laid out again | fails: 74 layouts for 17 parts | all pass |
| the 5.7.3 fix taken out | fails: 73 layouts for 17 parts | the first-frame fact fails, 12 pass |

The rest of the suite was not run against them.

It was also run on the pages of the two releases of §2.5. On 5.7.2's its layout limit is broken by three toggles of the four it
holds to it (43 and 50 where 40 are allowed, 62 where 61 are), and on 5.7.3's by none (34 and 55, twice each). As a whole it fails
on both, because the page has said which drawings are outlines only since 5.9.1.

### 2.7 The load is not random (RUN)

The lane runs the same tests in the same order, so the fact meets much the same neighbours at the same moments. The eight failing
runs' toggles, in the order they ran, follow one shape: 1.2 to 1.7 times their median in the first round, about 0.87 in the last.
With each run's own trend and its cost of lining up taken out, a little of what is left still agrees between runs (mean
correlation 0.10, reached by 13 of 2,000 shuffles).

The order of the toggles makes this worse. Alternating which way goes first (LU L455) puts four toggles of one kind back to back,
some 20 seconds of them (INFERRED from the fact's length), which is long enough for one neighbour to fall on one kind. In the
failing runs the four unlined toggles of rounds 4 and 5 sit in a trough of the load (0.82 to 0.92 of the median, against 0.97 to
1.05 for the lined-up ones on either side). These eight runs were chosen by failing, so this says how they failed, not how often
the lane does it.

### 2.8 What the fact costs CI (RUN)

- A median of 3.0 minutes a job (1 m 50 s to 3 m 52 s), 46% of everything the `Playwright.Zoom` collection does.
- It is not on the lane's critical path. The lane takes 22 to 24 minutes because `Playwright.Diagrams` does, and `Playwright.Zoom` is
  over after 7. A shorter fact frees a core early in the lane. It does not make the lane shorter by the time it saves.
- It starts within two minutes, when the lane is fullest: 2.9 other tests beside it on average, on a runner with 4 cores.

### 2.9 Outside evidence (DOC)

- Quansight Labs timed identical code against itself on GitHub's hosted runners, interleaved, with the job to itself: ratios from
  0.51 to 1.36, a standard deviation of 5%, and 3.7% false alarms at a 20% threshold. They call the method good for regressions "of
  50% or more" ([dev.to/quansightlabs](https://dev.to/quansightlabs/is-github-actions-suitable-for-running-benchmarks-111h)). So a
  hosted runner gives this fact's whole margin as one standard deviation before any neighbour runs.
- Running the two sides at once on one machine and comparing pairs does help, five times on average for JVM benchmarks (Bulej and
  others, [Duet Benchmarking](https://arxiv.org/abs/2001.05811), ICPE 2020). Five times better than 5.8% is still 1.2%, against a
  cost of 0.2%, and two toggles cannot run at once on one page.
- Projects that gate on speed count work instead: rustc's tracker defaults to instruction counts, and for a change that should not
  have mattered wall time moved by up to 9.7% and instructions by up to 1.3%
  ([internals.rust-lang.org](https://internals.rust-lang.org/t/what-is-perf-rust-lang-org-measuring-and-why-is-instructions-u-the-default/9815)).
- This repository already does the same elsewhere: `QueryStreamingTests` holds a scan to the bytes it allocates, and
  `QueryCommandTests` holds a query to opening its file once (`PayloadOpens`).

## 3. Root cause

`ZOOM_EVERY_DIAGRAM_PLAN.md` set "within 5% of R1's" as a release's acceptance (§6.3, fact 10): a measurement to take once, on a
quiet machine, and judge by eye. It was then written as a test that runs on every commit beside three others. Three things follow
from that, and the issue meets only the first:

1. **The quantity is 25 times smaller than the margin.** 0.2% of a toggle was to be held to 5% of it. Every fault that costs
   between the two is one the fact was meant to catch and cannot.
2. **It is read as a difference of two large numbers.** Everything else in a toggle, 99.8% of it, is in both halves and does not
   cancel, because the two halves run at different moments.
3. **Its interval was chosen for the reader's wait, not for the work.** It ends when the new parts are in.

So the outcome was decided by what else the machine was doing, which is why a no-code commit could fail it, and why its failure
rate could move with no change to lining up. Widening the budget leaves all three as they are.

## 4. Options

| | Option | For | Against |
|---|---|---|---|
| a | Leave it as `7aa5fe54` left it | no work; no failures in 11 jobs | cannot fail for its own subject (§2.3); 3 minutes a job; keeps a comment that says CI measures lining up 7 to 10% slower |
| b | More rounds | | 125 to 270 rounds, three quarters of an hour a job at the least (§2.2) |
| c | Pair the toggles | cheap | 2 of the 8 runs still fail; the standard error is still the size of the margin |
| d | Run it alone, after the lane (`DisableParallelization`) | removes the neighbours | hosted runners spread by 5% with no neighbours (§2.9); lands on the lane's critical path; still blind to §2.5 |
| e | Main-thread CPU time instead of the clock | not stretched by waiting for a core | tried: with no fault it read -5.6% where the clock read -5.6%. A busy neighbour slows the core as well as taking it |
| f | Delete it and put nothing in its place | nothing to maintain | six of the eight faults above would be caught by none of the facts about lining up (§2.6) |
| g | Hold that a toggle lays the page out as often lined up as not | counts, no clock | tried and set aside: it failed 43 of 46 readings of 5.7.2 on Windows and 0 of 5 on Linux with 4 CPUs, where the fault lays out the same number every time, both ways. CI is the second case |
| **h** | **Read the cost where it arises: count what lining up asks for, time its own functions, and hold the layouts to the number of parts** | does not move with load; sees §2.5 and §2.6; about a fifth of the time | reads the page's own functions by name, so renaming one means editing the fact (it says so when it happens) |

**Recommended: h.**

## 5. The design

One fact replaces fact 10 in `LinedUpPartsTests`. It was prototyped and run before the plan was handed over, and went in as
written here.

`Lining_up_costs_a_toggle_one_small_outline_for_a_new_state_and_nothing_for_one_drawn_before`, on fact 10's own page (735 calls, 17
parts), always lined up:

1. Open the page as fact 10 does. Premise: 15 parts or more.
2. From then on, read lining up where it works. Wrap `window._lineUpParts`, `_lineUpCheck` and `_lineUpPlace` to add up their
   time, and for the first the time until its promise answers. Wrap `window.plantuml.render` to record the rows of each drawing
   asked for with `aside`, which only an outline and its calibration are (RS L1441). A name that is gone throws, so the fact
   cannot pass by measuring nothing. Read Chromium's `LayoutCount` through a CDP session (`Performance.getMetrics`).
3. Toggle to Collapsed, which the page has not drawn. Hold: one outline, of at most 100 rows.
4. Toggle to Truncated (drawn when the page opened), Collapsed, Truncated and Collapsed. Hold, for each, once the page has come to
   rest: no outline; no engine drawing (`__kronikolRender.renders`); `_lineUp.pass` 1; at most three layouts a part and ten more.
   Hold, over the four: lining up took at most 2% of the toggles' time.

A failure prints the toggle it read: its time, lining up's share, the outlines, drawings, pass, parts and layouts. Beside the old
fact, at the same moment on this machine, it took 30 to 32 s in three runs, against 143 s. What it takes on CI is in the closing
comment on #234.

### 5.1 Why these numbers

- **100 rows**, where 47 were read, and 75 to 94 on long diagrams from the whole pipeline. The outline keeps a message or two of
  each kind (RS L1347), so it stays this size however long the diagram is. If it stopped doing so, the outline would be the
  diagram, which the engine takes tens of seconds to draw whole (`ZOOM_EVERY_DIAGRAM_PLAN.md` M9).
- **2%**, where 0.16 to 0.34% was read at every load tried. The old fact's number was five. Both halves of this share are the same
  toggle's, so load moves them together and the limit needs no stretch: no four toggles in a row passed 0.55%, on either page.
- **Three a part and ten more**, where three and six are read on this page at every load tried. Laying each part out once more adds
  10 (Collapsed) or 17 (Truncated), past the limit either way. The room of four is for the page's own work round the diagram, which
  took one layout more in the 28 minor releases since 5.7.3.

A layout count is not a time, and this limit is not a claim that fewer layouts are faster (F4 shows a change where they are not).
It is there because the one fault lining up has had was parts laid out again after they were shown, and that shows in this number
at any load and in no other reading tried.

### 5.2 What goes

- Fact 10 and its comment, with the scaled budget. `RedrawTimeAsync` stays: the new fact uses it.
- Nothing in `src/`. No option, hook or counter is added for the test. `window.__kronikolLineUp` stays, as other facts use it.
- `ContentionScale`'s summary gains one sentence: it is for budgets in milliseconds, never for a ratio of two times, which has the
  load in both halves.

### 5.3 What the new fact does not hold

- **How long a toggle takes.** `ReportToggleResponsivenessTests` holds that, in milliseconds, for a long diagram.
- **The layout of wider parts.** Lined-up parts are as wide as the whole diagram, and on the owner's report that is most of the 9%
  left after 5.7.3. It comes with the feature, which the owner chose. The bench that reads it on a real report is
  `ZOOM_EVERY_DIAGRAM_PLAN.harness/probe/float-bench.js`.
- **A cost under 2% of a long diagram's toggle** that asks for no drawing, outline or layout: about 25 ms on a quiet machine.

### 5.4 What could fail it with nothing wrong

- **A new Chromium that counts layouts otherwise**, with a Playwright bump. Every run on that version would fail alike, with the
  number read in the message, and the limit is one number to change.
- **A new feature that reads the layout once for every part.** That is the kind of cost the limit is for, so the failure asks
  whether the feature needs it.
- **A renamed function or marker** (`_lineUpParts`, `aside`, `_lineUp.pass`). The fact says which name is gone, or reads no
  outline for a new state and fails there.

None of these comes and goes with load, which is the difference from today.

## 6. Steps and proofs

1. `origin/main` had not moved from `16559d9f`, so there was nothing to rebase and §2.4's counts stood.
2. The fact, `ContentionScale`'s sentence (§5.2), and the line of Q2 in `CLAUDE.md` and in `.github/copilot-instructions.md`, which
   holds the same list of rules.
3. The proofs below, then the records of §7, in one "Tests (no bump)" commit, as `7aa5fe54` was. Tests and plan files need no
   version (`CLAUDE.md`).
4. The push, CI's lane read for that commit, and #234 closed with what CI read in the comment.

The proofs:

1. **Red on each fault** (RUN). The product is right, so there is no red run to start from. The fact is shown red on faults instead:
   each row of §2.6's second table, by `mutate-facts.js` (`results/mutations.txt`).
2. **Green under load** (RUN). Ten runs of ten on this machine, four at once, with the other sessions keeping it at 96 to 100%:
   toggles of 2.3 to 4.2 s, lining up 0.16 to 0.24% of a run's (`results/ten-runs.txt`). Eight of eight in a Linux container of 4
   CPUs, four processes at once: toggles of 5 to 13 s, lining up 0.16 to 0.34% of a run's (`results/linux.txt`). Each of the 72
   toggles to a state drawn before laid the page out three times a part and six more.
3. **The rest** (RUN). The rest of the `Playwright.Zoom` collection, `ContentionScaleTests` and the two facts that lint the project's
   sources: 175 passed. The core suite: 12,751 passed, 2 skipped. The rest of the end-to-end project was left to CI, as the commit
   changes one fact of it and a comment.
4. **CI, after the push.** The lane, and the fact's time against the old one's 3.0 minutes, are in the closing comment on #234.

## 7. Records

- `ZOOM_EVERY_DIAGRAM_PLAN.md`: a line in its §9 log saying fact 10 of 6.3 was replaced, by what and why, and a pointer to it at
  the fact.
- `PLANS_STATUS.md`: this plan's row. `ROADMAP.md` Appendix C: what §9 leaves. `CALLS_AND_EVENTS_PLAN.md` F28 points at #234 and
  needs nothing.
- #234 closed with a comment (Appendix B).
- Nothing in the changelog, the wiki or Kronikol4J: no reader of a report sees any of this.

## 8. Questions for the owner

- **Q1. Does the timing fact go?** (a) It goes, and the new fact takes its place. (b) It stays as an explicit bench, run by name,
  beside the new one. **Recommended: (a).** It read -0.3% on the release with the real fault and passed with the cache lost, so a
  person running it by hand would learn nothing from it either. **Answered (a), 2026-12-27.**
- **Q2. One line in `CLAUDE.md`'s Playwright rules?** "**A cost is read where it arises**: count the work (engine drawings,
  layouts, bytes) or time the code itself. Never hold the difference between two timed runs to a margin on a lane that runs other
  tests beside it." **Recommended: yes.** The scaled budget was a careful fix by someone who had read `ContentionScale`, and the
  rule that would have stopped it is written nowhere. It is the owner's file, so it waited for the owner. **Answered yes,
  2026-12-27.**

## 9. Found on the way

- **F1. Fact 17 counts the load twice too, and should be left alone.** `PartsZoomDrawingTests` measures what one part costs the
  browser and multiplies it by the stretch as well as by 1.25 (READ, `PartsZoomDrawingTests.cs` L313). That gives it room it did
  not ask for: at a stretch of 3.5 a notch may take over four times the part alone. Taking the stretch off would hold two single
  timings within 25% of each other on CI, which is this issue again. It has not failed since 5.7.1.
- **F2. The other comparisons of two times have room.** `ServiceCardRunEndTests` holds a difference of two runs to 1,000 ms where
  148 were measured, and `Batch_of_five_is_faster_than_five_single_spawns` asks for 1.3 times where 2.7 were measured, three
  attempts allowed (READ).
- **F3. A passing timing fact leaves no numbers.** xUnit's output shows only for failures at the lane's verbosity, so the failing
  runs were the whole of the evidence, and `7aa5fe54` read a threshold as a measurement. The timing facts that remain hold budgets
  in milliseconds. One of them has failed the lane twice since 5.7.0, on 2026-10-27 and 28 (`ReportToggleResponsivenessTests`' long
  diagram, 375 ms for 341 and 455 for 342). Nothing is proposed for it here, but if it comes back, its passing runs' numbers are
  the first thing to get.
- **F4. A toggle makes the diagram's one zoom slider again once for every part, and making it once would not help (RUN).**
  `decorateNow` (CN L3407) asks for the slider for each part it decorates, 17 times on the 17-part page. The calls take 18 to 27%
  of a toggle, which looks like the thing to fix. A copy of the page that makes it once, after the last part, ended with the same
  slider and the same widths, and was no faster: over 66 pairs of toggles on three pages the median went from 1% faster to 23%
  slower, with 18 to 29% fewer layouts. The calls are where the parts' own layout happens to be paid for (INFERRED). Recorded so
  that it is not tried again from the profile alone.

## 10. Log

- 2026-12-27: written at the owner's ask, "critically analyse the https://github.com/lemonlion/Kronikol/issues/234, and if it has
  any validity to it, create a detailed well researched plan to fix the underlying problem (which may be different from the
  proposed solution)".
- 2026-12-27: executed, on the owner's "implement the plan in full (and yes to both recommendations)". What the work changed from
  the plan as first written:
  - **An eighth fault.** An outline that holds every message is caught because the engine is asked for two outlines, so nothing had
    shown the limit of 100 rows fail. An outline that also keeps every tenth message is drawn once and fails on its 339 rows.
  - **`mutate-facts.js` leaves the worktree alone.** It built each fault in `src/` and put the script back, and a run stopped half
    way had once left a fault there. It now builds each in a copy and runs three at once: six and a half minutes for seven
    faults, where one after another took seventeen.
  - **The rule is in two files.** `.github/copilot-instructions.md` holds the same Playwright rules, and the last two changes to
    them (5.11.0, 5.12.0) went into both.
  - **Eight runs on Linux** where the plan asked for five: four processes at once, as CI's lane has four tests at once, twice over.
  - §2.8's figures for the lane are over all 128 jobs that ran the fact. They were over the last 23.

## Appendix A. Harness

[`LINE_UP_COST_PLAN.harness/README.md`](LINE_UP_COST_PLAN.harness/README.md) lists every script, what it printed and the section
that uses it.

## Appendix B. The closing comment

Posted on #234 once CI had run the commit, with the commit's name and what CI read added:

> The toggle was not slower. Fixed in `<commit>` by replacing the fact.
>
> `7aa5fe54` had already made its budget grow with the machine's load, which stopped the failures, but it left a budget of about 20%
> on CI for a cost of 0.2%. Pairing or more rounds would not have been enough either: on the eight failing runs' own toggles,
> pairing still fails two of them, and reading one percent takes over 100 rounds.
>
> The new fact reads what lining up does in a toggle directly: what it asks the engine for, the time in its own functions, and how
> often the page is laid out. None of these depends on how busy the runner is. The last of them also catches what was wrong in 5.7.0
> to 5.7.2, the one time lining up did slow toggles down, which the timing fact passed.
>
> Details and measurements: `plans/LINE_UP_COST_PLAN.md`.
