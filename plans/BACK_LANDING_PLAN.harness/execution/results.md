# Results

## R1's facts, on the released 5.37.0 and on R1

| Fact | 5.37.0 | R1 |
|---|---|---|
| R17 (three engines) | -76, -75, -76 px | 0 |
| R18 (three engines) | -76, -75, -76 px | 0 |
| R22 (three engines) | 1,200, 1,200 px, green in WebKit | 0 |
| R23 | -1,249 px | 0 |
| R25 (three engines; between two features) | -46 px in each; -56 px | 0 |
| R26 | green | green |
| R27 | 54 points of the page asked | none |
| R28 | 480 px | 0 |
| R29 | green in Chromium, 198 px in Firefox and WebKit | 0 in Chromium |
| R30 | 120 px | 0 |
| R31 (Chromium, Firefox) | green | green |
| R32 (three engines) | green in Chromium, -20,410 px in Firefox, -20,773 px in WebKit | 0 |

## Mutations of R1

Thirteen, each caught. Run in Chromium, but the last in all three.

| Rule taken out | Facts that fail |
|---|---|
| a press within a second keeps the last reading | R17(engine: "chromium") Actual: -76 |
| the browser's Back takes no reading | R18(engine: "chromium") Actual: -76 |
| the page going away takes no reading of its own | R25(engine: "chromium", betweenTwoFeatures: False) Actual: -46; R25(engine: "chromium", betweenTwoFeatures: True) Actual: -56 |
| nothing is written before the unload | R22(engine: "chromium") Actual: 1200 |
| between two features the list is the place | R25(engine: "chromium", betweenTwoFeatures: True) Actual: -56 |
| a rule's title goes by its feature | R30 Actual: 120 |
| under a layer the page is read | R27 Actual: 270 |
| a layer's entry does not take the place it was opened at | R27 Actual: -100 (survived until R27 reloaded with the dialog open) |
| a hidden frame is read | R31(engine: "chromium") Actual: "null" |
| a page still being put back is read | R29(engine: "chromium") Actual: 199 |
| a click reads nothing | R28 Actual: 180; R26 Actual: 1200 |
| leave always reads | R23 Actual: -1249 |
| leave reads again whenever the page has scrolled | R32(engine: "firefox") Actual: -20410.499481201172; R32(engine: "webkit") Actual: -20776 |

## R2's facts, on the released 5.37.2 and on R2

Each on a built library with one release's scripts swapped in. Where only one number stands, it is Chromium's.

| Fact | 5.37.2 | R2 |
|---|---|---|
| R19 (nine rows: whole, parts, wide parts; a reload, two, another page) | the diagram never drawn | the same line, within 1 px |
| R20 (three engines) | 2,954 px; 1,477 in Firefox; held in WebKit on this machine, whose ten frames outlast the drawing | 0 |
| R21 (the wheel, found in the page, hidden by the page, a script in the first frames) | green; the last asks for a landing that is not there | green |
| R24 (three engines) | 1,355 px in WebKit, green in the others | 0 |
| R29 (three engines) | 198 px in Firefox and WebKit (on R1 in place for Chromium) | 0 |
| R33 (three engines) | 3 px after three reloads in WebKit | 0 |
| R34 (Back in three engines; growing at the press; a reload) | 1,477, 1,477 and 1,343 px | 0 |
| R35 | 1,028 px, at the first of its three readings | 0 |
| R36 (a link among wide diagrams; a Summary row; a match in a tall error; a match left by a tab) | 1,477 px in the last; in the others the scenario above was no longer near the window | 0 |
| R37 (a click, the keyboard) | green | green |
| R38 | the diagram never drawn | the same share of it, within 0.5% |
| R39 (three engines) | 187, 186 and 96 px | 0 |
| R40 (three engines; two rows) | 363 and 82 px in WebKit, 81 in Chromium's second | 0 |
| R41 (an address typed in, found in the page) | green | green |
| R42 (three engines) | green in Firefox and WebKit; in Chromium the browser's own anchoring moves the page before the fact reads it | 0 |
| R43 (three engines) | 1,636 px in Chromium, 1,763 in WebKit; in Firefox the step had its place, and other scenarios were shown there | 0 |
| R44 (a phone turned on its side, at once in Chromium and WebKit, and between Back and Forward) | green | green; 378 px down a window of 390 until P19 |
| R45 (the header grows after a reload at the top; a phone turned) | green | green; 200 px down the page until P20 |
| R46 | 250 px | 0 |
| R47 (a landing let go, or the filter box opened, in the middle of a zoom) | red in both rows: the filter box gave the anchoring back in the middle of the zoom, and there is no landing to hold | the anchoring stays off until the zoom is done |
| `The_words_of_a_note_taller_than_the_window_are_on_the_screen` (drawn small; zoomed by the reader) | green; at 2,071 of 1,280 px across | in the middle; at 1,610 px until the second review |
| `A_match_stays_where_it_was_brought_once_its_marks_are_drawn_again` | green | 0; 288 px until the second review |
| `A_sid_link_far_down_to_a_scenario_taller_than_the_window_lands_on_its_title` (three engines) | -697, -717 and -717 px | on its title |
| `A_height_the_page_holds_a_diagram_at_stays_out_of_the_export` | `1705px` | none |

## Mutations of R2

Forty-four, each caught. In Chromium, but for those marked with an engine, which show there alone.

| Rule taken out | Facts that fail |
|---|---|
| a landing is not held | R20 2,954 px |
| the browser anchors too while one is | R34 2,954 and 1,477 px |
| the zoom gives the browser's anchoring back whoever has it off; a landing does; the filter box does | R36, 3,056 and 5,013 px in two runs of six, so the fact asks for the state as well; R47, one row each |
| the status line can be the anchor | R39 187 px |
| a scroll in the first frames is taken for the reader's | R24 -217 px |
| one is undone at any address | R21 4,769 px |
| a scroll no script made lets nothing go | R21 6,246 px |
| no press lets a landing go | R37 -1,678 px, both rows |
| an arrival lets nothing go | R41 320 px |
| what shows no more is held | R21 -298 px |
| a page grown too short is the reader's scroll | R40 363 px in Firefox and WebKit, 82 in WebKit |
| known by where it stands now alone; by where it stood alone | R40 363 px in Firefox and WebKit; 82 px in WebKit |
| known by the end of the page and not by its height | R41 400 px |
| the diagram's height is not saved; not given back | R19, five rows; R35 1,423 px |
| a box still waiting does not count as drawn | R35 231 px |
| the height is given up with time; never | R35 1,423 px; `2411px` left on the box |
| a diagram at another height is left as many pixels down | R38, 32% of it |
| a part keeps its address | R19 in parts, both rows |
| the zoom keeps a place of its own during a landing | R19 in wide parts: another line |
| nothing is laid out before it is aimed at | the tall link, -699 px |
| nor, on the way back, what the place is in | R43 in three engines: the step has its place, and other scenarios are shown there |
| the scenario is given back inside the press; in the next frame; never | R4 10 px; R42 -400 px in Firefox and WebKit; R20: `content-visibility` left on it |
| a place is kept to a whole pixel; no hair on top | R33, 1 px each in WebKit |
| what is under the bar is the place while a landing is held | R34 1,477 and 1,765 px |
| a held place is saved where it stands | R34 288 px |
| a held place with no address of its own goes by the bar | R36 1,477 px |
| a Summary row only scrolls; a match in a tall place is not held | R36 4,431 px; 1,477 px |
| a match is held by its mark's outline | `A_match_stays…` 288 px |
| the words are zoomed under the landing; brought to the middle down the page alone | `The_words_of_a_note…`, one row each |
| a landing stands as far down a lower window; a saved place knows no window | R44 378 and 510 px of a window of 390 |
| the top of the page is held to the first feature there | R45 200 px |
| a held place counts at where the page stands | R46 250 px |
| the export keeps this page's heights | the export's fact |

Four more survived every fact on the way, and are gone from the patch: a rule for a reload in the first frames (the held place
covers it), a second threshold of half a pixel, the height written on a scenario as it is given back, and a count of the landings
that had laid one out.

## The independent review of R2 and R3

By an agent with the code and its intent and none of the measurements, on the state of 18:35. Its probes are in `review-r2/`.

| | Finding | In | Was | Now |
|---|---|---|---|---|
| 1 | The first press of a fold button holds the page of a large report: the title of every card above the reader is measured | R3 | 22.5 s at the end of 2,000 scenarios, Chromium | 45 ms |
| 2 | Expand all throws the reader where the features are closed, as a title in one has a box | R3 | 7,500 to 13,900 px, three engines | 0 px |
| 3 | A page left alone moves by itself a minute after a reload | R2 | 2,842 px, WebKit | 0 px after 66 s |
| 4 | Expand all after Collapse all is slow with the diagrams drawn | R3 | 635 and 686 ms, 72 diagrams | 23 ms |
| 5 | An emptied filter that had opened a scenario slows what follows | R3 | 114 to 357 ms | 131 and 126 ms, before and after |
| 6 | An export can hold a closed scenario at the height it had open | R2 | 1,750 px, WebKit | 46 px |
| 7 | Collapse all features moves the title under a feature's last pixel | R3 | 61 px | 0 px |

## The second independent review of R2 and R3

By another agent, on R2 as it was before P19 and P20 and R3 before its export's rule.

| | Finding | In | Was | Now |
|---|---|---|---|---|
| 1 | A match in a wide diagram, zoomed to be read, ends beside the window | R2 | x 1,355 where the box ends at 1,229, Chromium and Firefox | x 929 and 928, as released |
| 2 | A match in a long body is pushed off the window, as the mark that held it goes | R2 | 838 px of 720 in 10 of 14 runs, WebKit | right in 5 of 5 |
| 3 | Collapse all on 2,000 open scenarios is slower than released | R3 | 283 to 304 ms the press, 8 released | 53 to 56 ms, and level with released from the second frame on |
| 4 | An export keeps the class of what the page is still to lay out | R3 | 180 of 180 | none |
| 5 | A scroll that nothing announced can be undone at the end of the page, in the frame it grows | R2 | 1 of 2 tries, WebKit | as it was: the plan's log says why |
| 6 | A landing let go in the middle of a zoom gives the browser's anchoring back | R2 | by reading | R47 |

## The third independent review, of R3 alone

By a third agent, against 5.42.1's scripts on the same reports. Its probes ran again on the fixed pages.

| | Finding | Was | Now |
|---|---|---|---|
| 1 | Expand all after Collapse all counts scenarios at their closed height | End 903, 3,630 and 756 px short of the end in Chromium, Firefox and WebKit; Page Up moves up to 1,165 px where 568 show; 12 and 24 of 25 wheel notches jump in Chromium and WebKit | End at the end; Page Up 612, 534 and 560 px, as released; no notch |
| 2 | In a frame Collapse all scrolls the page around the report | 100 to 260 px, 7 runs of 7, three engines | 100 px |
| 3 | With 24 diagrams drawn a fold settles later in WebKit | Collapse all 339 and 407 ms released, 594 and 672; Expand all 328 and 372, 483 and 685 | as it was: the plan's log says why |
| 4 | Expand all keeps a row whose title the bar covers | the first title on the screen from 45 to 2,750 px (4,786 released) | where it was |
| 5 | On a phone a closed row of three lines is counted worse than before | 194 px for 300 scrolled (135 and 147 released) | 75 px; 2 for a title of two lines (161 released) |
| 6 | The line a feature ends with is taken for what is read | the next title moves by 225 px, as released | 0 px |

The same reviewer read the fixes:

| | Finding | Was | Now |
|---|---|---|---|
| 1 | A filter between Collapse all and Expand all loses the heights of what it hides | End 8,714 px short with diagrams drawn, WebKit | at the end; Page Up as released |
| 2 | End stops short without a filter too, as a height is taken off a frame too early | 225 to 450 px in Chromium, 378 and 1,851 in WebKit | at the end |
| 3 | Expand all features loses a title that shows whole, 8 or 10 px above the bar's foot | 140 px up, out of the window, three engines | where it was |

What held up in it, and does still: random steps through the page (161 in the review, 54 on the final pages, with nothing left on
a scenario that shows and none at a wrong height), presses while diagrams draw, links after Collapse all, Back and Forward, a link
into a scenario that still has a height given to it, an export, a reload, a window narrowed in between, find in page, and a report
in a frame as tall as itself.

## R3's facts, on the released 5.37.2 and on R3

All in `ClosedScenarioHeightTests`; 22 of the 24 rows are red on the released scripts.

| Fact | 5.37.2 | R3 |
|---|---|---|
| What is being read holds still as the closed scenarios round it are drawn (three engines) | moves by 257 px at a time, 128 in Firefox and WebKit | at most 4 |
| Scenarios closed all at once stand at their title's height and show it (open features in three engines; closed features and hidden by the filter in Chromium and WebKit) | 75 px too tall each, red in all seven | right |
| The scenario a filter opened, once the filter is emptied | too tall | right |
| Collapse all brings the title of what is being read under the bar (three engines) | 102 to 110 px above it | under it |
| Collapse all, with the last pixels of a feature under the bar | the next title moves by 138 px | 0 |
| Expand all, scenarios in open features (three engines) | the title gone from the window in Chromium, 76 px off in Firefox, right in WebKit | 0 |
| Expand all from closed features (features in three engines; scenarios) | 418, 418 and 18,804 px; 1,255 px | 0 |
| The fold buttons measure what is at the bar | nothing is measured, and nothing kept | 1 to 30 boxes a press |
| At the top of the page the fold buttons keep the top | green | green |

## Mutations of R3

Forty-one, each caught. In Chromium, but for the two that show in WebKit alone.

| Rule taken out | Facts that fail |
|---|---|
| a closed scenario counts at 150 px; at one line on a phone too | what is being read moves by 257, 128 and 128 px; the row at 390 px |
| scenarios closed all at once are not laid out for real | all their rows, and the filter's |
| Safari gets no other display | the row of closed features in WebKit |
| one that is not shown is taken for laid out | the row of the filter |
| they are laid out for good | their rows: `visible`, in WebKit as a flow root |
| the button, or the filter, says nothing of what it closed | their rows; the filter's |
| every scenario is laid out again; the one a link had opened is not | `Only_the_scenarios…`, 180, and none of it in WebKit |
| the button says nothing of what it opened | the page at 12,994 px of 26,068 |
| the height a scenario had open is not used; not noted while it is laid out | 35,353 px of 26,068; 175 px for 122 |
| the height of a closed one is taken for it; none, of one the filters hide; the placeholder, of one never laid out | 12,994 px; the filter's; the one nobody heard of |
| one the observer never heard of is not asked; one that is skipped is watched all the same | 35,353 px; 180 watched |
| it stays on a scenario that is laid out; one on the screen gets it too; one never laid out | the first time: 174 left at the end, three on the screen; 176 given it |
| one that has only just closed gets none | 12,994 px, right after |
| nothing watches those that got it; one not in sight loses it; the last observer goes on | right after, and the browser that says nothing; 13,000 px; 228 px short in the second round |
| one on the screen loses it before it is laid out; or is not asked for again | the End key, 225 px; the browser that says nothing |
| a browser that does not say what it lays out gets it too; it holds on paper; it holds a scenario closed again | 168 left; `150px`; `Only_the_scenarios…` |
| a fold keeps no place; what it kept is not held | the rows of Collapse and Expand; Expand all from closed features, -160 px |
| what closed stays where its title was; its title comes up as a link brings one | 34 px above the bar; the page around a frame, 260 px |
| the first pixels under the bar are what is read; so is the line a feature ends with, or a title the bar covers; a title is measured by its row | the end of an open scenario; 225 px; 76 px; 140 px |
| a place is kept at the top of the page too | the top of the page, 200 px |
| an export keeps the marks; the heights | the export's two rows |

## What a press costs (`review-r2/t06-fold-cost.js`, `t13-collapse-drawn.js`, `fold-parts.js`, Chromium)

The press itself, then the frame after it, in ms, on a machine with other work.

| Page, press | 5.37.2 | R3 as first built | R3 |
|---|---|---|---|
| 2,000 scenarios, the end of the page, Expand all features | 4 / 145 | 22,500 | 45 / 153 |
| the same, a third of the way down | 4 / 151 | 5,700 | 44 / 418 |
| 2,000 scenarios, Expand all scenarios | 10 / 114 to 181 | | 58 to 126 / 102 to 184 |
| the same, Collapse all scenarios | 7 to 9 / 86 to 119 | 268 to 417 / 357 to 568 | 53 to 56 / 94 |
| 24 scenarios with their 72 diagrams drawn, Collapse all | 3 / 37 | 126 to 133 | 25 / 35 |
| the same, Expand all | 2 / 75 | 635 to 686 | 23 / 82 |

With 1,000 of 2,000 scenarios read, on a machine at its limit: Collapse all 85 to 97 ms, then 53 and 77 for the next two frames
(7 to 10, 80 and 38 released); Expand all 69 to 86, then 50 and 16 (9, 93 and 13).

The browser does not forget a height it has noted when the `auto` in front of the placeholder goes for two frames
(`review-r2/heights.js`): Chromium and Firefox then count 25,617 and 25,352 px where the page is 12,543 and 12,573.
