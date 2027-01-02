# Why a call has no test: the reason the ingest forgets (#181)

**Written:** 2026-12-27, at 5.35.2 (`895980fe`). **Checked again:** 2026-12-28, on 5.37.4 (`6d0f51be`), which fixed #179 and brought
the reader this plan builds on. The scripts behind §2.1 to §2.4 and §2.6 print the same there, but for the two numbers #179 was about
(RUN, `on-5.37.4.txt`). The prototype is cut on that release, and §4 ran there.

**Status: green-lit in full on 2027-01-02** by the owner ("implement the plan in full, going with your recommendations"), every question of
§11 as recommended. **R1 and R2 shipped as 5.46.0**; R3 follows. §12 is the record: what was built, and where it differs from the
sections below, which stand as they were written.

Evidence labels: **RUN** (measured here on 2026-12-27 and 28; each has its script and output in
[`UNATTRIBUTED_REASON_PLAN.harness/`](UNATTRIBUTED_REASON_PLAN.harness/README.md)), **READ** (in the source at `6d0f51be`,
`file:line`, or the wiki at `783354e`, by section), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from an issue).
IP is `src/Kronikol/Ingestion/IngestPipeline.cs` and IA is `src/Kronikol/Ingestion/IngestAttribution.cs`. "The #179 plan" is
`ATTRIBUTION_COUNTS_PLAN.md`, which shipped as 5.37.4. This plan is built on its reader (§3.2).

[#181](https://github.com/lemonlion/Kronikol/issues/181) reports that a host drops its database tap's unattributed traffic to
keep start-up noise out of the report, and loses calls its tests made. `DropUnattributed` gets the record and nothing else. A call
that two running tests both claimed looks to it exactly like a call made before any test began. In one parallel run it dropped
1,042 database records, every one made inside a test window. One number covered both kinds, so it read like start-up noise. The issue
asks for the reason in the predicate, or an option that drops only what ran outside every test, or a diagnostic that splits the
two. A comment of 2026-10-22 says that 5.3.0's setup window covers declared start-up traffic, and leaves the issue open for the
contested calls.

The issue is right, on every point that can be checked here. The filter is where it shows, and the fault is one step earlier. For
every call, the ingest works out whether a test was running, how many, and which of them claimed the data. Then it keeps one bit:
the call has a test, or it has none. Everything after that reads the bit.

## 0. Summary

1. **The issue holds up (RUN).** On 5.37.4, as on 4.31.0, its script loses the test's own call and shows two empty tests (§2.1).
2. **Five readers go wrong once the reason is gone (RUN).** The host's filter is one. The others are the two counts, the fold named
   "Traffic outside any test", the test's own scenario, which says "No interactions captured for this scenario", and whatever compares
   the run with another: the history says the test's behaviour changed, and `query diff` that Redis is no longer tracked (§2.2, §2.4).
3. **So keeping the calls is not enough.** A host that stops dropping contested calls finds them under "Traffic outside any test",
   and the tests that made them still show none (§2.2).
4. **Two of the issue's ideas have a gap (RUN).** Its workaround reads each record's own time, so a contested call answered after
   its tests ended is dropped whole. An option that can only drop what ran outside every test cannot drop a health probe that ran
   beside one, and probes are the option's other documented use (§2.3, §3.7).
5. **Could the call be given to the right test instead? Not safely (RUN).** The obvious rule gives it to the test whose request the
   calling service was handling. Graded on the reference consumer's reports, where the true test of every call is known, that rule
   is wrong in 253 of the 2,085 contests it decides, 12%, and leaves the other 3,684 undecided (§2.5). It is not in this plan.
6. **The fix is to keep the reason and say it, in three releases (§3):**
   - **R1, a patch.** The two counts say how many of their records were made during tests, and how many of those more than one test
     claimed: `1042 unattributed interaction record(s) dropped by DropUnattributed, 1042 made during tests (…)`. A host sees the
     loss without changing anything. R1 also makes good a promise of `SetupWindow` that breaks when the start-up shares the tap's
     fallback id (§2.6), and has the line that names a contest count a contested call whole (§3.2).
   - **R2, a minor.** A new option, `DropUnattributedWhen`, takes the record and the reason, so a rule can drop the noise and leave
     the tests' calls.
   - **R3, a minor, and the owner's call.** A test whose calls were contested says so on its scenario, and history stops reading
     the missing calls as a change.
7. **Prototyped (RUN).** R1, R2 and the history half of R3 run on 5.37.4. R1 changes 194 lines and R2 49, comments counted and
   tests not. Their 56 test cases pass, 22 of R1's 32 fail without R1, and all 23 mutations are caught (§4). On 9,600 generated
   ingests nothing differs from 5.37.4 but what this plan names, and the reasons and figures agree with a second reading of the rules.
   None of the 924 ingest tests run beside them fails (§4.5).
8. **Seven questions for the owner** (§11; Q5 is settled). Q1 to Q3 change the work: the shape of the option, whether the old option
   should stop being asked about contested calls, and whether R3 belongs here.

## 1. The report, claim by claim

| The issue says | What was found |
|---|---|
| `DropUnattributed` is asked about every record still unattributed after the claims and window passes, those made inside test windows included | True (RUN, probe `a`; READ, IP:1172 and IP:1275-1290). It is asked after the wire and span views are merged too, since 3.22.3 |
| A call two in-flight tests claim goes on to the window pass, and stays unattributed while their windows overlap | True under `ExclusiveOnly`. Under `InnermostWins`, the default, the window pass gives it to the test that started last, so the filter is never asked (RUN, probe `l`) |
| That happens whenever a test roams over shared data and claims it, as `AttributeByClaims`'s remarks advise | True (READ, IA:288-291). The same remarks say such a test belongs in a serial pass, which avoids it |
| The predicate gets only the record, and nothing on it says which pass left it, or why | True (RUN: the issue's script prints every field; they differ in id, address and time only) |
| The diagnostic gives one number for both kinds | True (READ, IP:1319). So does the line beside it, `N interaction record(s) could not be attributed to a test.` (IP:1187), which the issue does not mention |
| 1,042 records dropped in one run, every one inside a test window | Not checkable here: the capture is the owner's. It fits the code, and #75 counted 784 on a parallel suite with the same two taps (ISSUE) |
| The report showed none of them | True of the shape (RUN, probe `a`). The page goes further: each test says "No interactions captured for this scenario." |
| A host can work around it by working out the windows inside the predicate | Partly. Done record by record it drops a slow contested call (§2.3, probe `d`) |
| (comment) `SetupWindow` keeps start-up traffic away from the predicate | True (READ, IP:1280; `RUN_WINDOW_PLAN.md`), but for the case in §2.6. What is left for the filter is traffic between tests, traffic beside them, and contested calls |

## 2. What happens today

### 2.1 The repro

The issue's script, unchanged on 4.31.0 and on 5.35.2 with one line added to ask for the plain JSON it reads (5.x writes the
compressed file), prints the same diagnostics:

```
Other: 2 interaction record(s) matched the claims of more than one in-flight test and were left for window attribution; most contested: t1 × t2 on "cust-1" (2).
Other: WindowAttribution ExclusiveOnly: 1 interaction record(s) fell inside more than one test window and stayed unattributed.
DroppedUnattributed: 4 unattributed interaction record(s) dropped by DropUnattributed.
t1: 0 interaction record(s)
t2: 0 interaction record(s)
```

(The `1` where two records stayed is #179. 5.37.4 says `2` there, and the rest is the same.)

### 2.2 Five readers of one lost fact

Probe `a` drops the tap's unattributed records, probe `b` keeps them. Each has one start-up call, one call that `t1` and `t2` both
claim, and one that both ran beside and neither claims (RUN).

| Reader | What it is told, or says | What the ingest had worked out |
|---|---|---|
| The host's filter | the record | why it has no test |
| The two counts | `6 … dropped by DropUnattributed.` or `6 … could not be attributed to a test.` | 2 were made before any test, 4 during tests, 2 of those claimed by both |
| The fold (`b`) | all six records are under "Traffic outside any test" | four were made inside two tests |
| The test's own scenario (`a` and `b`) | the page: "No interactions captured for this scenario."; `query flow`: "(no tracked calls in this scenario)" | a call naming its data was captured while it ran |
| A comparison with another run | the history: "same status, different calls: … gone: orders-api>redis GET /orders:cust-{n} OK" (§2.4); `query diff`: "redis 1 → 0 calls … no longer tracked" | the call was made, and contested in this run |

The claims pass does name its three worst contests, once per run, in an `Other` entry. Nothing ties a contest to the records dropped,
the fold or a scenario.

The `ExclusiveOnly` line gives part of the answer since 5.37.4 made its number right: for probe `a`, 4 records fell inside more than one
window. It does not say how many of those the filter took, and it is there in that mode alone. A query answer also hides it behind a
contest, since it prints the first entry of each kind (`(×2; summary --json lists all 2)`, RUN, `history-r3-prototype.txt`).

### 2.3 Cases the issue does not show (RUN)

| Probe | Case | Today |
|---|---|---|
| `d` | The issue's workaround, with a contested call whose answer came after both tests ended | The request is inside two windows and kept. The answer is outside every window, so the rule says drop, and dropping either half takes the other. The whole call goes |
| `e` | Claims on, window pass off, a call inside one window that no claim matches | Asked about. "Outside" and "inside several" are not the only two answers |
| `f` | A test that started and never reported its end, and a call after the last record seen of it | Asked about, and outside every window: a window with no `end` stops at the last record seen (IA:49-50), on purpose |
| `g` | A call made just after its test ended, with the next not yet begun | Asked about, outside every window |
| `h` | A call naming a test the tests file does not hold, made inside two windows, with a fold | Asked about |
| `i` | The wire and the span view of one contested call, neither naming its test, merged | Asked about once per half, by the wire record's pair id |
| `j` | A predicate that says yes to the answer alone | The request goes with it |
| `m` | A query for every order: the request names nobody's data, and the answer holds a customer two running tests claim | Asked about. The claims pass read the answer by itself, so its line says 1 of the call's 2 records |
| `n` | The same query made before any test began, and answered while both ran | The same, though no test was running when it was made |

`d` decides the design: the reason has to be the call's, taken from its request. `n` decides an order: when a call was made comes before
who claims its data. `f` and `g` are limits of any reason built on test windows (§9). (`m` and `n` are in `probes/by-answer.cs`.)

### 2.4 What it does to the history (RUN)

One test makes the same two calls in every run. In the last of seven runs a sweep that claims the same customer runs beside it, so
its Redis call is contested, and the host's filter takes it. `kronikol query history` then says of the test:

```
behaviour-changed  PPPPPPP    same status, different calls: calls 2 in run-5 to 1 now; gone: orders-api>redis GET /orders:cust-{n} OK
```

The next run, with no sweep beside it, reads `alternating`, since the call is back. So one contested run costs two false verdicts.
When the sweep runs beside it in every other run, the verdict stays `alternating`. The test never changed. #75
measured this on a parallel suite: 388 of the 1,494 lines of evidence behind its verdicts were Redis and MongoDB calls coming and going
this way (ISSUE). 3.22.3 fixed the calls that have a span twin. The wiki says of the rest: "Redis has no OpenTelemetry span in most stacks, so a
contested Redis wire record is still dropped."

### 2.5 Giving the call to a test instead: measured, and rejected (RUN)

If a contested call could be given to the right test, none of this would matter, so that was tried first. A database call is made
by a service while it handles a request, and an HTTP tap knows whose request that is. `InFlightIdentityRegistry` uses the idea live
and calls itself a best guess with several workers. At ingest the whole timeline is known, so the rule can be stricter: give the call
to the claimant whose request the calling service was handling, when exactly one claimant has one.

It was graded on seven reports of the reference consumer's CI run of 2026-12-27, whose in-process tracking knows the true test of
every call. The service's own calls had their test hidden, as a database tap sees them. Three lanes run tests side by side. For every
call made inside two or more tests, each other running test was taken in turn as the rival claimant.

| Lane | Contests | Right | Wrong | Left: both have a request open | Left: neither has |
|---|---|---|---|---|---|
| LightBDD, in memory | 2,157 | 596 | 91 | 1,413 | 57 |
| LightBDD, in Docker | 1,486 | 573 | 22 | 857 | 34 |
| Reqnroll, in memory | 2,126 | 663 | 140 | 1,279 | 44 |

Of the 2,085 contests it decides it gets 253 wrong, 12% (4% to 17% by lane), and it leaves 3,684 of 5,769. A wrong answer files one test's
call under another, which is what `ExclusiveOnly` exists to avoid. Each wrong answer is a call the service made outside every request
of its own test: work that outlives the request that started it. A browser suite has such work too. It also has fewer requests open at
once than these in-process suites, so it might leave less undecided, which nothing here measures. The rule stays out. The ingest cannot
say whose a contested call is, so it has to say that it cannot.

The same grading, with every running test a candidate, puts the default rule (`InnermostWins`, the test that started last) at 336
wrong of 811 on the first lane and the live registry's rule at 197 of 811 (§8).

### 2.6 A start-up kept under the tap's own id (RUN)

Found by the session on #179 after this plan was first written, and left to this plan. `SetupWindow` promises that the start-up it keeps
is not folded and never reaches `DropUnattributed` (IP:216). The pipeline knows the start-up by its scenario's id alone. A host may give
it the id its tap writes on calls it cannot name, as the wiki does for the fold (`new UnknownTestFold("Traffic outside any test",
"session")`). Then every step after the run window takes the start-up for such calls. On 5.37.4 (`probes/setup-id.cs`,
`probes/setup-answer.cs`, and the facts for the fourth row):

| | An id of its own | The tap's fallback id |
|---|---|---|
| With a filter that takes the tap's calls | asked about the run's call; the start-up is drawn | asked about both; the start-up's scenario is gone, while `SetupRecords` still says 2 |
| The unattributed line | `2 …` | `4 …`, the start-up's among them |
| With a fold | the run's call is in the fold | the run's call is drawn inside the start-up |
| The Setup partition | ends with the start-up's last call | ends after the run's calls under that id |
| A start-up call answered during a test that claims its data | whole, in the start-up | its answer is filed under that test; where two tests claim it, it is counted as contested |

The last row is a seeder that reads every customer back as the first test begins. This plan's first prototype told the start-up apart in
the filter, the count, the fold and the partition, and missed it. The generated ingests of §4.5 found it.

## 3. Design

### 3.1 The reason

```csharp
public enum UnattributedReason
{
    OutsideAnyTest,  // no test was running when the call was made
    Contested,       // two or more running tests claimed its data, so it is a test's own call
    DuringTests,     // a test was running, or several, and nothing said whose the call is
    UnknownTest,     // it names a test the tests records do not hold (asked about only with a fold)
    NoTimestamp,     // nothing says when it was made
}
```

- **It is the call's.** A response has its request's reason, however late it came. A response whose request is not in the capture is
  judged by its own time.
- **It is asked at the end**, after the merge, because a span twin can still name a call.
- **When the call was made comes first.** Two tests can claim the answer to a call that was made before either began (probe `n`). That
  is start-up traffic, so it is `OutsideAnyTest`. The first prototype said `Contested`, and counted it as made during tests.
- **`Contested` before `DuringTests`**: a contested call was made during tests too, and the more exact word wins.
- **`DuringTests` covers one test and several.** The issue names "inside several windows". With the window pass off a call can sit
  inside one window and still have no test (probe `e`), and a host's rule wants the same answer for both.
- **`OutsideAnyTest` is spelled like the fold's id**, `outside-any-test`. It says that no test was running, not that no test caused the
  call (§9). A test that failed and waits for its retry is not running: since 5.37.4 each attempt has a window of its own.
- Internal in R1, public in R2.

### 3.2 Where it is worked out

5.37.4 brought one internal reader, `TestsInFlight`, that says for any record how many tests were running the moment its call was made:
none, one, several, or no timestamp. It is keyed by pair id and holds times, not records, so it can be asked after the merge has copied
them. That is what this plan needs, and a second reader of the time would be a second rule.

This plan adds:

- **The reader is built with the window pass off too** (`Attribute`, IP:1113-1190). 5.37.4 builds it only for that pass.
- **A reader beside it, `ContestedCalls`, says which calls two running tests claimed.** It is kept the same way, by pair id, or by
  reference for a record that has none, which no pass copies while it has no test. The claims pass fills it (IA:310-407).
- **One local function maps the two to a reason.** It is the only place that does.
- **The line that names a contest is counted from `ContestedCalls` too**, once the claims pass is over. 5.37.4 adds its number up on the
  way and leaves out the request of a contested answer, as the wiki says it does: for probe `m` it says 1 record where 2 stayed. With
  one reading behind both, a call that two running tests contest counts alike in that line and in R1's. #179's session left this to R1,
  and one of its facts then reads the rule the new way.
- **The reason is asked before the count writes a record again.** 5.37.4 blanks a test id of white space in the loop that counts what is
  left, which makes a new record, and a contested record with no pair id is known by reference alone.

The split was agreed with #179's session. Its release owns the time reader, both passes and the `ExclusiveOnly` line. This plan owns the
reason, the filter, the dropped and unattributed lines, the start-up of §2.6 and the last gap in the line that names a contest.

### 3.3 R1: the two counts say how many were made during tests

| | Line |
|---|---|
| Today | `4 unattributed interaction record(s) dropped by DropUnattributed.` |
| R1 | `4 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests (2 claimed by more than one test).` |
| R1, none made during tests | `4 unattributed interaction record(s) dropped by DropUnattributed.` |
| Today | `6 interaction record(s) could not be attributed to a test.` |
| R1 | `6 interaction record(s) could not be attributed to a test, 4 made during tests (2 claimed by more than one test).` |

- **Nothing made during tests: the line is word for word today's.** Every serial suite, and every fact and script that compares it
  whole on such a run, sees no change.
- **"Made during tests"** counts `Contested` and `DuringTests`. `UnknownTest` and `NoTimestamp` are not in it.
- **The half that goes with its partner is counted with its call.**
- **The words are short because two readers cut them.** A query answer's header keeps 160 characters of an entry
  (`QueryCommand.cs:443`) and `summary` keeps 90 (`QueryCommand.Overview.cs:209`). At 1,042 records `summary` still shows `1042 made
  during test…` (RUN, `lines-at-1042-prototype.txt`). The first draft, "1042 of them made while a test was running", was cut at `made wh…`.
- `kronikol ingest` prints the same lines. The CLI sets neither claims nor `ExclusiveOnly`, so there it splits only the traffic of an
  ingest without `--attribute-by-window`.

**The start-up is left alone, whatever id it is kept under (§2.6).** Where its id is also `WindowAttributionFallbackId`, its records go
by a private id from the run window (IP:1012) until the replay (IP:611), and then take the host's id back. Every step in between already
leaves a start-up with an id of its own alone, so none of them changes, and no other host sees a change. Two other ways were tried.
Refusing such a window, in the #179 plan, would have cost a host with no filter a start-up it sees today. Telling the start-up apart by
its phase, step by step, missed the claims pass.

### 3.4 R2: the filter is told why

```csharp
/// As DropUnattributed, and told why no test was given the interaction.
public Func<InteractionRecord, UnattributedReason, bool>? DropUnattributedWhen { get; init; }

DropUnattributedWhen = (record, reason) => record.ServiceName == "redis" && reason == UnattributedReason.OutsideAnyTest,
```

- **Asked about the same records as `DropUnattributed`**, each with its call's reason, and answered the same way: `true` drops the
  record and its partner, and a rule that throws keeps the record and is named in a diagnostic.
- **Both options set: a record goes when either says so.** Neither is ignored, and the order does not matter. The line then names
  both.
- **A property cannot be overloaded**, so the issue's "overload taking `(InteractionRecord, UnattributedReason)`" has to be an option of
  its own.
- **`DropUnattributed` keeps its behaviour** and its place: with one worker, two tests share at most the instant in which one ends and
  the next begins, so it is hardly ever asked about a contested call. Its documentation points at the new option for parallel runs (Q2).
- **The advice on the fold changes with it.** What a host now keeps lands in the fold, so the wiki's example takes a name that is true
  of all of it, "Traffic no test was given", in place of "Traffic outside any test".
- No CLI flag, as for `DropUnattributed`: a predicate is not a command-line argument.

### 3.5 R3: the test says its calls were contested, and history does not blame it

R1 and R2 tell the host. The reader of `t1` still finds "No interactions captured for this scenario.", and history still reports a
change nobody made. R3 is for them.

- **`Scenario.ContestedCalls`**: how many calls named this test's data while another test that claims it ran too, and so are not under
  it. Set by the ingest for each claimant of each call whose reason is `Contested`, so there is one rule.
- **A retried test counts its last attempt's calls**, as its scenario shows them: the ingest leaves an earlier attempt's calls out
  (`DropEarlierAttempts`, IP:1197-1222), and a contested one has no test to be left out by.
- **Contested calls only.** A call made beside four tests that none of them claimed would mark all four, and in a suite with a health
  probe that is every test. A claim is the test's own word that the data is its own.
- **The page** says it under the scenario, in place of "No interactions captured" when there is nothing else, for example: "2 calls
  that name this test's data were made while another test that claims it ran, so they are under no test."
- **`query flow`, `query scenarios` and `Failures.md`** say it where they now say there are no calls. A failing test whose calls were
  contested is where it matters most. **`query diff`** says it beside a service whose calls fell, which it now calls no longer tracked.
- **The data files** carry `contestedCalls` on a scenario, only where it is above zero, as `notATest` is written only where it is
  true: JSON, XML and YAML, both schemas, the merge reader and the query's index.
- **History records no fingerprint for that scenario in that run.** The format already has a value for that: the writer stores an empty
  string where a set is missing (`HistoryLedgerWriter.cs:567`), and the analyzer skips such a point both as the run it judges and as
  the run it compares with (`HistoryAnalyzer.cs:612-617`). So there is no format change and no new history rule. A ledger
  line cannot say why a set is missing, so the report and the query, which hold the scenario, say it: its calls were contested in this
  run and were not compared.
- **And none under any earlier rule.** A run also records its fingerprints as earlier history rules would have made them, worked out
  again from its raw calls (`HistoryBridges.Under`). The first prototype blanked today's rule alone, and the short set came back there
  (RUN, `history-bridges-5.37.0.txt`). With one shard of a run still on 5.16.0, the folded line takes that shard's rule, and the clean
  run after a contested one reads `alternating` again. And two contested tests among 1,002 made the run write two rules out in full,
  358 KB of fragment in place of 188 KB. Three lines in that one function settle both. The bridges to a consumer's own earlier
  patterns are made there too (READ).
- **The cost:** a scenario contested in every run never gets a behaviour verdict. That is the truth about it, and the wiki's advice
  stands: a test that claims everything belongs in the serial pass.

The history half was prototyped, in 40 lines with the counting of contested calls (RUN, `history-r3-prototype.txt`), on the ledgers of
§2.4:

| The run | 5.37.4 | R3 |
|---|---|---|
| Contested, after six that were not | `behaviour-changed`, `gone: orders-api>redis GET …` | no verdict |
| The clean run after it | `alternating`, `new: orders-api>redis GET …` | no verdict |
| Contested in every other run | `alternating` | no verdict |
| Then a run where the test really makes another call | not run | `behaviour-changed`, compared with run-6, the last run that was not contested, and both calls named |

### 3.6 What does not change

- Which records the passes place, and which records the filters are asked about, but for a start-up kept under the tap's id (§2.6).
- `DropUnattributed`, `FoldUnknownTestsInto`, `SetupWindow` with an id of its own, and the run window.
- The `ExclusiveOnly` line. In the line that names a contest the number alone can change, for a call contested by its answer (§3.2).
- An ingest where nothing unattributed was made during tests: neither line changes. Nor does any record the ingest replays, or any other
  diagnostic (RUN, §4.5).
- Kronikol4J, which has no ingest layer. Each release adds a ledger line saying that nothing is ported; R3's data-file key goes in it
  too, as `notATest` did.

### 3.7 Considered and not taken

| Idea | Why not |
|---|---|
| An option that drops only what ran outside every test (the issue's second) | It serves the seeder and not the health probe, which also runs beside tests. `DropUnattributedWhen` does both in one rule |
| The reason as a property of `InteractionRecord`, read by the predicate hosts already have | One option instead of two, but the record is the capture's line format, and records compare by value: a host's rule that looks the record up in a set of its own would stop matching. Null everywhere but inside the predicate, too (Q1) |
| Writing `attributionSource` on ingested calls, which in-process calls have and ingested ones leave null | The parties table and each call's cause are worked out from that field (`PartyResolver.cs:134`, `:217`; `CallGraphBuilder.cs:49`), so filling it changes both for every ingested report. It belongs with #180, on its own evidence |
| `DropUnattributed` no longer asked about contested calls | It would fix every host at once. It also changes what an existing option does without the host touching it, which is a major here (Q2) |
| A second fold for the calls made during tests | A scenario of its own says little that a true name for the one fold does not (Q6) |
| Deciding the contest by the request in flight | Wrong 12% of the time (§2.5) |

## 4. Tests, in the order they are written

Every fact is written first and run red. Messages are compared whole. The facts are in the harness (`facts/`) as they ran against the
prototype, on 5.37.4. They write the data file alone, since a page for each would be most of their time.

### 4.1 R1, `UnattributedLinesTests`

| # | Fact | Without R1 |
|---|---|---|
| 1 | The dropped line says how many records were made during tests (the issue's repro), and counts both halves of a call whose answer alone two tests claim. The line that names the contest gives the same number | red |
| 2 | The unattributed line says it too, and of a lone record whose test id is white space | red |
| 3 | Lines about traffic outside every test read as they did, both of them: a start-up call, one answered during tests that claim its answer, and a call between two attempts of a retried test | green, the guards |
| 4 | A call both tests ran beside and neither claimed is counted, without a contest | red |
| 5 | A call inside one test, with the window pass off, is counted | red |
| 6 | A call answered after its tests ended is counted by its request: once contested, and once claimed by nobody, which is the case that reads the time | red |
| 7 | A response with no request in the capture is counted by its own time | red |
| 8 | A call naming a test the tests records do not hold is not counted | green, a guard |
| 9 | A call with no time is not counted, unless two tests claim its answer | green, a guard; red where they do |
| 10 | A call captured from both sides is counted once, after the merge | red |
| 11 | A query answer keeps the figures (through `kronikol query failures`) | red |
| 12 | The half that goes with its partner is counted with its call, whichever half the rule named | red |
| 13 | The start-up a setup window kept is not asked about or counted, under an id of its own and under the tap's. Answered during a test that claims its data, or two, it stays whole and is not called contested | red; green for the answer under an id of its own, a guard |
| 14 | A call made during the run does not join the start-up under either id: not its scenario, with a fold, and not its Setup partition. One that names the start-up's scenario itself does, as today | red under the tap's id; green under its own and for the last, the guards |

The fourteen facts are 32 cases: 22 red and 10 green without R1, each red one on its own assertion (RUN).

### 4.2 R2, `DropUnattributedWhenTests`

| # | Fact |
|---|---|
| 15 | Both halves of a call are asked about with the call's reason, in either file order: eleven cases, over every reason, late answers, and answers that two tests claim where nobody claims the request |
| 16 | A call inside one test with the window pass off was made during tests |
| 17 | A response with no request in the capture is judged by its own time |
| 18 | A contested record that stands alone (no pair id, or no request in the capture) is contested |
| 19 | Dropping what ran outside any test keeps both halves of the calls made during tests, those answered late included |
| 20 | A call a pass placed is never asked about |
| 21 | With both options a record goes when either says so, and the line names both |
| 22 | An option that throws keeps the record, names itself, and leaves the other its say |
| 23 | A call captured from both sides has its wire half's reason |
| 24 | The start-up a setup window kept is not asked about |
| 25 | A merged call whose span names no test of the run is `UnknownTest`, and not counted as made during tests: its span says whose it was |
| 26 | A call after the last record of a test that never ended is outside any test, and so is one between two attempts of a retried test: pinned as what they are |
| 27 | The reasons agree with a reading of the rule written apart from the pipeline, over random captures: calls paired, alone, untimed and named, answers with claims of their own, tests that ran twice, the calls in any file order. All five reasons have to turn up, and each of those shapes |

### 4.3 R3

| # | Fact |
|---|---|
| 28 | Each claimant of a contested call counts it once, a test that claimed nothing counts none, and a retried test counts its last attempt's |
| 29 | A contested call that a span twin named is not counted |
| 30 | The data files carry `contestedCalls` only where it is above zero, validate against both schemas, and survive `kronikol merge` |
| 31 | A contested run between two that were not: no verdict on it and none after it. Red today: `behaviour-changed`, then `alternating` |
| 32 | Every other run contested: not `alternating`. Red today |
| 33 | A real change in a run that was not contested still reads `behaviour-changed` |
| 34 | `query flow`, `query scenarios`, `query diff` and `Failures.md` say it |
| 35 | Playwright: the scenario says it, with calls and with none, in both themes and at phone width, and a scenario with no contest is unchanged |
| 36 | A contested scenario has no fingerprint under any rule its run is bridged to, and makes no bridge spell out the other scenarios. Folded with a shard on an earlier rule, it costs the next run no verdict. The first prototype failed all three |

### 4.4 Mutations (RUN on the prototype)

Each was compiled into one build and switched on alone, against the 56 test cases of §4.1 and §4.2. With none on, all pass.

| # | Mutation | R1 cases that fail | R2 cases that fail |
|---|---|---|---|
| M1 | A response is judged by its own time, as the issue's workaround judges it | 3 | 5 |
| M2 | The claims pass's word is not kept | 13 | 7 |
| M3 | A call naming an unknown test is judged by its time | 1 | 3 |
| M4 | A call with no time reads as outside any test | 1 | 3 |
| M5 | One running test reads as none | 1 | 1 |
| M6 | The half that goes with its partner is counted as start-up traffic | 2 | 0 |
| M7 | The split is written when there is nothing to split | 6 | 2 |
| M8 | The unattributed line is not split | 6 | 0 |
| M9 | With both options set, only the older one is asked | 0 | 2 |
| M10 | A rule that throws drops the record | 0 | 1 |
| M11 | The diagnostic names the wrong option | 0 | 1 |
| M12 | When a call was made is read only with the window pass on | 1 | 1 |
| M13 | A contested call is known by its record, which the merge copies | 11 | 6 |
| M14 | A contested record with no pair id is forgotten | 1 | 1 |
| M16 | The dropped line names one option of two | 0 | 1 |
| M17 | The start-up goes by the tap's id while the steps run (5.37.4) | 5 | 0 |
| M18 | The start-up does not get its host's id back | 4 | 0 |
| M19 | The start-up goes by a private id whatever id its host gave it | 1 | 0 |
| M21 | A contested call stays contested when its span named somebody | 1 | 3 |
| M23 | The reason is asked after a white-space id is blanked, which makes a new record | 1 | 0 |
| M24 | A retried test runs from its first start to its last end (as before 5.37.4) | 1 | 2 |
| M25 | A contest is asked about before when the call was made | 1 | 2 |
| M26 | The line that names a contest leaves out the request of a contested answer (5.37.4) | 1 | 0 |

At first no R1 fact caught M1 or M4, and nothing caught M6. The second cases of facts 6 and 9, and fact 12, were added for them. (There is
no M15, which was M13 again, and no M20 or M22, which broke code that R1 no longer has.)

### 4.5 What else ran on the prototype, and what runs before each tag

- **9,600 generated ingests**, each run on 5.37.4 and on the prototype under the same random options (`generated/`). They mix claims, both
  window modes, the merge, a fold, a rule given through either option, a start-up under either id, retried tests, and calls that share a
  pair id. Nothing differs but what this plan names. Every reason a rule was told agrees with a second reading of the rules, written in
  Python on the one that #179's session made for its own release. So does every figure in the two lines, in the 9,279 captures where the
  reading can tell it. Run against the mutations, that reading notices 19 of the 21 it was tried on; the other two need a case the
  generator does not make, and the facts catch them.
- **924 existing ingest tests**: the 34 classes under `Ingestion/` that need no other project, #179's own among them. None fails.
- The rest of the core suite and the end-to-end suite were not run on the prototype.

Before each tag: the facts red first, the mutations, the generated ingests, the harness's probes again against the package from a local
feed, the core suite, the end-to-end suite, and `release.slnf` in Release. The existing facts that read these two lines are
`IngestAttributionTests.cs:703-704`, `:1174` and `RunWindowSetupTests.cs:339`. None has a record made during a test, so none moves.

## 5. Releases

| Release | What | Bump | Why |
|---|---|---|---|
| R1 | §3.2 and §3.3, facts 1 to 14 | patch | A bug fix with nothing new to call. The line's text grows on runs that lose calls made during tests, which the changelog says, for hosts that read the text |
| R2 | §3.4, facts 15 to 27, the wiki's example | minor | A new option and a new public type |
| R3 | §3.5, facts 28 to 36 | minor | A new member, a data-file key and a line on the page |

R1 waits for nothing now: #179 shipped as 5.37.4, and the patches are cut on it. If `src/Kronikol/Ingestion/` changes before R1 starts,
they are cut and run again. R1 needs none of the answers in §11. Green-lit together, R1 and R2 can go out as one minor release: they
change the same method, and every release costs a full run of the suites. Version numbers are claimed at push.

## 6. Documentation

| Where | Change | Release |
|---|---|---|
| IP:153-167 (`DropUnattributed`), `DiagnosticEntry.cs:23-27` | what the counts say; `DropUnattributed` is also asked about calls made during tests, and what to use then | R1, R2 |
| IP:203-225 and :332-341 (`SetupWindow`) | give the scenario an id no capturer writes, or the run's unattributed calls are drawn in it when there is no fold | R1 |
| IA:284-292 (`AttributeByClaims`), IP:126-151 | what becomes of a contested call, and how a host keeps it | R2 |
| Wiki, Ingesting External Captures, "Dropping traffic nobody asked for" | the example for parallel runs uses `DropUnattributedWhen`; the five reasons; the old example said to be for a suite with one worker | R2 |
| Wiki, same page, "Programmatic" and "Diagnostics"; Diagnostics and Debugging, "Structured diagnostics" | the fold's name; the two lines | R1, R2 |
| Wiki, same page, "Attribution without a test id" | a call whose answer alone two tests claim is contested whole (the page says "contested by itself", as 5.37.4 counts it); how a host keeps a contested call | R1, R2 |
| Wiki, Integration TcpTap Extension, "Attribution" | what the live registry's guess is worth with several workers (§8) | R2 |
| Wiki, Generated Reports, the scenario's fields, and Cross-Run History, "The verdicts" | `contestedCalls`; a contested run is not compared | R3 |
| `CHANGELOG.md`, `PLANS_STATUS.md`, Kronikol4J's ledger | each release | all |

## 7. What it touches of other plans

- **#179** (5.37.4) brought the reader (§3.2) and stopped a loss next to this one: a contested request and its answer now stay together,
  where a filter could drop the request and take along an answer that a claim had placed. It also gives a retried test a window for each
  attempt. A call made between two attempts used to go to the test and be left out with its first attempt. It has no test now, so the
  unattributed count can rise on a run with retries, and R1's line then says that those calls were not made during tests.
- **`PHASE_FROM_STEPS_PLAN.md` Q8** (open: should a claim found in an answer alone claim the whole call?). Either answer leaves this plan
  as it is, since a contested answer already makes its call contested here.
- **#180** (a host cannot read what attribution did): its counts are not here. `UnattributedReason` is the natural key for them (Q7).
- **#216** (in-process background calls under one count): the same fault on the other side of the house, and not touched. Its groups,
  start-up, hosted services and lost during the run, are not these reasons.
- **#75**: closed. R3 is for the half its fix could not reach.
- **#240** (5.37.0) rewrote the ingest's steps and the order it draws a run in, after this plan was written. Nothing found here moved.
- **#233** (5.35.4) made the filter's error line write the address through `RecordedUri.Visible`. The new option's line does too.
- **#230, #231, #246** (history): R3 adds one block to `HistoryRunBuilder` and three lines to `HistoryBridges`, and changes no format. It
  applies on 5.37.4, after #230 and the first part of #246.
- **Open branches.** On 2026-12-28 the patches merged, file by file, with what #177, #194, #196, #231 and #246 change in the same files,
  but for one spot: R3's three lines in `HistoryBridges` against one of #246's three branches (RUN, `on-5.37.4.txt`).

`ROADMAP.md` gets its row when the plan is green-lit, beside the other ingest rows of stage 1, since other sessions are editing it.

## 8. Found on the way

- **`kronikol ingest --allow-empty` writes nothing and says it did (RUN).** On an empty capture it prints `Kronikol: reports written to
  …\out` and exits 0, and there is no such folder. The help says "Generate even when nothing was ingested". `ReportGenerator` returns when
  there is no scenario (`ReportGenerator.cs:222`), so `AllowEmpty` only skips the pipeline's own early return (IP:679), and
  `IngestResult.Generated` reads true (Q8).
- **The wiki offers the live registry "for concurrent suites"** (Integration-TcpTap-Extension.md:129), and the code calls it a best
  guess. In §2.5's grading its rule was wrong for 24% of the calls on the two LightBDD lanes (395 of 1,640). R2's documentation can
  give the figure.
- **A capturer's fallback id with no fold becomes a scenario named after it** (RUN, probe `c`). The #179 plan notes it too.

## 9. What a reason cannot say

- **A test's late call.** One made after its `end` record is `OutsideAnyTest` (probe `g`). In-process tracking calls these background
  calls for the same reason.
- **A crashed test's last calls.** With no `end` record, a window stops at the last record seen (probe `f`), so a crash cannot claim
  the rest of the run. Calls after it are `OutsideAnyTest`. The run already says how many tests never reported an end. A host that wants
  those calls keeps `OutsideAnyTest` traffic too.
- **Anything about a run with no tests records.** There are no windows, so every call with a time is `OutsideAnyTest`, also where the
  reporter ran and wrote nothing.
- **Whose a contested call is** (§2.5).
- **The owner's 1,042.** The capture is not here. R1 would print `1042 made during tests`, and how many of those were claimed by more
  than one test, which the issue does not give.

## 10. Risks and traps

- **Hosts read these lines.** #180 shows one that matched a diagnostic's text. The beginning of each line stays, and a pattern
  anchored on the full stop breaks only on a run with the loss.
- **Merged pairs.** A merged call keeps the wire record's pair id. If only the span half matched the claims, the call reads
  `DuringTests` and not `Contested`. A rule on `OutsideAnyTest` keeps it either way.
- **A start-up under the tap's id, with no fold,** still shares its scenario with the run's unattributed calls, since a scenario is an id.
  The documentation says to give it an id no capturer writes.
- **Shared pair ids.** Two calls under one id are read as one, as every pass reads them. If either was contested, both are, but for one
  made outside every test.
- **`Contested` is only as good as the claims.** A background job that reads a customer two tests claimed is contested as well.

## 11. Questions, with recommendations

| # | Question | Recommendation |
|---|---|---|
| Q1 | The shape of R2: a new option with the reason as a second argument, or the reason on the record for the option hosts have? | **The new option.** The record stays the capture's line, and equality on it still means what it meant (§3.7). The other way needs one option fewer |
| Q2 | Should `DropUnattributed` stop being asked about contested calls? | **Not in v5.** It is documented to be asked about everything unattributed, and `CLAUDE.md` makes a changed default a major. Put it on `V6_PLAN.md`'s list. R1 makes the loss visible until then |
| Q3 | R3 here, as an issue of its own, or not at all? | **Here, after R2.** Without it the report and the history go on saying that the tests made no such calls. It is the largest of the three and can wait |
| Q4 | The names: `DropUnattributedWhen`, `OutsideAnyTest`, `Contested`, `DuringTests`, `UnknownTest`, `NoTimestamp` | **As they are.** `Contested` is the wiki's word and `OutsideAnyTest` the fold's |
| Q5 | R1 before or after #179? | **Settled: after.** #179 shipped as 5.37.4 (§3.2) |
| Q6 | A fold of their own for calls made during tests? | **No.** Name the one fold for what it holds. Ask again after R3, if a real report needs it |
| Q7 | Counts by reason on `IngestResult`, for a host's CI check? | **In #180**, keyed by this enum, so all of attribution's counts are designed once |
| Q8 | The `--allow-empty` defect | **An issue of its own.** Whether to write an empty report or to say that none was written is a choice this plan has no evidence for |

## Appendix A. Edit sites, at 5.37.4 (`6d0f51be`)

| File | Release | Change |
|---|---|---|
| `Ingestion/UnattributedReason.cs` (new) | R1, public in R2 | the enum |
| `Ingestion/ContestedCalls.cs` (new) | R1 | the calls two running tests claimed, by pair id |
| `Ingestion/IngestAttribution.cs:310-407` | R1 | fills and returns it; the line that names a contest counted from it |
| `Ingestion/IngestPipeline.cs:611-614`, `:1012` | R1 | a private id for a start-up kept under the tap's, and the host's id back at the replay |
| `Ingestion/IngestPipeline.cs:1113-1190` | R1 | the time reader built always; the reason; the unattributed line |
| `Ingestion/IngestPipeline.cs:1262-1322` | R1 | the reason asked once per record; the dropped line |
| `Ingestion/IngestPipeline.cs:153-167`, `:1325-1336` | R2 | the option; both options asked, each guarded |
| `Reports/Scenario.cs`, IP:642 (after the synthesis), `ContestedCalls.cs` | R3 | `ContestedCalls`, set by scenario id |
| `History/HistoryRunBuilder.cs:112-122`, `History/HistoryBridges.cs:239-245` | R3 | no fingerprint for a contested scenario, under today's rule or an earlier one |
| `Reports/ReportGenerator.cs:73`, `:2746`, `:2751`, `:4230`; the data-file writers and schemas; `Merge/MergeableReportReader.cs`; `Query/ReportScanner.cs`, `Query/ReportIndex.cs`, `Query/QueryCommand.Narrative.cs:804`, `Query/QueryCommand.Search.cs:415`; `Reports/FailuresDigestGenerator.cs` | R3 | said where "no calls" is said; carried |
| `tests/Kronikol.Tests/Ingestion/UnattributedLinesTests.cs`, `DropUnattributedWhenTests.cs` (new) | R1, R2 | §4 |

All under `src/Kronikol/` but the tests.

## Log

- 2026-12-27, **written** at the owner's ask ("critically analyse … and if it has any validity to it, create a detailed well researched
  plan to fix the underlying problem"), in a worktree of its own (`Kronikol-181`, branch `plan/181-unattributed-reason`).
  - Run on published packages: the issue's script on 4.31.0 and 5.35.2, twelve probes, two histories of seven and eight
    runs, and two reports read in a browser.
  - The idea this plan expected to propose, deciding a contest by the request in flight, was graded on real reports and dropped (§2.5).
  - The reader, the split of the work and two of its facts were settled with the session rewriting the #179 plan.
- 2026-12-27, **extended** the same evening with a bug that session found and handed over: a start-up kept under the tap's own id
  (§2.6). Run on 5.35.2, which showed the fold has it as well. In R1, with facts 13 and 14 (fact 25 is R2's) and mutations M18 to M22.
  The prototype was cut again over that session's final patch, and every fact, mutation and existing ingest test was run again on it.
- 2026-12-28, **checked on 5.37.0** when #179 was green-lit. The published package gives every result it gave on 5.35.2.
  - R3 had a hole: a contested scenario got its short set back under earlier history rules. Fixed in the prototype, with fact 36 (§3.5).
  - `query diff` is one more place that misreads a contested call (§2.2). It joins R3.
  - Q5 is settled, as #179 goes first.
- 2026-12-28, **cut again on #179's release commit**, after its session said what had changed in the reader: a window for each attempt of
  a retried test, tests counted in place of windows, and a test id of white space blanked after the filter has asked.
  - One hunk of R1 and one of R2 had to be written again; the rest moved by lines alone. Nothing in #179 has to change for this plan.
  - Reading its rules against R1's found a fault in the prototype: a start-up call with an answer that two tests claim was counted as
    made during tests. When the call was made now comes first (§3.1, probe `n`).
  - Facts 1 to 3, 9, 15, 26 and 27 took new cases, and mutations M23 to M26 are new. All of §4 ran there.
  - One count of #179's contested line was handed to its session, with a small patch ready for the case that it ships without (§3.2).
- 2026-12-28, **on 5.37.4**, once #179 had shipped. Its ingest code is the code the patches had been tried on, so they applied as they were.
  - Its session offered the generator behind its own checks. With a start-up window added, the first 300 captures found a hole in R1:
    under the tap's id the claims pass still read the start-up. A private id takes the place of the four checks R1 had (§2.6, §3.3).
  - The same captures showed the line that names a contest and R1's lines apart where two calls share a pair id. Both now read one
    `ContestedCalls`, and the small patch held ready for #179's line is part of R1.
  - Facts 13 and 14 took new cases. Mutations M17 to M19 are new, and M20 and M22 went with the code they broke. All of §4 ran there.
  - Source references moved to 5.37.4, and the wiki's to its sections.
- 2027-01-02, **green-lit in full**, and R1 and R2 released as 5.46.0. §12 has the record.

## 12. The record

### 12.1 R1 and R2, as 5.46.0, one minor release

Cut on 5.45.4, where the patches applied as they stood. The facts ran red first: 22 of R1's 32 on 5.45.4's code, and 21 of R2's 24 with
the option in place and nothing behind it. What differs from the plan:

| Plan | Built | Why |
|---|---|---|
| §3.1: a call that names an unknown test is `UnknownTest`, whenever it was made | When a call was made is asked first for it too | A span tap writes the trace id as the test id. So a seeder's call that it saw beside the wire named a test nobody knows, and the rule the documentation gives, `reason == OutsideAnyTest`, kept it. The review found it |
| §3.2: the line that names a contest counts every contested call whole | But not a call made before any test began, whose answer two tests claim | It is `OutsideAnyTest`, and the lines beside it say nothing of a contest. They speak of the same calls now |
| §10: a merged call whose span half alone was claimed reads `DuringTests` | `Contested`: the merge tells which two requests were one call | A few lines, and the call is one |
| §3.2: `TestsInFlight` as 5.37.4 has it | It reads who runs at an instant off the instants at which windows open and close | Built with the window pass off too, it cost 3 s of processor time for 200,000 records beside 2,000 tests, where there had been none. Now that costs 0.2 s, and `ExclusiveOnly` takes half of what it took |

**The review.** An agent that was given the diff, the texts and both builds, and none of the reasoning, ran 7,500 random captures and a
set of deliberate breaks of its own. It found the first two rows above and the cost in the last; three breaks that no fact noticed, each with a
fact now (M30 to M32); and seven sentences that said too much. Left as they were, and known: two calls that share a pair id are read
as one; a capturer that names a test on one half of a call alone can get two reasons for it; and a tap's call made in the failed first
attempt of a Cucumber scenario whose every attempt has an id of its own is outside any test, as the ingest leaves that attempt out.

**Checks.** 69 cases; 32 mutations, each caught; 4,800 generated ingests against 5.45.4, no difference unexplained and no disagreement
with the second reading (`results/generated.txt`, `results/mutations.txt`); the whole core suite; CI on the release's code (pull request 308).
