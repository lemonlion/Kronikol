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
| R32 (three engines) | green in Chromium, -20,410 px in Firefox, Back left the report in WebKit | 0 |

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
