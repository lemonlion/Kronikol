# BACK_LANDING_PLAN: the reader is returned to where they were

**Status:** COMPLETE. Green-lit in full 2026-12-28 ("Go with your recommendations and implement the plan in full"): R1 is
5.37.2, R2 is 5.42.1 and R3 is 5.45.4, and the log (section 11) has what building them changed. Written 2026-12-27 at the owner's
ask: "critically analyse #235, and if it has any validity to it, create a detailed well researched plan to fix the
underlying problem (which may be different from the proposed solution)". Covers #235 ("`BackForwardRestoreTests.R16` fails now and then in WebKit: Back lands
128.5 px from where the scenario stood"). Measured on main at 16559d9f (5.35.2), and line numbers hold there. NAV is
`src/Kronikol/Reports/report-navigation-script.js`, UH is `report-url-hash-function.js` and CSS is `stylesheets.css`
beside it. The probes, their raw output and the prototype are in `BACK_LANDING_PLAN.harness/` (Appendix A).

## 0. In short

- **The issue is valid, and it is a report bug, not the test's timing.** Back really lands off, for a Safari reader too.
  Reproduced with the fact's own steps in WebKit: 7 of 25 runs landed off, six of them by 128.5 px and one by 129, and
  stood exactly as far off half a second later (M2).
- **Neither of the issue's two guesses is the cause.** The restore does its job: it puts the scenario exactly where the
  entry says. The entry is wrong. It was written before the reader left, and the page had moved since.
- **The cause (F1).** The page notes where the reader is 150 ms after they stop scrolling, and again at each press. At a
  press it keeps the note it has if the scroll has not changed and the note is less than a second old (NAV L351). But an
  unchanged scroll is not an unchanged page. Here a scenario above the place went from 175 px to 46.5 px just after the
  note, and 175 - 46.5 = 128.5.
- **It is not only WebKit, and not only Back.**
  - Chromium and Firefox land 75 to 76 px off when what grows is hidden behind the report's sticky bar (F1, F8). R16's
    one recorded Firefox failure (`BACKGROUND_AS_WRITTEN_PLAN.md` L655) fits that.
  - Leaving by the browser's own Back or Forward takes no note at all (F2), and in Chromium and Firefox a reload right
    after a scroll loses the scroll altogether (F3).
- **What moved the page (F4).** A closed scenario is 46.5 px high and counts at 175 px until the browser first draws it.
  A report of 180 closed scenarios stands at 34,500 px where it is really 12,500, and what the reader is reading moves
  by up to 514 px at a time as they scroll through it, in every engine. One CSS rule ends that.
- **Three more faults of the landing itself, all as easy to meet:**
  - with scenarios open, the scenario a link lands on slides off the screen as the diagrams above it are drawn (F5);
  - with default settings, a reload from the middle of a tall diagram comes back to another scenario (F6);
  - a link to a scenario taller than the window lands with its title 435 to 449 px above the window (F7).
- **The fix: two patches.**
  - **R1, the saved place. Closes #235.** Every press reads the place from the page. So does leaving in any other way,
    and the place is written before the unload, which Chromium and Firefox keep over a reload. A closed scenario counts
    at its own height. 29 lines added and 16 removed, half of them comments.
  - **R2, the landing.** A landing is held until the reader moves, the height of the diagram it is in is saved with it,
    and a scenario is laid out before it is aimed at. 154 lines added and 44 removed, a quarter of them comments.
- **Prototyped and measured.** Both releases were built, with a fact for every fault, red on 5.35.2 and green on the
  prototype in the engines each applies to (section 5; what was run is in 5.4). The patches and facts are in the harness,
  ready to apply.
- **Two faults found and left out (section 4.5).** Chromium and Firefox keep still what the bar covers, not what shows
  below it (F8): one rule cures it and breaks three other things, so it needs work of its own. And Back between two rows
  of one outline names the first and leaves the second chosen (F10).
- **Questions for the owner (section 8).** Q1: two patches or one. Q2: F5 to F7 now, or as an issue of their own. Q3: a CI
  lane for the WebKit and Firefox rows, which CI has never run. Q4: report WebKit's part (F9) to WebKit. Q5: issues for
  F8 and F10.

## 1. The issue, read critically

| #235 says | Verdict | Why |
|---|---|---|
| R16 fails now and then in WebKit, 128.5 px off | **Right.** | Reproduced outside the test, at the same number (M2) |
| It may be the test's timing, or Back really landing off in Safari, so treat it as a possible report bug first | **Right to.** It is a report bug | A press within a second of the scroll stopping is how people click a link. With the press inside that second, 19 of 57 presses left a wrong place (M1) |
| Perhaps the restore reads the distance before the page has settled | **No.** | All seven runs that landed off had the same wrong entry, and landed exactly where it says. No wait in the restore helps |
| Perhaps the fact reads the landing too early | **No.** | It stands the same distance off 500 ms later, in all seven (M2) |
| Seen only locally, not in the 24 latest failed CI runs | **True, and it says nothing about the bug** | CI installs Chromium only (`ci.yml` L272, L278, L337), so the WebKit and Firefox rows are skipped there. The issue's evidence could only ever be local |
| WebKit anchors no scroll | **True up to Safari 26**, and not needed for the fault | Safari 27 anchors by default since 2026-09-14, and WebKit 27.2 saved a wrong place in 19 of 73 runs (M1) |
| Likelier on a busy machine | **Partly** | It needs WebKit still laying scenarios out at the note, and the press within a second of it. A machine busy enough to press later reads the place again and passes: 0 of 14 with the press 1.2 s after the note (M1). That is why the issue's counts vary so much |
| `863cf438` fixed one cause of the flake | **Yes** | The test's own link moved as it was clicked. What was left was the page's |

**What the issue proposes** is to find out which of the two it is. A plan that stopped at its two guesses would have made
the restore wait, or given the fact more patience. The first changes nothing, and the second hides a bug readers have.

## 2. What happens today

### 2.1 Where a place comes from, and where it goes

- **`capture`** (NAV L189-220) reads a place: the first element with an address below the bar's line, its distance `dy`
  from that line, and the page's scroll `y`.
- **`note`** (NAV L348-356) keeps it in the page's memory. It runs 150 ms after the last scroll event (L367-370), at
  each press (L371) and at each key (L372). It returns at once when the scroll is the same and the last note is under a
  second old (L351). That line came with 5.2.0 and has no reason beside it.
- **`leave`** (NAV L374-384) puts the last note into the entry being left. It reads the page again only if a scroll is
  still waiting for its note. `keep` (L763-769) does the same on `pagehide` and as the page is hidden.
- **`restore`** (NAV L252-273) finds the element and scrolls until it stands at `dy` again, then aims again for ten
  frames (`settle`, L226-250). A link's landing has the same ten frames (`jump_into_view`, UH L110-134).

### 2.2 What moves the page while its scroll holds still

- **Scenarios off the screen are not laid out** (`content-visibility: auto`, CSS L97). Until the browser first draws one
  it counts at `contain-intrinsic-size: auto 150px` (L98), which with its padding and border is 175 px. A closed one is
  really 46.5 px. The 150 came with the first `content-visibility` commit (a5c02663, 2.33.54), with no reason given.
- **Diagrams are drawn when they come within 200 px of the window** (`plantuml-browser-render-script.js` L2200-2209), by
  a worker. On a busy machine that took 2.8 to 4.8 s after a landing (M8), and each adds about a thousand pixels.
- **The browser's scroll anchoring** (Chromium, Firefox, Safari 27) keeps the first thing it finds in the scroller's
  *optimal viewing region*, which is the window less its `scroll-padding`
  ([CSS Scroll Anchoring](https://drafts.csswg.org/css-scroll-anchoring/), Chromium `scroll_anchor.cc` L357-360, Firefox
  `ScrollAnchorContainer.cpp` L660). The report keeps clear of its bar with a `scroll-margin-top` on every element
  instead (CSS L842 and seven more), which the anchoring does not read. So it keeps still what the bar covers, and
  whatever grows there pushes down everything the reader can see. Safari 26 and older anchor nothing.
- **WebKit applies a pending skip at any forced layout.** Its frame runs scroll events, animation frames, resize
  observations and only then draws or skips scenarios (`Page.cpp` L2694-2764). The size of a scenario drawn in one frame
  is remembered by the next frame's resize step (`Document.cpp` L11498, L11564). A script that reads any box in between
  makes WebKit skip the scenario again first (`Document.cpp` L3080, L13107-13124), and it is back at its placeholder.

### 2.3 The seconds of #235, as observed

One run of R16's steps in WebKit 26.4, from the browser's own `contentvisibilityautostatechange` events and the entries
the page wrote:

| After the scroll | What happens |
|---|---|
| +99 ms | Scenarios 39.2 and 39.3 are drawn, 175 to 46.5 px each, and so end above the window |
| +166 ms | The page's note reads boxes, which makes WebKit skip both again before it has remembered their size. The note says 39.3 stands at -94 |
| +194 ms | Both are drawn again. 39.3 now stands at -222 |
| +1,001 ms | The press. The scroll has not changed and the note is 835 ms old, so the page keeps it |
| Back | 39.3 is put at -94, exactly as the entry says, and everything stands 128.5 px too low |

A probe that reads boxes in every frame hides all of this, as the reads make WebKit draw and remember in one frame: 0 of
125 runs with one, against up to a third without. Whoever measures this again needs `--rec 0`.

### 2.4 Why CI has never shown it

`InEngineAsync` skips a row whose browser is not installed, and CI installs Chromium only. 30 theory rows and ten whole
facts of the end-to-end suite need Firefox or WebKit, and none has ever run in CI. They are reported as skipped, so a
fault only they can see leaves the run green (Q3).

## 3. The faults, measured

Browsers: Playwright 1.59's Chromium, Firefox 148 and WebKit 26.4, and WebKit 27.2 where it says so. Windows, on a
machine other work kept busy. "Forced" means the probe or fact made the page move on purpose.

| | Fault | Engines | Off, on 5.35.2 | On the prototype |
|---|---|---|---|---|
| **F1** | At a press, a note is kept because the scroll has not changed | WebKit 26.4 and 27.2 by themselves; all three when forced | 128 px in 19 of 57 and 19 of 73 runs; 75 to 76 px forced | 0 of 53; 0 px |
| **F2** | Leaving by the browser's own Back or Forward takes no note | all three | 75 to 76 px forced; 499 px in WebKit unforced | 0 to 1 px |
| **F3** | A reload right after a scroll loses it | Chromium, Firefox | the whole scroll: back at the top, 1,200 and 1,500 px | 0 px |
| **F4** | A closed scenario counts at 175 px until it is drawn | all three | what is read moves 2,700 to 3,400 px in 28 screens, 514 px at most | 18 to 35 px, 4 at most |
| **F5** | A landing is aimed for ten frames, and the diagrams come seconds later | all three, scenarios open | a link's title 1,468 and 2,326 px lower (Firefox, Chromium); a reload 855 to 2,840 px off | the title never moves |
| **F6** | A page loaded again from inside a tall diagram lands elsewhere | all three, default settings | scenario 03 came back as one of 12 to 19 | right in 36 of 36 |
| **F7** | A link to a scenario taller than the window, not drawn yet, is centred | all three, default settings | its title 435 to 449 px above a 700 px window, 697 to 718 above a 1,080 px one | below the bar |
| **F8** | The browser keeps still what the bar covers, and Chromium's Page Down passes lines by behind it | Chromium and Firefox; Chromium | 75 to 103 px; 44 px unseen at each Page Down of a 700 px window | as it was: left out (4.5) |
| **F9** | WebKit forgets the size of a scenario it has drawn | WebKit 26.4 and 27.2 | 6 and 8 of about 145, on a bare page with none of the report's code | WebKit's, not fixed here |
| **F10** | Back between two rows of one outline: the address names the first row and the second stays chosen | all three by the code; tried in Chromium | the wrong row | as it was: left out (4.5) |
| **F11** | A scenario closed while it is off the screen (Collapse all) keeps the height it had open. Found while R1 was built | Chromium, Firefox until it is drawn; WebKit 26.4 and 27.2 on the screen too, its title and blank space, or blank alone | a page of 25,167 px where it is 12,543; what is read moves 142 to 151 px | not in the prototype: R3 (4.6) |
| **F12** | In the gap between two features the place is kept by the top of the whole list. Found by R1's fact R25 | all three by the code; tried in Chromium | whatever changed height above since: 56 px forced | 0 px (P11) |
| **F13** | A place at a fraction of a pixel is put back a pixel further up. Found by R19 on CI, while R2 was built | WebKit, which scrolls by whole pixels and cuts off what is over | a pixel at each reload: 894 to 888 px in six | 0 px (P17) |
| **F14** | A link's scenario, left before the diagrams above it are drawn, is pushed off the screen on the way back: the place was kept by the scenario above, under the bar. Found by trying the rules no fact held (5.4), while R2 was built | all three | 1,477 px, and 1,934 in another report; the prototype did the same | 0 px (P18) |
| **F15** | A reload near the end of the page comes back low: until the diagrams are drawn again the page ends above the place. Found by a fact for the status line's rule (P10), while R2 was built | all three | 187, 186 and 96 px | 0 px (P6, P10) |

- **M1, the issue's steps up to the press** (`r16.js --rec 0 --short 1 --still 250`, WebKit 26.4, the press 0.7 to 1 s
  after the note).

  | Page | Wrong places saved |
  |---|---|
  | 5.35.2 | 19 of 57, each off by 128.3 px |
  | 5.35.2 with the closed scenario's height alone (F4) | 0 of 58 |
  | The saving fix alone, without F4 (P1's first form, section 11) | 0 of 53 |
  | 5.35.2 in WebKit 27.2 | 19 of 73, off by 127.8 to 128.3 px |

  Each half of R1 stops the issue's flow alone. F4 takes away this movement, and F1's fix covers every other one. With
  the fact's own longer wait the released page saved a wrong place in 16 of 147 runs, Chromium in 0 of 57 and Firefox in
  0 of 38.
- **M2, the whole of it, nothing recording** (`r16.js --rec 0 --still 250`). 5.35.2: 7 of 25 landed off, by 128.5 px six
  times and 129 once, the same 500 ms later, every time with 39.3 saved at -94 (once -93). Prototype: 0 of 24 in its first form, 0 of 28 in its last.
- **M3, which last write of the entry is there** (`unload.js`, three reloads and two returns each):

  | Written in | after a reload | after a return by Back |
  |---|---|---|
  | `beforeunload` | all three engines | all three |
  | `pagehide`, or as the page is hidden | WebKit only | all three |

- **M4, F2's premise** (`facts.js`). At `popstate` for Back or Forward the page still stands where the reader left it, in
  all three. After a fragment link the browser followed itself, WebKit and Firefox have already scrolled and Chromium has
  not, so there a fresh reading would be wrong.
- **M5, F4** (`rows.js`, 180 closed scenarios in open features, 28 screens down and up):

  | | page as loaded (really about 12,530) | moved while read | at most |
  |---|---|---|---|
  | Chromium, 150 px / a row | 34,516 / 12,457 | 2,741 / 32 px | 514 / 4 px |
  | Firefox | 33,776 / 12,491 | 2,718 / 18 px | 386 / 4 px |
  | WebKit | 34,516 / 12,457 | 3,376 / 35 px | 292 / 4 px |

  A closed scenario's content is 21.5 px in every report tried at 1,280 px wide, 22.5 with a history mark, and 42.5 to
  43 where its title takes two lines on a phone (`closed.js`, ten reports).
- **M6, F5** (`land.js`, 24 open scenarios with a diagram each; the title's painted position over time):

  | | Chromium | Firefox | WebKit |
  |---|---|---|---|
  | a link, 5.35.2 | 298 > 1,766 > 2,624 | 298 > 1,766 | 297, held (see below) |
  | a reload or a return, 5.35.2 | -1,843 | -2,840 | -855 |
  | a link, prototype | 298 | 298 | 297 |
  | a reload or a return, prototype | 0 | 0 | 0 |

  WebKit held the link's landing because its ten frames took over 31 s on this machine, so the diagrams came inside them
  (`aims.js`). Ten frames is a count, not a time: on a fast machine they are over before the first diagram.
- **M7, F7** (`aims.js`, a scenario of sixty steps). The page chooses "from the top" or "centred" by the target's height
  (UH L107), and one never drawn answers 175. Chromium lays it out inside `scrollIntoView` and centres its real 1,715 px;
  Firefox and WebKit centre 175 px and then, a frame later, the real height. 5.2.0 meant to keep the title in view, and
  its fact (R15) has the scenario drawn before it follows the link.
- **M8, F6** (`tall.js`, a reload and a return at 25, 50 and 85% of a diagram of 1,563 to 2,563 px, whole and in parts).
  The entry names the diagram's box and how far above the line it starts. Loaded again, the box is a few lines tall, so
  the place is where the next scenarios are. They come into view, the diagram does not, and it is never drawn. 5.35.2 is
  wrong at 50 and 85% in every engine, at 25% in WebKit too, and everywhere for diagrams in parts, whose
  `#puml-N-frag-K` address does not exist on a page just loaded. The prototype is right in all 36, the text read within
  1 px.
- **M9, F8** (`press.js`, `paging.js`). A `scroll-padding-top` of the bar's height, alone, on 5.35.2's scripts, takes the
  forced 75 px of Chromium to 1 and Firefox's 76 to 0. Page Down in a 700 px window moves Chromium 612 px where 568 show
  below the bar, and 497 with the padding. Firefox and WebKit already allow for the bar.
- **M10, what R1 costs** (`cost.js`, 2,000 scenarios, Chromium, the median of a key press on 5.35.2 and on the
  prototype). Where the page has changed since the last press, 1.4 and 1.6 ms, most of it the layout the browser owes
  anyway. Where it has not, 0 and 0.2 ms.
- **M11, what F4's rule costs** (`loadcost.js`, 2,000 closed scenarios, features open). Nothing; it saves work, as the
  scenarios no longer shrink in rounds. Ten frames after a jump into the middle: Chromium 216 to 182 ms, Firefox 347 to
  247 ms, WebKit 2,750 to 764 ms. Long tasks at load in Chromium 1,201 to 1,073 ms.

## 4. Design

### 4.1 R1, the saved place

- **P1. A press reads the page.** `note` loses its skip: every press, key and stop reads the place. There is no time in
  it and nothing to go stale. It costs 0.2 ms a press on 2,000 scenarios (M10).
- **P2. Leaving without a press reads it too.** The browser's Back or Forward to an entry of the page's own, and the page
  going away or out of sight, read the place there and then: the page still stands as the reader left it (M4). Not on a
  fragment the browser followed itself, where it may have scrolled already.
- **P3. Leaving by a press does not read it again.** The press has read it, and by the time the entry is left what was
  pressed may have changed the page: a filter hides scenarios first and adds its entry after. 5.35.2 reads it again
  whenever a scroll is waiting for its note, and keeps the filtered page's place for the page before the filter (R23, found
  while checking P1), or, where an address was typed in, the place the browser has just gone to (R32).
- **P4. The place is written before the unload as well** (`beforeunload` beside `pagehide`), as the only write a reload
  keeps in all three engines (M3). Safari on iOS has no `beforeunload` ([WebKit bug
  219102](https://webkit.org/b/219102)); there `pagehide` does it, and WebKit keeps that one over a reload. Neither
  listener covers every browser alone. The handler asks nothing, so no prompt shows. It does not keep the page out of the
  back/forward cache: [web.dev](https://web.dev/articles/bfcache) says so for today's browsers, and Firefox's
  `docshell.shistory.bfcache.ship_allow_beforeunload_listeners` is true.
- **P5 left R1 for R3 on 2026-12-28 (4.6).** With closed scenarios at their real height, Expand all in Safari would move the
  page by 129 px for every scenario above the reader, and a page just loaded can be too short for the place it is to
  return to. R3 answers the first and R2 the second.
- **P11. What holds the features is no place (F12).** A point in the 14 px between two features belongs to the list itself,
  and the list's top is above every feature, so such a place moved by whatever changed height above it. In a list of closed
  features that is about one position in five. `capture` goes on to the feature further down, and falls back on the list only
  where there is none. A rule's title is kept by the rule for the same reason: it has no id, and went by its feature's top.
- **P14. Under a layer nothing is read.** The search's dialog makes the page behind it inert, no point of it answers, and
  each reading asked sixty points before it gave up. With P1 that was 68 to 79 ms at every key typed there on 2,000 open
  scenarios, where 5.37.0 paid it once a second. The layer's entry has the place it was opened at. Nor is anything read in a
  frame its page hides, which has no size.
- **P15. A click, and a control's change, read the page again if it has scrolled since the press.** A page still gliding from
  the wheel has: the press read the place, the glide went on, and `leave` read again after the filter had changed the page
  (299 px off in Firefox with a real wheel). Read as the click comes, before anything has handled it, it is right.
- **P16. A page still being put back has the place it is being put back to.** A second reload in those frames would save
  wherever the page stood so far.

In code: NAV's `address`, `capture`, `note`, the listeners round it, `leave`, `layer`, the `popstate` handler and `keep`. The
prototype's patch, without P11 and P14 to P16 and with P5, is `prototype/r1-the-saved-place.patch`.

### 4.2 R2, the landing

- **P6. A landing is held until the reader moves.** `hold_landing(el, top, over)` in UH takes the element landed on and
  how far down the window it stands. A `ResizeObserver` on the body puts it back whenever anything changes height, after
  the layout and before the paint, so the reader sees it stand still.
  - The browser's own anchoring is off meanwhile (`overflow-anchor: none` on the root). It anchors on what is at the top
    of the window, often the very diagram that grows. Of two diagrams drawn at once it makes up for one, its scroll is
    taken for the reader's, and the other pushes the place away (R34, 2,954 px in Chromium).
  - **Let go** at the reader's first wheel, touch move, key, press or click, at any other landing, and at any scroll the
    page did not make: find in page, a dragged scrollbar, a screen reader.
  - **Two scrolls are the browser's own, and are undone.** One is the page growing too short for where it stood, known by a
    scroll up with another page height, where the page stood at its end before it or does after it. By its end now alone it
    was not enough: WebKit lays out a shorter page and a taller one in one frame, and says that it scrolled in the next (R40).
    The other is an address that names an element of the page: `#scenario-<slug>`, which a failure cluster's link and a
    scenario's link button write, is the scenario's own id, so the browser scrolls to it as the page loads, after the page
    has put the reader where they were. At such an address a scroll that no wheel, key or press announced is therefore
    undone in a landing's first ten frames, rather than taken for the reader's. (`#sid-` addresses name no element, and
    there it is taken for theirs. The prototype undid it at every address, and R3's Expand all was scrolled back 8,225 px.)
  - **The zoom keeps no place of its own meanwhile.** A diagram drawn in parts of different widths is brought to one zoom
    level as its parts are first drawn, and the zoom's own place keeping then moved the page from under the landing.
    `placeBefore` answers null while a landing is held. Whoever keeps a place itself has the browser's anchoring off, a landing,
    a zoom and the filter box as it opens, and the three are counted together (`window._anchoringHeld`): the last gives it back.
  - **The way to a search match** lets go of the landing before it zooms small words to be read, as the zoom has to keep them where
    they are, and then holds the diagram and not the mark's own outline, which goes as the marks are drawn again. Words of a note
    taller than the window are brought to the middle across the picture too, where it is wider than its box: older than R2, that one.
  - It replaces both ten-frame loops. `settle` stays, as what ends an arrival.
- **P7. What holds the target is laid out before anything is aimed.** `lay_out(el)` sets `content-visibility: visible` on
  the skipped scenario and gives it back when the landing is let go: two frames on. Not in the press that lets it go, as the
  browser skips the scenario for the rest of that event, and whatever asks what is under the pointer (the zoom's first
  notch) is told the scenario. And not before the browser has noted the height the scenario has by then, or it counts at an
  earlier one, and the page goes up by the difference (R42). "From the top or centred" is then asked of the real height (F7), and a place deep in a scenario is on the screen together with its scenario, so its diagram is drawn (F6).
- **P8. A place inside a drawn diagram saves the diagram's height.** The entry gains `tall: [[box id, height], ...]`, for
  the drawn diagrams of its scenario that start above the line. A page loaded again gives an undrawn box that height
  until it is drawn, however long that is, and a box still waiting counts as drawn, so a second reload keeps it. A diagram that comes back at
  another height, because its settings are the page's again, is left as far down as it was, in proportion.
- **P9. A diagram's part is no address.** Parts are made as a diagram is drawn; its box is what a loaded page has.
- **P10. The status line is no anchor** (`overflow-anchor: none` on the hidden `.kron-nav-status` at the end of the body).
  Chromium looks for positioned elements apart from the rest, and took this one though the root says there are to be no
  anchors: with the page's end in the window it moved by the whole of a diagram drawn above, which let the landing go. On the
  element itself, so it holds for the zoom's and the filter box's hold of the anchoring as well.
- **P17. A place is kept to a hundredth of a pixel (F13),** where it was rounded to a whole one, and `scroll_page_to` adds a
  hair to each height it goes to, so one that comes out at 893.999 is 894 in WebKit too. The other browsers go to the nearest
  their screen has. The heights of P8 are kept as finely.
- **P18. A place the page still holds is the place (F14).** `capture()` starts from the element a landing holds, or the
  scenario it is in where it has no address of its own, and asks what is under the bar only when none is held. A press saves the place
  before it lets the landing go, as the page listens for it first. It is saved where it is held, not where it stands: a
  diagram inserted a moment before has pushed it down, and the page makes up for that in the next frame (seen in WebKit 27.2,
  1,001 px).

- **P19. In a lower window a place stands as far down it as it did.** A short scenario lands in the middle, and held at that
  height as a phone is turned on its side, its title was at the very end of the window (378 px of 390). `in_this_window` takes
  the share of what shows below the bar, and gives the old height back with the old window. The place of something held carries
  the window's height (`h`) for the same: Forward after the phone was turned.
- **P20. The top of the page is the top.** There the first thing with an address is the first feature, half a window down. Held to
  it, the page scrolled down by whatever came to stand above it: 200 px where the header grew that much after a reload. A place
  saved at the top is a scroll to the top, and nothing is held. A held place counts at where the page would stand, not where it
  does: a short report, loaded again, cannot scroll until its diagram is drawn, and a second reload then is not at the top (R46).

In code: UH (`lay_out`, `hold_landing`, `let_go_of_landing`, `jump_into_view`, `in_this_window`, `reveal_url_anchor`), NAV (`address`,
`capture`, `drawnAbove`, `reserve`, `restore`, `settle`, `arrive`), `report-search-hit-script.js`
(`centre`, `drawnNow`, `flowPlace`), `report-features-tools-script.js` (`openRow`), `context-menu-script.js`
(`placeBefore`, `holdScrollAnchoring`) and `report-export-function.js` (`export_undrawn`: a height this page holds a
diagram at stays out of the export, where it stayed for good). The patch is `prototype/r2-the-landing.patch`, on top of
R1's.

**It does not meet 5.34.2's keeper.** `kronikol_readingPlace` keeps the text in the middle of the window across the
redraws a control starts; this keeps a landing until the reader does anything. A control's press lets the landing go
before the control runs. The filter box also switches the root's anchoring off for a moment, and every way into it starts
with a press or Escape. The search's way to a match lets the landing go before it scrolls on.

### 4.3 What changes for a reader

- Back, Forward, a reload and a return bring the page back to what was on the screen, in every engine, however soon after
  a scroll and whatever was still being drawn.
- A list of closed scenarios stands at its height from the start: the scrollbar means what it says, and the list no
  longer contracts as it is scrolled.
- A link to a scenario shows its title and keeps it there while the page fills in around it.
- **What stays as it is.**
  - Safari 26 and older anchor nothing once the reader has moved, so a diagram drawn above still pushes the page down
    there.
  - In Chromium and Firefox a scenario that grows behind the bar still does (F8). Back lands right all the same.
  - Undrawn diagrams inside the window still push what is below them as they are drawn, in every engine: seen in Firefox
    on the released page, 1,934 to 6,966 px in 3 of 35 steps up a report just jumped into.

### 4.4 Alternatives

- **Make the fact wait longer, or allow more.** It hides a fault readers have. Rejected.
- **Restore again once the page has settled.** The entry is wrong, so it settles in the wrong place. Rejected.
- **A shorter limit than a second.** Fewer wrong places, never none. Rejected.
- **Keep the note when what it names still stands where it says.** The prototype's first form. It saves 0.2 ms
  a press, and needs a second rule for what "still stands" means, which would miss a diagram's height
  changing under a place that does not move. Rejected for P1.
- **F4's rule alone.** It ends the issue's flake (M1), and a diagram finishing above the reader would still do it.
- **Turn `content-visibility` off.** Opening a report of 196 scenarios with their diagrams is what it was added for.
- **The page anchors its own scroll everywhere, always.** It would give Safari 26 and older what the others have (8.5% of
  global use on iOS and 2.0% on macOS, caniuse 2026-12-17, and falling). It means writing the scroll during a reader's
  own, which stops momentum on iOS, and a third keeper beside the zoom's and the toggles'. Not worth it for a shrinking
  share.
- **Extend 5.34.2's keeper to landings.** It keeps a drawn text in the middle of the window across the page's own
  redraws. A landing has a known element, often no drawn text yet, and is moved by layout as much as by redraws.
- **Wait for F9 to be fixed in WebKit.** Safari 27.2 has it still, and F1 to F3 do not need it.

### 4.5 F8 and F10, found and left out

**F8.** One rule cures it: `:root { scroll-padding-top: var(--kron-nav-h, 0px) }`, with the eight scroll margins cut down
to the 12 px gap they add. The browser then anchors on what shows below the bar, and Page Down passes nothing by (M9). It was
part of R2 until the whole end-to-end suite ran on it:

- **5.34.2's keeper loses the reader's place** when a second toggle comes while the first still draws: 341 px off in 7
  runs of 7, where the released scripts pass 4 of 4. The browser now makes up for the growth the keeper has just made up
  for, the page moves twice, and the keeper takes that for the reader scrolling away.
- **Tab between the bar's own controls scrolls the page**, from 576 to 81 px. A control inside the bar stands in the
  padding, so the browser takes it for covered and scrolls to it.
- **The filter box opened in the pinned bar** changes the bar's height and with it the padding, and the page goes to the
  top of the report.

So a fix has to settle who keeps the place while the page redraws, take the padding off while the focus is in the bar,
and leave the filter box's own place keeping alone. Neither #235 nor R2 needs it (Q5). The rule, its two facts and the
numbers are in the harness (`prototype/f8-scroll-padding.patch`), for whoever takes it.

**F10.** `arrive` chooses an outline's row again only when a page loads (NAV L585). Going Back from one row to another of
the same outline puts the page back and leaves the second row chosen, under the first one's address (`rows2.js`). It is
about which row shows, not where the page stands, and choosing a row writes the address, so a fix needs its own look at
the entries.

### 4.6 R3, the height of closed scenarios

F11 is what is left of F4: a scenario that has been drawn is remembered at the height it had then, and closing it off the
screen changes nothing the browser looks at. WebKit does worse. It leaves the closed contents laid out as they were, so the
row stands at its open height on the screen too, a title and a thousand pixels of nothing where there was a diagram. That
much is WebKit's own, shows on a bare page (`bare-close.js`), and is fixed in its main branch
([321501](https://webkit.org/b/321501), merged 2026-11-28, and the painting in [319536](https://webkit.org/b/319536), merged
2026-12-24): today's preview build (2417) draws such a row right, and no Safari out has it.

- **P5, from R1. A closed scenario counts at its title's line** until it is drawn:
  `.scenario:not([open]) { contain-intrinsic-size: auto calc(var(--kron-fs-body) * 1.5) }`. That is the row's own font
  size and line height, so a theme's type size carries over. An open one stays at 150 px: how tall it is, no one can say
  beforehand. On a phone (480 px and less) it counts at two lines, as most titles take two there. Up a list never seen, every 300 px
  scrolled moved it by 97 more at one line and by 2 at two, through titles of 37 and of 57 letters (161 released), and by 194 and
  75 through titles of 75, which take three (135 to 147 released).
- **P12. Scenarios the page closes all at once are laid out for real, once** (`closed_at_once` in UH, called by the Features
  tools' Collapse all and by the filter as it closes what it opened). A class on each card, with `content-visibility: visible`,
  and in Safari a `display` that differs from the open one's, which is what makes it lay the row out again
  (`@supports (-webkit-hyphens: none)`, true there and in neither of the others). A `ResizeObserver` takes the class off in the
  frame after the card has been laid out, by when the browser has noted the height it closed at. For most that is the next
  frame. One in a closed feature, or hidden by the filters or behind another tab, is laid out only once it shows, and the
  observer hears of it then; it is told of a hidden one too, with no height, which does not count.
  - **Its first form was a class on the root for good.** It gave the right heights, and the review found what it cost: with
    diagrams drawn, Expand all after it took eight times as long (the change of `display` rebuilds each scenario's layout), and
    on 2,000 scenarios every action after an emptied filter up to three times.
  - **Only those the browser has laid out before,** as it has noted a height of no other. It says so of each with
    `contentvisibilityautostatechange`; on a report scrolled through for twelve screens it had said it of 62 to 66 of 180, and every one
    of the 45 to 50 that went on counting at their open height was among them, in three engines (`cvevents.js`). With all 2,000 laid
    out again Collapse all took 268 to 417 ms, and 53 to 56 so.
  - **An export goes without the class,** which one in a closed feature still carries: its browser remembers no height, and
    nothing there would take it off.
  - **Making the browser forget the old height cannot be done** (tried: the placeholder without `auto` for two frames, `heights.js`).
    Chromium and Firefox went on counting 25,617 and 25,352 px where the page is 12,543. With `content-visibility: auto` a
    placeholder computes to `auto` whatever the stylesheet says, in three engines, so the height the browser has noted goes first.
- **P21. Scenarios the page opens all at once count at the height they had open** (`opened_at_once`, called by Expand all). By then
  the browser has noted what each stands at closed, as P12 sees to it, and would count them all at that: the page at half its
  height, End 756 to 3,630 px short of it, Page Up past a window unread. Until it lays one out each gets a `min-height`, which no
  noted height goes before: what it had when it was last open, or where the page has not seen it so the placeholder of one never
  seen. The page notes those heights for as long as a scenario is laid out, with a `ResizeObserver`: by the time everything closes one
  can be hidden by the filters, or in a closed feature, and has none to ask for. One that was near the window for a frame alone is
  asked as the browser skips it.
  - **Not a card on the screen,** which is laid out as it is. The page asks the browser which those are (`checkVisibility` on what is
    in the card), as what it has been told is a frame old, and nothing at all of cards in a feature that was closed over them.
  - **One the page has only just closed counts as off the screen:** it is laid out by P12 wherever it stands, and on a page that
    stalls Expand all can come before that is over (2 runs of 32 in WebKit, a busy machine, 13,299 px of 26,150).
  - **An `IntersectionObserver` takes the height off as well,** beside the browser's word that it has laid a card out. That word does
    not come for one in sight all the while, nor in Chromium for one it skips and lays out again at once: a mark stayed on one in
    some 200 random steps. A new observer for each press: the last one still had to say which cards the closed list had brought on
    the screen, and three lost their height (`quick.js`, every second round). And not before the browser has the card laid out, a
    frame after it is on the screen: till then it counted at its closed height, the page shrank under the End key, and it stopped
    225 to 1,851 px short of the end (`endjump.js`).
  - **Not in a browser that says nothing of what it lays out** (Safari 17, Firefox 124), where it would stay on; not on paper, where
    each is laid out and would have room under it; not in an export.
- **Not from the start, for every closed scenario.** It would do away with F4's placeholder too, and rows would stand at
  their exact height with no memory needed. On 2,000 closed scenarios it costs 100 to 250 ms at each action that lays the
  page out (opening the features 161 to 407 ms, the theme 58 to 193, emptying the filter 89 to 321; `controls.js`, Chromium,
  a busy machine), which is what `content-visibility` was added to save.
- **P13. The four buttons keep the reader's place** (`keepRead`). With the heights right, the page shrinks to a tenth of its
  height at once and the browser would leave the reader at its end. What is read is the card at the first line under the bar, and
  it stays where it is; where it closes with its title above the window, the title comes up under the bar, by the page's own
  scroll. `scrollIntoView`, which brings a link's target, goes on to the page a report is framed in: it went down to the frame, and
  a title was under the pointer in place of the button.
  - **It asks the page what is at that point**, with `elementFromPoint`, and measures that card and what holds it. The first form
    went through every card for the first title below the bar. Each title read in a scenario the browser skips had it laid out, 22 s
    of them at the end of 2,000 scenarios, and a title in a closed feature has a box as well, so with the features closed it kept
    a scenario no one could see, and the reader was thrown 7,500 to 13,900 px.
  - **A line down, not the first pixel:** the last pixels of a feature that ends under the bar are read by no one, and kept its
    title rather than the next. Nor is the border a feature ends with, where that is the line, or a closed card whose title the
    bar covers: kept, it opened there and pushed the first title on the screen off it. By the title's words, which in a feature start
    11 px further down their row than in a scenario.
  - **At the top of the page nothing is kept:** nothing above it folds, and the top is the top, as in P20.

## 5. Facts

### 5.1 R1

All in `BackForwardRestoreTests` unless said. Each also runs in Firefox and WebKit where it says "three engines".

| Fact | Pins | On 5.35.2 |
|---|---|---|
| R17, Back after the page moved under a still scroll (three engines) | P1 | -76, -75, -76 px |
| R18, the browser's own Back, then Forward (three engines) | P2 | -76, -75, -76 px |
| R22, a reload while the page still scrolls (three engines) | P4 | 1,200 px, back at the top, in Chromium (13 runs of 13) and Firefox; green in WebKit, as M3 says |
| R23, Back from a filter used right after a scroll | P3 | -1,249 px |
| R25, a reload after the page moved under a still scroll (three engines), and the same with the bar's foot between two features | P2 as the page goes; P11 | -46 px in all three; -56 px |
| R26, a click no press announced, right after a scroll, as a screen reader sends it | P15 | green, a guard |
| R27, typing in the search's dialog asks for no point of the page; a reload with it open returns to the place | P14 | 54 points asked, one reading |
| R28, Back from a filter pressed while the page glides | P15 | 480 px |
| R29, a reload while the last one still puts the page back (Chromium; in all three from R2, which holds the place past the first frames) | P16 | green in Chromium, which loses what a page writes as it goes; 198 px in Firefox and WebKit |
| R30, a place at a rule's title | P11 | 120 px |
| R31, a report in a frame its page hides (Chromium, Firefox) | P14 | green, a guard on what R1 reads |
| R32, Back from an address typed in while the page still scrolls (three engines) | P3: `leave` reads nothing where a fragment has scrolled the page | -20,410 px in Firefox, -20,773 px in WebKit; green in Chromium |
| `BackForwardLayerTests.L1`, changed | where the image stood on the screen, not how far the page was scrolled | green |

R17 and R18 make the page move with padding on the feature, a change no browser anchors over, and a premise in the fact
checks that the page moved and the scroll did not.

R16 passes on R1 in every run tried, and needs no change until R3.

### 5.2 R2

| Fact | Pins | On 5.35.2 |
|---|---|---|
| R19, a reload, two reloads or another page, from 70% down a tall diagram: whole, in parts, in wide parts of different widths (9 rows) | P7, P8, P9, P6's zoom rule | the diagram never drawn in any row |
| R20, a link's scenario stays where the link put it while the open diagrams above are drawn (three engines) | P6; and that the reader's first press moves nothing (P7) | 2,954 px in Chromium, 1,477 in Firefox; in WebKit its ten frames held it on this machine (M6) |
| R24, a reload at `#scenario-<slug>`, and that such a link lands where the same scenario's `#sid-` does (three engines) | P6's first ten frames | 1,355 px in WebKit; green in Chromium and Firefox. The prototype's first form failed it by 217 px in Chromium and WebKit |
| R21, a reader who moves on is not brought back (the wheel; a scroll no script made; a script's, in the first frames at a `#sid-` address), nor is a page whose landing shows no more moved | P6's letting go | green, a guard |
| R33, reload after reload the page stands where it stood (three engines) | P17 | 3 px after three in WebKit; green in Chromium and Firefox |
| R34, a link's scenario left before the diagrams above it were drawn is there on the way back (Back in three engines; the one above growing at the very press; a reload) | P18 | 1,477 px in Chromium and Firefox, 1,343 in WebKit |
| R35, the room of the diagram the reader was in is kept until it is drawn again: over two reloads, and two minutes on | P8 | 1,028 px |
| R36, whatever brought the reader there the place is held: a link among diagrams that are zoomed as they are drawn, a row of the Summary, a match in an error taller than the window, a match left by a tab and come back to by the other | P6, P18 | 1,477 px, or the scenario above gone from the window |
| R37, the scenario opened above a landing opens where the reader pressed it (a click, the keyboard) | P6's letting go | green, a guard |
| R38, a diagram drawn again at another height is left as far down it as it was | P8's proportion | never drawn |
| R39, a reload near the end of the page (three engines) | F15: P6, P10 | 187, 186, 96 px |
| R40, a page grown too short for a moment, and longer again at once or 300 ms later (three engines) | P6, the browser's own scroll | 363 and 82 px in WebKit, 81 in Chromium; green in Firefox |
| R41, a reader who goes up from the end of the page: an address typed in, a scroll no script made | P6's letting go | green, a guard |
| R42, a reader who scrolls on in the frame a diagram is drawn (three engines) | P7's two frames | green, a guard |
| R43, a reload 6,000 px down a scenario of 300 steps (three engines) | P7 on the way back | 1,636 px in Chromium, 1,763 in WebKit; in Firefox the step had its place, and other scenarios were shown there |
| R44, a phone turned on its side after a link, and between Back and Forward (Chromium, WebKit) | P19 | green, a guard: nothing is held, and the browser keeps the title in the window |
| R45, a reader at the top of the page is returned to the top: the header grows after the reload, a phone is turned | P20 | green, a guard |
| R46, two reloads of a report shorter than the window until its diagram is drawn | P20 | 250 px |
| R47, a landing let go, or the filter box opened, in the middle of a zoom leaves the browser's anchoring off | P6 | the box red, as it counted no one else |
| `SearchHitTests.The_words_of_a_note_taller_than_the_window_are_on_the_screen`: drawn small, and zoomed by the reader | P6 | green; 2,071 px across a window of 1,280 |
| `SearchHitTests.A_match_stays_where_it_was_brought_once_its_marks_are_drawn_again` | P6 | green, a guard |
| `StableIdDeepLinkTests.A_sid_link_far_down_to_a_scenario_taller_than_the_window_lands_on_its_title` (three engines) | P7 | -697, -717, -717 px |
| `ExportFilteredHtmlRenderingTests.A_height_the_page_holds_a_diagram_at_stays_out_of_the_export` | the export's reset | red |
| `DeepLinkReportTests.Report_expands_scenario_from_hash_on_load`, changed | the height is asked after `lay_out` | red |
| `Back_returns_to_the_diagram_it_left_after_a_diagram_above_it_draws`, its premise changed | it placed the page by the bar's foot before the bar was pinned, and passed on the old drift | |

### 5.2b R3

All in `ClosedScenarioHeightTests` unless said.

| Fact | Pins | On 5.37.2 |
|---|---|---|
| What is being read holds still as the closed scenarios round it are drawn (three engines) | P5 | 257 px; 128 in Firefox and WebKit |
| Scenarios closed all at once stand at their title's height and show it: in open features, in closed ones, hidden by the filter (seven rows), and are the browser's to skip again | P12 | 75 px too tall each; in WebKit no title |
| The scenario a filter opened stands at its title's height once the filter is emptied | P12 | too tall |
| Collapse all brings the title of what is being read under the bar (three engines) | P13 | 102 to 110 px above it |
| Collapse all takes the last pixels of a feature for the end of it | P13 | -138 px |
| Expand all keeps the first title below the bar where it is: in open features and closed ones (seven rows) | P13 | 418 to 18,804 px, gone from the window; green in one row of WebKit |
| The fold buttons measure what is at the bar and not every card above it | P13 | no box is asked for |
| Only the scenarios the browser has laid out are laid out again, the one a link opened among them (three engines) | P12 | nothing is |
| At the top of the page the fold buttons keep the top, also as the header grows after | P13 | green, a guard |
| A closed scenario counts at one line of its title, and at two on a phone | P5 | red |
| Scenarios opened again all at once count at the height they had open, the End key ends at the end, and reading up from there holds still (three engines) | P21 | green; 12,994 to 13,405 px of 26,068 to 26,184 with P12 alone |
| The same where a filter hid them as all closed (Chromium, WebKit), and where their features were closed in between | P21 | green; 35,300 px as first built |
| The same right after they were closed, and none on the screen keeps it (three engines) | P21 | green |
| Opened for the first time, after the closed list was read, they count as ones never seen; each has its own height once it is laid out, and none on paper | P21 | half the height |
| One on the screen as all close has its height when all open again; a browser that does not say what it lays out is left to its own count | P21 | green |
| Collapse all in a frame leaves the page round it where it is (three engines; scenarios, features) | P13 | green; 100 to 260 px as first built |
| Expand all keeps the first title that can be read (the bar covers the one before it, or does not; scenarios, features), and does not take the line under a feature for what is read | P13 | red |
| `HeadersDetailsInterferenceReportTests`, the rule's own | P5 | red |
| `ExportFilteredHtmlRenderingTests.What_the_page_is_still_to_lay_out_is_not_marked_in_the_export` (closed, opened) | P12, P21 | no such mark |
| R16, with its scenarios opened too, as closed ones no longer shift the page | | green |

### 5.3 Proofs to run at each release

- **Browsers.** Every row above on the release build in the three engines, locally, and in CI if Q3 is yes.
- **The issue's flow**, `r16.js --rec 0 --still 250` in WebKit for four minutes: no landing off.
- **Mutations.** Each must turn a fact red:

  | Mutation | Fact |
  |---|---|
  | the skip put back in `note` | R17 |
  | `asLeft` ignored on `popstate`; in `keep` | R18; R22 |
  | `leave` reads again whenever a scroll is waiting | R23 |
  | the `beforeunload` listener dropped | R22 in Chromium and Firefox |
  | the closed scenario's height dropped | the closed scenarios fact |
  | `hold_landing` returns at once | R20 |
  | the wheel, or the foreign scroll, no longer lets go | R21, one row each |
  | `lay_out` does nothing; `restore` does not call it | the tall link; R43 |
  | `tall` not saved; not reserved; a reserved box not counted as drawn; the room given up with time, or never | R19; R35, each |
  | a diagram at another height left as many pixels down | R38 |
  | a part keeps its address | R19 in parts |
  | the browser's own scroll taken for the reader's from the first frame | R24 |
  | the zoom keeps its place during a landing | R19 in wide parts |
  | a place kept to a whole pixel; no hair on top | R33 in WebKit, each |
  | what is under the bar is the place while a landing is held; it is saved where it stands; an element with no address goes by the bar | R34; its row of the press; R36 |
  | the browser's anchoring left on during a landing; the status line an anchor | R34; R39 in Chromium |
  | a scroll in the first frames undone at every address | R21's row of a script |
  | the scenario given back inside the press; in the next frame; never | R4; R42 in Firefox and WebKit; R20 |
  | no press lets a landing go; an arrival does not; what shows no more is held | R37; R41; R21 |
  | a page grown too short is the reader's scroll; known by where it stands now alone; by where it stood alone; by its end and not its height | R40 in Firefox and WebKit; R40, one row each; R41 |
  | a Summary row only scrolls; a match in a tall place is not held | R36, one row each |
  | a landing stands as far down a lower window; a saved place knows no window | R44 |
  | the top of the page is held to the first feature there; a held place counts at where the page stands | R45; R46 |
  | a landing, or the filter box, gives the anchoring back whoever else has it off | R47, one row each |
  | a match is held by its mark's outline; zoomed under the landing; brought to the middle down the page alone | the three facts of `SearchHitTests` |

- **The whole end-to-end suite and the core suite**, announced to peers before they run.

### 5.4 The prototype, as run here

The machine had up to 26 other sessions working on it, with 300 to 500 threads waiting at times. Timings here are upper
bounds, and a run that failed on a 30-second wait for a page to open, or on a temporary folder a clean-up had taken away,
was run again.

| Run | On | Result |
|---|---|---|
| The facts of 5.1, three engines | R1 built alone | green, and only 5.2's red |
| The facts of 5.1 and 5.2, three engines | both | green. The Firefox rows of R19 and R20 last ran just before the scenario was given back in the next frame (P7) |
| The issue's whole flow in WebKit | both, final | 0 of 28 off, where 5.35.2 had 7 of 25 |
| `land.js`, `tall.js`, `press.js`, `reader.js`, `fragment.js`, three engines | both, as they stood when each ran; the facts pin the same on the final one | no title moved; the text read within 1 px in 36 of 36, and in 4 of 4 with wide parts; 0 px in 9 of 9 forced; nobody pulled back; right after a reload and a return at `#scenario-<slug>` |
| The core suite | both, before F8's rule came and went and before the review's fixes | 12,751 passed, 0 failed, 2 skipped |
| The core suite's report tests (`Kronikol.Tests.Reports`), which read the page's scripts and styles | both, final | 3,102 passed, 0 failed, 1 skipped |
| The end-to-end suite, 2,221 facts | both with F8's rule in, before the review's fixes | five failed, all of them F8's (4.5) |
| The sixteen end-to-end classes nearest to what came after (Back and Forward, links, the search's way, focus, the bar, toggles, zoom, the export) | both, final, in Chromium | 256 passed, 0 failed, 41 Firefox and WebKit rows skipped on purpose. **The whole suite has not run on the final prototype**; it does at each release (5.3) |
| Mutations | both, final | 17 of 20 caught, each by the rows meant for it. Survived: the wheel not letting go (its own scroll does), and two that go together, the browser's anchoring left on during a landing and the status line as its anchor |

## 6. Releases

**R1, a patch, the next free number. Closes #235.** P1 to P4, P11 and P14 to P16, the facts of 5.1. It stands alone: the
saving fix by itself left 0 of 53 of the issue's presses wrong (M1).

**R2, a patch, after it.** P6 to P10 and P17 to P20, the facts of 5.2.

**R3, a patch, after that.** P5, P12 and P13 (F4 and F11), added 2026-12-28.

All three only fix behaviour and add nothing to call or set, so they are patches. `hold_landing` and `lay_out` are the page's
own, as `jump_into_view` is. The version numbers in the prototype's comments (5.35.3 for R1, 5.35.4 for R2) are
placeholders, corrected at each release. Each is built in a worktree of its own, facts first, and its number is claimed
with peers just before the push.

**Order of work for each:**
1. The facts, red, their numbers in the log.
2. The patch from the harness, applied and read against main.
3. The mutations of 5.3.
4. A review by an agent that has the code and not this plan's conclusions. In this area each review has found real
   faults: eleven in 5.34.2's, and three in this prototype.
5. Changelog, wiki, ledger (section 7), version, the full suites, the release commit and tag.

**If Q3 is yes**, the CI lane is a commit of its own with no version bump, after R1: before it, R16 would fail there.

## 7. Documentation

- **`CHANGELOG.md`**, under Fixed, as a reader meets each fault. R1 also says that a report of closed scenarios is
  shorter than before until drawn. Both end "Patch: bug fixes only, nothing new to call or set".
- **Wiki `Generated-Reports.md`.**
  - "Back and Forward" says a reload opens the report "scrolled where the reader was". R1 and R2 make that true; no
    change of words but the version from which it holds inside a tall diagram.
  - "Deep links" gains a sentence with R2: the scenario a link opens is held where it lands while the diagrams round it
    are drawn, until the reader scrolls, points or presses a key.
- **Kronikol4J's ledger** (`docs/REMAINING_PARITY.md`), one line for each release. Not mirrored: the port's page is
  3.0.43's and has no navigation script. Worth a note for its next port of the page: its `jump_into_view` has the same
  ten frames, and its scenarios the same 150 px.
- **Comments in the code.** UH's on `jump_into_view` (S22 of `BACK_BUTTON_NAVIGATION_PLAN.md`) describes the ten frames,
  and goes with them. `BACK_BUTTON_NAVIGATION_PLAN.md` 4.3 gets a line pointing here.
- **`PLANS_STATUS.md`**, this plan's row.
- **#235, on R1's release** (draft, to be posted only with the owner's word):

  > This was a bug in the report, not in the test, and it's fixed in 5.35.x.
  >
  > The report notes where you are when you stop scrolling, and again when you click. If you clicked within a second and
  > the scroll position hadn't changed, it kept the earlier note. The page can move without its scroll position
  > changing, though. Here a closed scenario above went from its 175 px placeholder to its real 46.5 px just after the
  > note, so Back returned you 128.5 px off.
  >
  > Reproduced outside the test in WebKit in 7 of 25 runs, and in 0 of 28 with the fix. It could also happen in Chromium
  > and Firefox. CI never showed it because it only installs Chromium, so the WebKit and Firefox rows are skipped there.
  >
  > The same release fixes the browser's own Back and Forward, a reload right after scrolling, and the wrong placeholder
  > height itself.

## 8. Questions for the owner, answered 2026-12-28

**The answer: "Go with your recommendations and implement the plan in full".** So yes to each, and two patches. Q4 came out
otherwise once looked into: nothing is left to report. The questions as they were put:

- **Q1. Two patches or one?** Two (recommended). R1 is small, closes #235 and carries little risk. R2 is five times the
  size and touches everything that scrolls to a scenario, so a fault in it should not hold R1 back.
- **Q2. F5 to F7 are not what #235 asks. Now, or as an issue of their own?** Now, as R2 (recommended): F6 and F7 meet a
  reader with default settings and F5 one whose scenarios start open, they are measured, and the fix is built. As an
  issue: R1 ships, and R2 waits with its patch and facts in the harness.
- **Q3. A CI lane for Firefox and WebKit?** Yes (recommended). CI has never run the 30 rows and ten facts that need them,
  and R1 and R2 add 18 rows. #235 is what that costs: a real bug that four plans' logs call a known flake
  (`CALLS_AND_EVENTS`, `BACKGROUND_AS_WRITTEN`, `STEP_IDENTITY`, `TOGGLE_JUMP`). The lane installs the two browsers, runs
  the classes that use them, and fails rather than skips where one is missing. Its first step is three runs in the Linux
  container earlier releases used (podman in WSL): these rows have never run on Linux, and its fonts differ. It would be
  one more job of the matrix. The rows took about 30 s each on this busy machine, so for all 58 half an hour one at a time
  here, and less on a runner of its own.
- **Q4. Report F9 to WebKit?** Yes (recommended), once R1 is out: `forgets.js` shows it on a bare page of 400 elements in
  26.4 and 27.2, and one search found no report of it. Nothing here waits for it. It is a public post, so it needs the
  owner's word and account. **Not reported.** Run again on 2026-12-28, in 26.4 and in that day's preview build (2417), four
  to twenty-three sections stood at the placeholder for a moment as they were skipped and none at the end, so what is lost
  comes back by itself. The worse fault of the two, F11's, WebKit has fixed (4.6).
- **Q5. Issues for F8 and F10?** Yes (recommended), one each. Anyone reading in Chrome, Edge or Firefox meets F8, and its
  cure is known along with what it breaks (4.5). Neither should ride on this plan.

## 9. Left out, on purpose

- **Undrawn diagrams inside the window** pushing what is below them as they are drawn (4.3). Keeping the text in the
  middle of the window across first drawings, as 5.34.2 does across redraws, would answer it. It is a change of its own.
- **An open scenario's 150 px.** Its real height is not known to the page before it is drawn. The report could write an
  estimate from the number of steps, which is a design of its own and gains little: once drawn, it is remembered.
- **A click with no press before it**, as some screen readers send. It leaves with the note from when the reader last
  stopped, as today. A bare click lets a landing go, but Playwright cannot send one that a browser takes for a reader's,
  so a rule for the note could not be tested.
- **Diagrams drawn as images** (`PlantUmlRendering.Server`) are not saved by P8, though their `<img>` has no size until it is
  loaded. Measured while R2 was built, 3,000 px down a picture of 4,200: a reload returns to the pixel in all three engines,
  on the released report as well, as the browser has the picture at hand and gives it its size at once.

## 10. Risks

- **R16 and the facts like it relied on the placeholder's shift.** Only R16 did (checked by reading every fact that names
  the placeholder), and it has another now. The full suite says the same (5.4).
- **A landing held for a reader who never touches the page** keeps the browser's anchoring off for as long. The page
  does the browser's work meanwhile, and does it in Safari 26 too.
- **CI's Linux fonts.** 5.34.2's facts failed there on their premises. These read what they need from the page, and Q3's
  first step is the check.

## 11. Log

- **2026-12-27, the plan.** Investigated in the worktree `C:/Code/Kronikol-235` (branch `plan/235-webkit-back-landing`,
  from 16559d9f). Nothing is committed, pushed or posted, and the prototype is out of the tree again, in the harness. What
  the work changed on the way:
  - **The first 125 runs showed nothing.** The probe read boxes in every frame, and that cured the fault (2.3). It was
    seen once the probe only listened.
  - **P1's first form checked the note** ("does what it names still stand there?") and kept it if so. Writing down the
    alternatives showed that reading the page every time is less code and leaves nothing to go stale.
  - **P3 came of a fault in the prototype.** Reading the page again on leaving gave the entry before a filter the
    filtered page's place. The released code does that too when the scroll is fresh (R23).
  - **P4 was not in the first draft**, which left a reload in Chromium and Firefox as it was. Measuring which write
    survives found `beforeunload`, and the scroll a reload loses (F3).
  - **F4 went from an open question to a finding** once measured: what is read moved 2,700 px and more in 28 screens.
  - **F7 came of an unexplained number**, a link landing at 334 px in two engines and 298 in the third: they centred the
    placeholder.
  - **F8's rule was part of R2** until the whole suite ran on it and five facts of three classes failed (4.5).
- **2026-12-27, the facts tried by mutation.** Two of R2's rules could be taken out with R19 green: its report was too
  short to scroll the diagram away, so it was drawn whatever the page did. It has sixty scenarios now, and on 5.35.2 the
  diagram is never drawn in any row. R22 passed on 5.35.2 when the page was slow to go, as the page's own note was written
  first; the page now goes on scrolling a pixel to and fro until the reload takes it.
- **2026-12-27, an independent review of the prototype**, by an agent with the code and its intent and none of the
  measurements. Three faults, all fixed, the first two after trying them in the browsers:
  1. **An address that names an element of the page.** The browser's own scroll to `#scenario-<slug>` as the page loads was
     taken for the reader's, and the landing let go: a reload went back to the linked scenario in WebKit, 4,095 px off,
     and the link's own landing stood 217 px off in Chromium and WebKit. Now P6's first ten frames; R24.
  2. **Wide diagrams in parts of different widths.** The zoom's place keeping moved the page as the parts were first
     drawn: a reload came back to another call in 2 of 2. Now `placeBefore` answers null during a landing; R19's wide rows.
  3. **The search's way to a match** scrolled on with the scenario's landing still held, and could be pulled back. It lets
     go first now. Known by reading only: it needs the page's height to change in that very frame.

  It also found F10, and that R20 could pass with the diagram above already drawn when the fact first looked: the fact now
  starts from where the link put the scenario.
- **2026-12-28, the nearest classes on the final prototype.** R4, Back from a file an attachment opened, was 9 px off, each
  time. The press on the link let the landing go, and the scenario was given back inside that press, so the link under the
  pointer was gone for the rest of the event. Playwright's click was told so and scrolled the page to try again. A reader's
  own click landed and moved nothing (tried), but the zoom's first notch asks the same question. Two guesses before that,
  the placeholder's height and the anchoring coming back on, were tried one at a time in the page and moved nothing. The
  scenario is now given back in the next frame (P7), and R20 ends with a press that must move nothing. The first run of the
  whole suite had been cut off before it reached R4.
- **2026-12-28, green-lit, and R1 built** (5.37.2). The patch went onto 5.37.0 as it was, its facts red on the released
  library and green on it. What building it changed:
  - **R1 is the saved place alone, and there are three releases.** The height of closed scenarios (P5) was half of R1. Its
    first run in CI failed two facts of other classes (P9, a reload that landed 43 px off, and a zoom fact), the
    independent review found that it would throw a Safari reader who presses Expand all, and Collapse all turned out to
    need the same care (F11). So it goes with those, as R3, after R2's landing that it leans on. Without it both facts pass.
  - **F12 came of a fact written for something else.** A mutation (nothing read as the page goes away) survived, so R25 was
    written for it, and stayed red on the fix: the bar's foot was between two features.
  - **An independent review**, by an agent with the code and its intent: six findings, two reproduced. P1 had made typing in
    the search's dialog slow (P14); a filter pressed while the page glides kept the filtered page's place, as on 5.37.0
    (P15); a second reload in the first frames (P16), a rule's title (P11) and a hidden frame (P14) were reasoned, and each
    has its fact now. The sixth is Expand all in Safari (R3).
  - **`leave` lost its second reading** once P15's listener was there. The one case left to it, an address typed in while the
    page scrolls, it got wrong (R32).
  - **Three facts could not fail as first written**, and showed it only on the released library: R25 measured from the card
    that grew, R30 stood in a scenario and not at the rule's title, and R27 never reached the rule it was for.
- **2026-12-28, the CI lane** (Q3), a commit of its own after R1. One launch helper in place of seven, which skips a test where
  its browser is not installed and fails it where `KRONIKOL_ENGINES_REQUIRED` is set. The lane finds its tests by name
  (`firefox|webkit`), so four facts that did not say their browser were renamed and a fact holds the rest to it. First run on
  Linux: 54 tests, none skipped, all passed, 3.5 minutes. The one failure since was `L1` in WebKit, 24 px off: it compared how
  far the page was scrolled, which in an engine that anchors nothing is not where things stand. The fourth run, on the lane as
  committed: 57 tests, none skipped, all passed, 5 minutes 15 with the three browsers installed and the project built.
- **2026-12-28, R2 built** (5.42.1), on main at 5.38.0. What building it changed:
  - **R19 was a pixel off on CI,** in two WebKit rows. The place was rounded to a whole pixel and WebKit cuts off what is over,
    so each reload stood one further up the page, for as long as there have been saved places (F13, P17, R33).
  - **The two rules no fact held** (5.4: the browser's anchoring, the status line) were to get one or go. The case named for
    them, a Back inside the page with the diagrams above still to be drawn, was 1,934 px off with both rules in. The place was
    the scenario under the bar, not the one the link had opened (F14, P18, R34). On the corrected code the same fact shows what
    the anchoring's rule is for, 2,954 px without it. The status line's still changed nothing, and went, until a rule was
    asked of every line of the patch (below).
  - **P18's first form asked where the held scenario stood.** In WebKit 27.2 that was the moment after a diagram had pushed it
    down, and Back stood there. It is saved where it is held.
  - **The rule for the first ten frames undid any scroll,** also those of the page's own scripts. R3's Expand all found it.
  - **Every rule of the patch was then taken out in turn, not only those of 5.3's list,** and nine of them were held by no
    fact. R35 to R43 are theirs. Four of the nine hid a fault or were not needed:
    - The status line's rule (P10), taken out that morning, is what a reload near the end of the page needs in Chromium (F15,
      R39). The sixteen landings it had been tried on were links, whose place is on the screen either way.
    - The same fact failed now and then in WebKit, 57 px off. The scroll event of a page cut short came after the diagram that
      made it longer again, so the page's own end no longer showed it (P6, R40).
    - The height written on a scenario as it was given back did nothing where it was needed. In the frame a diagram is drawn
      the browser takes the height it noted before that. Two frames do it, with nothing written (P7, R42).
    - A count of the landings that had laid a scenario out was not needed: the one after is on the screen.
  - **What a hold does that the released report did not** was asked next, and two things came of it: a phone turned on its side
    lost the title (P19, R44), and a reader at the top of the page did not stay there (P20, R45). Both are guards, as the released
    report holds nothing.
  - **An independent review of R2 and R3**, by an agent with the code and its intent, on the state before those changes. Seven
    faults, five of them R3's (4.6). R2's two, both in WebKit: a page left alone moved by 2,842 px a minute after a reload, as
    the heights kept for two diagrams far above were given up with time (now only once they are drawn, R35), and an export
    could hold a scenario the reader had closed at the height it had open (the height written on it, gone since: R20 asks
    that a landing leaves nothing behind).
  - **A second independent review**, of both patches as they were before P19 and P20, found two regressions of R2's on the way to
    a search match, which no fact had: a match in a wide diagram ended beside the window, zoomed while the page held the place
    (x 1,355 of a box that ends at 1,229, in Chromium and Firefox), and one in a long body was pushed off the window in WebKit in
    10 of 14 runs, held by an outline that had gone. Both are fixed and right again on the reviewer's own pages, in three engines.
    Its third, by reading, was the anchoring's hold given back by whoever was done first. It also found that a scroll no wheel, key
    or press announced can be undone once, where the page stands at its end and grows in the very same frame. That one stays: by the
    time the browser speaks, nothing tells it from its own scroll, and the next one goes through.
  - **A fact raced on CI.** R34's row of the press listened for a press that Playwright tried twice; it grows and presses in one go
    now.

- **2026-12-29, R3 built** (5.45.4), on R2. What building it changed:
  - **Its first form was right in every fact and wrong for a large report.** The first independent review timed it on 2,000
    scenarios: a press on a fold button held the page for up to 22.5 s, as every title above the reader was measured, and what
    came after an emptied filter or a Collapse all took up to eight times as long, as the class that lays closed scenarios out was
    there for good. It also threw the reader 7,500 to 13,900 px where the features were closed. All three facts had been written
    on reports of 180 scenarios with their features open. Now the page is asked what is at the bar, and the class goes once a
    scenario has been laid out (P12, P13).
  - **Two frames were not enough either.** With the class taken off after two, a scenario in a closed feature kept its old
    height until it was next drawn: the row "in closed features" had been there from the start and caught it. An observer hears
    of it whenever it shows, and the row "hidden by the filter" showed that it is also told of what does not.
  - **The second review** timed Collapse all again, 0.3 s on 2,000 open scenarios where the released report takes 8 ms: all of them
    were laid out again, though the browser has noted a height only of those it had laid out before.
  - **P20's question, asked here too:** at the top of the page a fold kept the first feature where it was, and what grew above it
    later scrolled the page down. And an export kept the class of scenarios still waiting to show.
  - **A third independent review**, of R3 alone and by a third agent, found two regressions no fact had. Expand all after Collapse
    all counted the page at half its height (P21): P12 had made the browser note the closed heights, and nobody had asked what that
    does to the way back. And in a frame Collapse all scrolled the page around the report (P13). Two smaller ones are in P13 as well
    and one in P5. One stays: with diagrams drawn a fold takes longer in WebKit (24 of them, medians of two runs: Collapse all 339
    and 407 ms released, 594 and 672 here; Expand all 328 and 372, 483 and 685), as the display that has it lay the rows out
    again rebuilds them, and the released rows are the blank ones.
  - **P21 took five forms.** A placeholder of its own did nothing at all, in three engines, and its fact said so. Heights asked for at
    each skip, and then all in one go at the press, were simpler than an observer. The same reviewer, asked to read the fixes to its
    own findings, found that the last loses those of every scenario a filter has hidden, and that a height was taken off a frame too
    early. What is there now notes them while they are laid out.
  - **A first pass after closing and opening 2,000 scenarios costs what a first reading does,** some 29 ms a step for 16 on the
    next (`scrollwork.js`), in the released report too on its first. It was taken for a cost of P21 until that was asked.
  - **CI's whole core suite and the search engine's own project** found what a list of classes had left out: the pinned bytes of the
    search script, and a call from it to a function that is not there when it runs alone.
  - **One row held a CI lane for an hour**, until it was cancelled. Repeated on Linux with four at a time, the page of 6 in 4,300 rows
    stood still in the middle of a script, with no frame, no timer and its process idle, 3 of them with this page and 3 with the
    released one's scripts: the browser's, and not the page's. A script has no time limit of its own, so these facts have one now,
    and run once more on a page of their own (`StandingStillTests`).
  - **R32 went wrong in WebKit once in 36 runs on a loaded machine**: after Back the report was gone. It was the fact, not the
    page. An address that a script writes with no user action takes the place of the entry it is on in WebKit until the page's own
    load is over, and the drawing engine, fetched ahead, holds that load up: 1 to 4 s here, longer on a slow network. With the engine
    nine seconds late it failed 6 times of 6, and not once when it waits for the load first, as it does now. A click, the page's own
    entries and an address typed in add an entry all the same (`execution/before-load.js`). The one red run it had in WebKit on
    5.35.2 was this, and stood in 5.1 as what that release did.

## Appendix A. Harness

`BACK_LANDING_PLAN.harness/`:

- `execution/`: what the building of R1 to R3 ran, with its own `README.md` and `results.md`.
- `prototype/r1-the-saved-place.patch` and `prototype/r2-the-landing.patch` (on top of it): the source. `facts.patch`:
  the tests of both.
- `results/`: raw output, named after the probe or fact run.
- `probes/`. Node scripts on Playwright's bundled browsers, never an installed Chrome or Edge (CLAUDE.md). Each has its
  use on its first lines. They read pages from a `pages` folder beside them, which `fixtures-writer.cs` writes: copy it
  into the end-to-end project, run it with `KRONIKOL_235_OUT` set to the folder, and delete it again.

  | Probe | Measures |
  |---|---|
  | `r16.js` | the issue's steps. `--rec 0` for WebKit always (2.3), `--short 1` stops at the press, `--still 250` presses in time |
  | `press.js`, `places.js` | the forced case; five ways of leaving |
  | `unload.js`, `scrollreload.js`, `facts.js` | which write survives; a reload right after a scroll; `popstate` |
  | `rows.js`, `closed.js`, `loadcost.js` | F4: what moves, a closed scenario's real height, the cost |
  | `land.js`, `aims.js`, `reader.js`, `tall.js` | F5 to F7, and that nobody is pulled back |
  | `paging.js`, `upward.js`, `upstep.js` | F8, and reading upward |
  | `forgets.js` | F9 on a bare page |
  | `cost.js` | what a press costs |
  | `fragment.js`, `rows2.js`, `reloadrace.js` | an address that names an element; F10; R22's timing |
  | `letgo.js`, `r4d.js` | what a press does to a page with a landing held |
  | `mutate.py`, `mutate-in-place.py` | the mutations of 5.3 |
  | `variant.js`, `variants.js` | a page of a released build with one change, through its compressed frame |
