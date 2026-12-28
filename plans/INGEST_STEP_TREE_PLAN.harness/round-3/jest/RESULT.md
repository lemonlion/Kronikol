# #240 gate §8.4: a real producer with no levels (the Jest harness)

The Jest recipe of `INGEST_FIDELITY_PLAN.harness/otel-jest/` was run three times. Each run was ingested by published
5.35.0 (the control) and by the new build, with the gate's command. Each call's step was read back through the query
verbs and paired call by call (same scenario, same request id). How, and with which versions, is in `NOTES.md`.

## Counts

The gate is the first block. The other blocks are checks beyond the gate, explained under "What the variants show".

| Variant | Run | Calls captured | Left out by both | Compared | Same | Differ | F7 | Nested in an F7 call | F11 | Other | 5.35.0 read none (F8 fault) | New build off its window |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| gate | run1 | 12 | 4 | 8 | 2 | 6 | 2 | 4 | 0 | 0 | 0 | 0 |
| gate | run2 | 12 | 4 | 8 | 5 | 3 | 1 | 2 | 0 | 0 | 0 | 0 |
| gate | run3 | 12 | 4 | 8 | 2 | 6 | 2 | 4 | 0 | 0 | 0 | 0 |
| **gate** | **all 3** | **36** | **12** | **24** | **9** | **15** | **5** | **10** | **0** | **0** | **0** | **0** |
| gate --chronological | run1 | 12 | 4 | 8 | 6 | 2 | 2 | 0 | 0 | 0 | 0 | 0 |
| gate --chronological | run2 | 12 | 4 | 8 | 7 | 1 | 1 | 0 | 0 | 0 | 0 | 0 |
| gate --chronological | run3 | 12 | 4 | 8 | 6 | 2 | 2 | 0 | 0 | 0 | 0 | 0 |
| **gate --chronological** | **all 3** | **36** | **12** | **24** | **19** | **5** | **5** | **0** | **0** | **0** | **0** | **0** |
| recipe flags | run1 | 12 | 4 | 8 | 2 | 6 | 2 | 4 | 0 | 0 | 0 | 0 |
| recipe flags | run2 | 12 | 4 | 8 | 5 | 3 | 1 | 2 | 0 | 0 | 0 | 0 |
| recipe flags | run3 | 12 | 4 | 8 | 2 | 6 | 2 | 4 | 0 | 0 | 0 | 0 |
| **recipe flags** | **all 3** | **36** | **12** | **24** | **9** | **15** | **5** | **10** | **0** | **0** | **0** | **0** |
| single test | single-card-1 | 4 | 0 | 4 | 1 | 3 | 1 | 2 | 0 | 0 | 0 | 0 |
| single test | single-card-2 | 4 | 0 | 4 | 4 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| single test | single-card-3 | 4 | 0 | 4 | 1 | 3 | 1 | 2 | 0 | 0 | 0 | 0 |
| single test | single-flaky-1 | 8 | 4 | 4 | 1 | 3 | 1 | 2 | 0 | 0 | 0 | 0 |
| single test | single-flaky-2 | 8 | 4 | 4 | 4 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| single test | single-flaky-3 | 8 | 4 | 4 | 1 | 3 | 1 | 2 | 0 | 0 | 0 | 0 |
| **single test** | **all 6** | **36** | **12** | **24** | **12** | **12** | **4** | **8** | **0** | **0** | **0** | **0** |
| single test --chronological | single-card-1 | 4 | 0 | 4 | 3 | 1 | 1 | 0 | 0 | 0 | 0 | 0 |
| single test --chronological | single-card-2 | 4 | 0 | 4 | 4 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| single test --chronological | single-card-3 | 4 | 0 | 4 | 3 | 1 | 1 | 0 | 0 | 0 | 0 | 0 |
| single test --chronological | single-flaky-1 | 8 | 4 | 4 | 3 | 1 | 1 | 0 | 0 | 0 | 0 | 0 |
| single test --chronological | single-flaky-2 | 8 | 4 | 4 | 4 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| single test --chronological | single-flaky-3 | 8 | 4 | 4 | 3 | 1 | 1 | 0 | 0 | 0 | 0 | 0 |
| **single test --chronological** | **all 6** | **36** | **12** | **24** | **20** | **4** | **4** | **0** | **0** | **0** | **0** | **0** |

What the columns mean:

- **Left out by both.** The retried test's first attempt: its 4 calls. Both tools drop the same calls ("8 interaction
  record(s) of earlier attempts of retried tests left out"), and neither keeps a call the other drops.
- **New build off its window.** A call the new build reads into a step whose window (`timestamp` to
  `timestamp + durationMs`, start held and end not) does not hold the earlier of its request and response. It is 0 for
  every call in every variant.
- **5.35.0 read none.** F8's fault as §3 states it, a call made during a Background step reading no step. It never
  happens here.

## The differences (gate)

| # | Run | Scenario | Call | Request id | Trace | Request | Response | Step it was made in: window [start, end) | Into step | 5.35.0 | New | Own shape | Background row | Why 5.35.0 reads it differently |
|---:|---|---|---|---|---|---|---|---|---:|---|---|---|---|---|
| 1 | run1 | s0 (attempt 1) | POST http://localhost/graphql | a35665d7 | 9455711c | 11:45:25.996 | 11:45:26.101 | When the test runs [11:45:25.996, 11:45:26.082) | +0 ms | b0 | b1 | F7 | yes (F20 guess) | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 2 | run1 | s0 (attempt 1) | GET https://psp.example.test/charges/c2 | 72b4f8e7 | 9455711c | 11:45:26.012 | 11:45:26.020 | When the test runs [11:45:25.996, 11:45:26.082) | +16 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call a35665d7 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 3 | run1 | s0 (attempt 1) | GET http://127.0.0.1:<port>/score/c2 | 4cb29c50 | 9455711c | 11:45:26.021 | 11:45:26.041 | When the test runs [11:45:25.996, 11:45:26.082) | +25 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call a35665d7 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 4 | run1 | s1 (attempt 2) | POST http://localhost/graphql | 26316882 | 64a13727 | 11:45:26.154 | 11:45:26.202 | When the test runs [11:45:26.154, 11:45:26.195) | +0 ms | b0 | b1 | F7 | yes (F20 guess) | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 5 | run1 | s1 (attempt 2) | GET https://psp.example.test/charges/c3 | 438feb90 | 64a13727 | 11:45:26.156 | 11:45:26.157 | When the test runs [11:45:26.154, 11:45:26.195) | +2 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 26316882 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 6 | run1 | s1 (attempt 2) | GET http://127.0.0.1:<port>/score/c3 | 86d411c8 | 64a13727 | 11:45:26.157 | 11:45:26.159 | When the test runs [11:45:26.154, 11:45:26.195) | +3 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 26316882 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 7 | run2 | s1 (attempt 2) | POST http://localhost/graphql | 3aee4d8d | 3747752f | 11:45:28.433 | 11:45:28.481 | When the test runs [11:45:28.433, 11:45:28.475) | +0 ms | b0 | b1 | F7 | yes (F20 guess) | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 8 | run2 | s1 (attempt 2) | GET https://psp.example.test/charges/c3 | 5f8fa155 | 3747752f | 11:45:28.435 | 11:45:28.436 | When the test runs [11:45:28.433, 11:45:28.475) | +2 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 3aee4d8d (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 9 | run2 | s1 (attempt 2) | GET http://127.0.0.1:<port>/score/c3 | 4c0c3392 | 3747752f | 11:45:28.436 | 11:45:28.438 | When the test runs [11:45:28.433, 11:45:28.475) | +3 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 3aee4d8d (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 10 | run3 | s0 (attempt 1) | POST http://localhost/graphql | 4bb237e4 | b3e89eb7 | 11:45:30.495 | 11:45:30.596 | When the test runs [11:45:30.495, 11:45:30.578) | +0 ms | b0 | b1 | F7 | yes (F20 guess) | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 11 | run3 | s0 (attempt 1) | GET https://psp.example.test/charges/c2 | 8aa2a419 | b3e89eb7 | 11:45:30.510 | 11:45:30.518 | When the test runs [11:45:30.495, 11:45:30.578) | +15 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 4bb237e4 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 12 | run3 | s0 (attempt 1) | GET http://127.0.0.1:<port>/score/c2 | 4341b9f9 | b3e89eb7 | 11:45:30.519 | 11:45:30.541 | When the test runs [11:45:30.495, 11:45:30.578) | +24 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 4bb237e4 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 13 | run3 | s1 (attempt 2) | POST http://localhost/graphql | 913cd7ba | ee830ac9 | 11:45:30.650 | 11:45:30.697 | When the test runs [11:45:30.650, 11:45:30.690) | +0 ms | b0 | b1 | F7 | yes (F20 guess) | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 14 | run3 | s1 (attempt 2) | GET https://psp.example.test/charges/c3 | 4ce4f61d | ee830ac9 | 11:45:30.652 | 11:45:30.652 | When the test runs [11:45:30.650, 11:45:30.690) | +2 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 913cd7ba (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 15 | run3 | s1 (attempt 2) | GET http://127.0.0.1:<port>/score/c3 | 86c6d033 | ee830ac9 | 11:45:30.653 | 11:45:30.655 | When the test runs [11:45:30.650, 11:45:30.690) | +3 ms | b0 | b1 | none | yes (F20 guess) | nested in F7 call 913cd7ba (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |

The 9 calls that agree:

- the six setup calls (`{ __typename }` in `beforeEach`), read `b0` by both tools;
- the three When calls of run2 `s0`, whose charge request came 1 ms after its step started, read `b1` by both tools.

The `Risk` port differs per run and is shown as `<port>`.

## What the variants show

- **Every call here sits in a Background row.** Both tools list the harness's two steps as Background rows `b0` and
  `b1`, as both tests share them. This is the ingest's guess, §3's F20, and both builds make it. So "a call made during
  a Background step" covers every call this producer makes.
- **5.35.0's Background readings are right.** It reads `b1` correctly whenever the When step's first call is not in
  that step's first millisecond (run2 `s0`). F8's fault is absent: 0 of 24 calls read none.
- **The 10 nested calls are not one of the three shapes.** The PSP and Risk calls are made 2 to 25 ms into their step.
  They are not F7, F8 or F11 by their own times. They differ only because their parent, the charge call, is F7.
  5.35.0's default call-tree order reads a call with the call it ran inside: `query flow` lists them indented under the
  charge call, in the Given section. This is the mechanism of §3's F25, which R1 also fixes.
- **`--chronological` leaves only F7.** Under it, 5.35.0 reads all 10 nested calls by their own time, and only the 5 F7
  charge calls differ.
- **The split holds with no Background at all.** Single-test runs (`jest -t`, so the other test has no steps to share)
  list the steps as rows `0` and `1`. There 12 calls differ: 4 F7 and 8 nested. With `--chronological`, only the 4 F7
  calls differ. The table:

| # | Run | Scenario | Call | Request id | Trace | Request | Response | Step it was made in: window [start, end) | Into step | 5.35.0 | New | Own shape | Background row | Why 5.35.0 reads it differently |
|---:|---|---|---|---|---|---|---|---|---:|---|---|---|---|---|
| 1 | single-card-1 | s0 (attempt 1) | POST http://localhost/graphql | 5d7b23aa | 0072eb29 | 11:52:42.650 | 11:52:42.752 | When the test runs [11:52:42.650, 11:52:42.741) | +0 ms | 0 | 1 | F7 | no | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 2 | single-card-1 | s0 (attempt 1) | GET https://psp.example.test/charges/c2 | 183db3e6 | 0072eb29 | 11:52:42.665 | 11:52:42.673 | When the test runs [11:52:42.650, 11:52:42.741) | +15 ms | 0 | 1 | none | no | nested in F7 call 5d7b23aa (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 3 | single-card-1 | s0 (attempt 1) | GET http://127.0.0.1:<port>/score/c2 | 4eba3f19 | 0072eb29 | 11:52:42.674 | 11:52:42.694 | When the test runs [11:52:42.650, 11:52:42.741) | +24 ms | 0 | 1 | none | no | nested in F7 call 5d7b23aa (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 4 | single-card-3 | s0 (attempt 1) | POST http://localhost/graphql | da2800d8 | 48503fa4 | 11:52:50.098 | 11:52:50.192 | When the test runs [11:52:50.098, 11:52:50.183) | +0 ms | 0 | 1 | F7 | no | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 5 | single-card-3 | s0 (attempt 1) | GET https://psp.example.test/charges/c2 | 2bc2993a | 48503fa4 | 11:52:50.106 | 11:52:50.114 | When the test runs [11:52:50.098, 11:52:50.183) | +8 ms | 0 | 1 | none | no | nested in F7 call da2800d8 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 6 | single-card-3 | s0 (attempt 1) | GET http://127.0.0.1:<port>/score/c2 | f0e998fe | 48503fa4 | 11:52:50.115 | 11:52:50.136 | When the test runs [11:52:50.098, 11:52:50.183) | +17 ms | 0 | 1 | none | no | nested in F7 call da2800d8 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 7 | single-flaky-1 | s1 (attempt 2) | POST http://localhost/graphql | a5650a93 | a71e376d | 11:52:54.010 | 11:52:54.057 | When the test runs [11:52:54.010, 11:52:54.050) | +0 ms | 0 | 1 | F7 | no | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 8 | single-flaky-1 | s1 (attempt 2) | GET https://psp.example.test/charges/c3 | 4a356c18 | a71e376d | 11:52:54.012 | 11:52:54.013 | When the test runs [11:52:54.010, 11:52:54.050) | +2 ms | 0 | 1 | none | no | nested in F7 call a5650a93 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 9 | single-flaky-1 | s1 (attempt 2) | GET http://127.0.0.1:<port>/score/c3 | c1d1895f | a71e376d | 11:52:54.013 | 11:52:54.016 | When the test runs [11:52:54.010, 11:52:54.050) | +3 ms | 0 | 1 | none | no | nested in F7 call a5650a93 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 10 | single-flaky-3 | s1 (attempt 2) | POST http://localhost/graphql | b4fa9596 | d322a58b | 11:53:01.770 | 11:53:01.815 | When the test runs [11:53:01.770, 11:53:01.809) | +0 ms | 0 | 1 | F7 | no | F7: request in its step's first millisecond; 5.35.0 reads the step before |
| 11 | single-flaky-3 | s1 (attempt 2) | GET https://psp.example.test/charges/c3 | 14ef7f5d | d322a58b | 11:53:01.772 | 11:53:01.773 | When the test runs [11:53:01.770, 11:53:01.809) | +2 ms | 0 | 1 | none | no | nested in F7 call b4fa9596 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |
| 12 | single-flaky-3 | s1 (attempt 2) | GET http://127.0.0.1:<port>/score/c3 | 5ee0073f | d322a58b | 11:53:01.773 | 11:53:01.776 | When the test runs [11:53:01.770, 11:53:01.809) | +3 ms | 0 | 1 | none | no | nested in F7 call b4fa9596 (its trace, inside its request-response); 5.35.0's call-tree order reads it with that call |

- **The recipe's own command changes nothing.** `--spans` and `--separate-setup`, with the capture folder as input, give
  the same 15 differences as the gate command, call for call.
- **F11 cannot occur in this producer.** All 168 lines of the 10 capture files written here have a timestamp, and the
  harness stamps every request when it starts.
- **F7 is the common case for Jest.** In 9 of the 12 test executions above (gate 5 of 6, single test 4 of 6), the
  charge call was made in the millisecond its When step started. The environment stamps the When step at
  `test_fn_start`, and the test's first `app.inject` reaches Fastify's `onRequest` within the same millisecond. §3's F7
  row says "Not seen in a real run". That holds for probe M's Playwright runs but not for this producer.

The tables of the two `--chronological` variants and of the recipe flags are in `tables.md`. Every reading is in
`compare-*.json`.

## Verdict

**On the letter, the gate passes. On the substance, the gate's exception list does not hold for this producer.**

On the letter: the 15 differences are all calls made during a Background step. Both tools turn the harness's two shared
steps into Background rows, so every call it makes has F8's shape as the gate defines it.

On the substance, F8's own fault never happens here (no call reads none under 5.35.0). Only 5 of the 15 differences are
one of the three named shapes: each is the charge call made in the very millisecond its When step starts (F7). The other
10 are not F7, F8 or F11. They are the PSP and Risk calls made 2 to 25 ms inside those F7 calls, which 5.35.0's call-tree
order reads with their parent, the mechanism of F25. The same 4-plus-8 split appears in single-test runs with no
Background at all, and `--chronological` removes every nested difference. F11 cannot occur, as every capture line has a
timestamp.

The new build is right on every one of the 24 calls in every variant: it reads each call into the step whose window holds
it. Both tools keep and drop the same calls. So no difference is a regression, and every one is a change the plan makes
on purpose (F7, and F25's reading of calls nested in an F7 call). For §8.4 to be true of the Jest harness as written, its
exception list should say "F7's shape, and the calls made inside an F7 call". F8 and F11 reach this harness only through
the Background guess and not at all, respectively.
