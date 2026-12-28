# Setup boundary plan: #196

**Written:** 2026-12-27, at 5.35.2 (`895980fe`). **Status: executed 2026-12-28**, on the owner's word of that day ("Go with your
recommendations and implement the plan in full"): every question of §10 as recommended. R0, the wiki, the same day; R1 as 5.38.3; #196
closed. §13 is the record, with what the code does otherwise than §4 says.

Evidence labels: **RUN** (measured here), **READ** (in the source, `file:line` at `895980fe`, or in the wiki at `4f39b4c`),
**INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #196). Every RUN line has its script and its output in
[`SETUP_BOUNDARY_PLAN.harness/`](SETUP_BOUNDARY_PLAN.harness/README.md). A name like S06, F6, I6 or K1 is a shape of one of the
harness's four probes. "The box" is the `Setup` partition `SeparateSetup = true` draws, and "the boundary" is where it ends.

#196 was filed at 5.9.1. It says the Setup/Action boundary is decided once per `TestTrackingMessageHandler`, so with one client for
the run only the first scenario gets a box, and that a scenario whose Given steps seed a database gets none.

**The issue was right, and both defects it reports were fixed in 5.31.0**, by a plan that had found them on its own and never named
#196 (`STEP_PHASE_PLAN.md`, F4 and F5). It stayed open because nothing linked the two. One part of what it asks for is still missing on
the BDD adapters, and looking for it turned up something worse in the two other places that draw the boundary: they put the box round
the act itself.

## 0. Summary

1. **The issue reproduces, and is mostly fixed (RUN).** In its own shape, Reqnroll on xUnit v2 with one client made in
   `[BeforeTestRun]`, 5.9.1 draws a box in 1 of the 39 scenarios that leave the boundary to Kronikol, and 5.31.0 and 5.35.2 in 27
   (§2.1).
2. **What is left on the BDD adapters (RUN).** The boundary needs a Given. A scenario that seeds in a `[BeforeScenario]` hook and
   starts with a When has no box (S06, S17, S21). The reporter's workaround boxes those, so upgrading and dropping it would lose them
   (§2.2).
3. **Two lanes box the act (RUN).** For the plain sequence When, Then, Given, When, `kronikol ingest --separate-setup` draws the box
   round the first act (I6, I11), and so does the HTTP handler's path, for a framework with no adapter (F6). The page's Setup filter
   then hides that act (§2.3).
4. **Two smaller faults beside them (RUN).** A box is drawn round nothing when `SetupVerbosity` leaves out the calls it would hold (K1, K4)
   (§2.4). And ingest draws no box when a tests file marks the setup steps as a Background's (I7), which this plan leaves (Q5).
5. **The root cause.** Kronikol has no one answer to "what is this test's setup?". Five places work it out from whatever each can see
   (§3).
6. **The fix is one principle: a Setup box never holds an act.** Where Kronikol knows the first act, a BDD adapter's When, the boundary
   goes there. Where it would have to guess, from another process's clock or from one client's calls, it draws no box (§4).
7. **Size and release.** Three source files, 37 lines added and 20 removed, one patch release, and a wiki correction that needs none
   (§7). The prototype flips two of the core suite's facts, both of which pin the old rule (§4.7). Q1 asks whether it is worth a
   release.

## 1. The issue, claim by claim

| Claim (ISSUE) | Verdict |
|---|---|
| The two flags are fields of the handler and are never reset | **True at 5.9.1** (READ, `v5.9.1`, `TestTrackingMessageHandler.cs:38-39`, `:401-428`). The fields went in 5.31.0, and what a handler sees belongs to the test |
| With one client for the run, only the first scenario to go from Given to When over it gets a box | **True** (RUN, one box in the 39 scenarios that leave it to Kronikol). Which one depends on the order they run in. In one run it was S08's, and right. In another it was S09's, whose When makes no HTTP call, and the box ran on over the When's own database update |
| A Given that seeds a database or sets up mocks marks nothing | **True at 5.9.1, fixed in 5.31.0** for the BDD adapters (RUN, S03, S04). A Given that makes no tracked call has nothing to box, then or now (S05) |
| Three wiki pages disagree | **True then, and still true the other way round.** 5.31.0 corrected what `Diagram-Customisation` § Setup Separation and the Reqnroll page's note say of the boundary, and left `Report-Configuration` behind: its `SeparateSetup` row still says the HTTP client marks the boundary and that a Given whose calls went elsewhere marks none (READ, line 129) |
| Suggestion: keep the flags per test id | **Taken in 5.31.0**, in `TestStepState` |
| Suggestion: or reset them when the test id changes | **Would not work** in the issue's own shape. xUnit v2 runs features at the same time, so two scenarios alternate on the one client and each call resets the other's flags (INFERRED; `STEP_PHASE_PLAN.md` measured the fields racing, 1 of 8 tests with a boundary) |
| Suggestion: in the BDD adapters, mark the action's start at the first When or Then, whatever the Given steps call | **Mostly taken.** 5.31.0 marks it whoever makes the calls, but only once a Setup step has run. A first When with no Given is what §4.2 adds. A first Then is Q2 |
| A second marker in the same scenario does no harm | **True** at 5.9.1 and at 5.35.2 (RUN, the workaround's column in §2.1) |

What the issue does not say: the missing boundary also chose the wrong per-phase verbosity. With no boundary a diagram reads as all
action, so a service-side call made while setting up was drawn at `ActionVerbosity` (READ, `PlantUmlCreator.cs:295`). That was fixed
with the rest, and it is still so in the scenarios of §2.2.

## 2. Where it stands at 5.35.2

5.37.0, which came out the day after this was written, reads the same on every shape below (RUN, `results/5.37.0-*`, `fetcher-5.37.0.txt`,
`ingest-5.37.0*.txt`).

### 2.1 The issue's shape (RUN)

A small ASP.NET Core service with EF Core on SQLite, driven by Reqnroll 3.3.4 on xUnit v2 through `WebApplicationFactory`. One tracked
client is made in `[BeforeTestRun]` and shared by every scenario, the features run at the same time, and `SeparateSetup` is on. The
packages are the published ones. The table reads the PlantUML the report carries.

| Kronikol | Scenarios with a box, of 39 | With the reporter's workaround |
|---|---|---|
| 5.9.1, the issue's version | 1 | 35 |
| 5.30.3 | 1 | 35 |
| 5.31.0 | 27 | 35 |
| 5.35.2 | 27 | 35 |
| The prototype (§4.7) | 33 | 35 |

The probe has 43 scenarios. The four left out of the count call `StartAction()` themselves (S19 and S20, in two features). Four never
have a box, S05 and S11 in two features, as they made no tracked call before their first act. The workaround is the reporter's:
`StartAction()` from a `[BeforeStep]` hook at each scenario's first When or Then.

### 2.2 What is left on the BDD adapters

| Scenario | 5.35.2 | With the workaround | The prototype |
|---|---|---|---|
| S06 a hook seeds the database, no Given | no box | the hook's insert | the hook's insert |
| S17 the hook posts through the shared client, no Given | no box | the hook's post | the hook's post |
| S21 a hook seeds, then When, Then, Given, When | no box | the hook's insert | the hook's insert |
| S13 a hook seeds, and the first step is a Then | no box | the hook's insert | no box (Q2) |

A hook's calls are boxed when the scenario has a Given (S07, S08, S18), so the same hook on two scenarios of one feature is drawn two
ways. `StartSetup()` in the hook gives the box today (S12).

All three BDD adapters start their steps through `StepCollector.StartFrame` (READ), so the gap and the fix are the same on each. The
hook is LightBDD's `IScenarioSetUp.OnScenarioSetUp`, which runs before any step (READ, `LightBDD.Core.xml`), and on BDDfy a `Setup`
method, whose step has no keyword.

5.31.0 left this out on purpose: "a test whose first act comes before any Setup step has no partition", as "a partition over that act
would have the Setup filter hide it". That reason is about a box that closes after the act. A box that closes before it cannot hide it.

### 2.3 The two lanes that box the act

5.31.0 gave the adapters a guard, "never once an Action step has run". The other two lanes never had one.

**The handler's path** serves a framework Kronikol has no adapter for, through the public option `CurrentStepTypeFetcher`, and
LightBDD's `[Obsolete]` overload with no step decorator (`StepCollector.NoteCallInStepType`). What stands before the boundary:

| Shape (RUN, the core package alone) | 5.35.2 | Prototype |
|---|---|---|
| F1 one client: the Given calls, then the When | the Given | the Given |
| F2 the next test on that client | the Given | the Given |
| F6 When, Then, Given, When | **the first act, the Then and the Given** | no boundary |
| F10 Given on one client, When on another, Then on the first | **the Given and the act** | no boundary |
| F9 a hook calls while the fetcher still says the last test's Then; Given, When | the hook's call and the Given | the same |
| F3 one client arranges, another acts | no boundary | no boundary |
| F4 the Given seeds without the client | no boundary | no boundary |
| F5 a hook seeds before any step | no boundary | no boundary |

F2 is the issue's title, fixed in 5.31.0. That fix also let F6 happen in every test, where before only the first test on a handler
could have a boundary at all. F3 to F5 are this lane's limit and stay (§4.3).

**Ingest** (`IngestPipeline.AddSetupBoundaries`) places the boundary at the first Action step that follows a Setup step
(`IngestPipeline.cs:1366-1377`), with no thought of an Action step before it, and has since 4.1.0. What the box holds:

| Shape (RUN, `kronikol ingest --separate-setup`, the same with `--phase-from-steps`) | 5.35.2 | Prototype |
|---|---|---|
| I1 the Given calls, then the When | the Given | the Given |
| I6 a hook calls, then When, Then, Given, When | **the hook's call, the first act, the Given** | no box |
| I11 When, Then, Given, When | **the first act, the Given** | no box |
| I15 a When and a Then that make no call, then Given, When | **the Given, and the bars of all three steps before the second When** | no box |
| I12, I13 a marked Background, then the scenario's own Given and When | all of it up to the scenario's When | the same |
| I5, I14 no Given, and the capturer phased its calls Setup and Action | the Setup call | the same |
| I2, I4 a hook calls, no Given | no box | no box |
| I7, I8, I16, I17 a marked Background and no Given of the scenario's own | no box | no box (Q5) |
| I9 no Given, and the act's call is stamped 0.4 ms before its step | no box | no box |
| I10 no Given, and the calls have no timestamp | no box | no box |

On I11 the page's Setup filter takes the act off the page with the box, and on the prototype it stays (RUN). In-process, I6 and I11 (S21 and
S11) have no box over the act, and I7 (S15) has one round the Background's call. The Background shapes are a
tests file's `"background": true`, whose steps open no phase window (`IngestAttribution.cs:476`). The Cucumber messages lane does not set it
on the steps it hands over, so there a Background's steps count already (READ, `CucumberFeatureSynthesizer.cs:793-810`).

### 2.4 A box round nothing (RUN)

`PlantUmlCreator` opens the box when any call came before the boundary, and only then asks whether that call is drawn at all. At
`SetupVerbosity = Summarised` a SQL statement classed `Other` is not. So a setup whose only calls are left out gets an empty Setup box
(K1), on any adapter and with any boundary, and so does the last part of a split diagram whose only setup calls are (K4).

### 2.5 How often it happens (RUN)

The reference consumer's CI run of 2026-12-27, at 5.14.0, read from its reports:

| Lane | Scenarios | First step is a When | Of those, with calls before it |
|---|---|---|---|
| Reqnroll | 214 | 36 | 1 |
| LightBDD | 187 | 34 | 0 |
| BDDfy | 212 | 72 | 2 |

So 142 of 613 BDD scenarios start with a When, and 3 have something to box: nine Cosmos DB calls in all, made while the service starts
inside the scenario (INFERRED, from hooks that build the application). None is a hook that seeds, as that suite seeds in its Given
steps. #196 does not say how often its own hooks do. No ingested suite and no suite with a fetcher of its own was at hand to count.

None of this could have shown in the repository's own suites. Every scenario of the example features starts with a Given or has a
Background that does (RUN, 34 and 11), and the facts on a first When make no call before it.

## 3. The underlying problem

The issue reads as a state bug: a flag kept in the wrong object. 5.31.0 fixed that. Under it is a question Kronikol never answers in one
place, **what is a test's setup?** Five places need the answer, and each works it out from what it happens to see:

| Who asks | Its answer | A hook seeds, no Given | A hook, then When, Then, Given, When |
|---|---|---|---|
| The box, on a BDD adapter | what came before the first Action step, if a Setup step came first | nothing | nothing |
| The box, through the handler | what came before this client's first Action call after it called in a Setup step | nothing | the first act too |
| The box, ingested | what came before the first Action step that follows a Setup step, a marked Background's not counted | nothing | the first act too |
| The page's Setup filter, with no box | what came before the first When step | the hook's calls | the hook's calls |
| `StartAction()` | what came before the call | as the test says | as the test says |

The first three ask for proof that a setup happened. The second and third never ask what matters more, whether an act has, and that is
what puts one in the box. The proof guards against an empty box, which the drawing already avoids (`hasSetupTraces`,
`PlantUmlCreator.cs:289-291`, but for §2.4).

The report contradicts itself as a result. On S06 the page's own Setup filter takes the hook's insert out as setup, and the diagram
draws it as part of the action (RUN, the report's `stripSetup` on the report's source).

What each lane can see is not the same, and the fix has to respect that:

| Lane | Does it know the first act? |
|---|---|
| A BDD adapter | Yes. The framework says each step as it starts, in the order the calls are logged |
| Ingest | Only by the clock. Steps and calls can come from different processes. `INGEST_STEP_TREE_PLAN.md` (#240, shipped as 5.37.0 the day after this was written) read six processes' clocks on one Windows machine up to 1.8 ms apart, and in its simulation 15 to 16% of calls landed on a wrong step where calls are written in whole milliseconds and steps more finely (its F37, F35) |
| The handler's path | No. It sees one client's HTTP calls. An act that sends a message or writes to a database goes by unseen |

## 4. The design

### 4.1 The rule

> A Setup box never holds an act Kronikol has seen. A test's setup is what it did before its first act, and where Kronikol knows which
> that is, the box ends there.

| Lane | The boundary |
|---|---|
| A BDD adapter's steps | the scenario's first When, or its first Then if a Given came before it, whichever comes first, and none after a first Then. **New: a first When needs no Given** |
| Ingest | the first When or Then after a Given. **New: none once an act has run** |
| The handler's path | a client's first call in a When or Then after its call in a Given. **New: none once an act was seen, over any client** |
| Step attributes on a plain suite | unchanged: the first `[WhenStep]` after a `[GivenStep]` (Q3) |

An explicit `StartAction()` still says otherwise, wherever it does today.

### 4.2 The adapters' path, `StepCollector.OpenStep`

```csharp
var afterSetup = state.Phase == TestPhase.Setup || (isFrame && state.CallInSetupStep);
startsAction = says == TestPhase.Action && !state.ActionStartDrawn && !state.ActionStepSeen
    && (afterSetup ? isFrame || keyword != "Then" : string.Equals(phaseKeyword, "When", StringComparison.OrdinalIgnoreCase));
…
// With no Setup step before it the boundary yields to a StartAction() wherever that comes, as a woven step's does.
if (startsAction && isFrame && afterSetup)
    state.BoundaryStep = step;
```

With a Given before it, everything is as 5.35.2 has it. The new half is a framework's When where no step has said a phase: only a framework's step
has a `phaseKeyword`. "No step has said a phase" takes in a step that says nothing, a BDDfy `Setup` method or a LightBDD step with no type, so what such a
step called before the first When is in the box, as the page's own filter always had it.

`BoundaryStep` is what makes an explicit call after that step do nothing (`STEP_PHASE_PLAN.md`, Q5). In a scenario with no Given nothing
drew a boundary until now, so a `StartAction()` in a later step decides (S19, RUN), and setting `BoundaryStep` there would silence it.
So Kronikol's own boundary yields when no Given backs it, and S19 and S20 read as they do today.

A test with nothing tracked before its first When has a boundary and no box.

One thing does stop it: a step attribute's When or Then that ran inside a framework's step with no word of its own (§13, finding 2). The
scenario has acted by its own word there, and 5.35.2 draws no box either.

A hook that runs `[GivenStep]` and `[WhenStep]` helpers draws a boundary at the helper's When, which stands today when the scenario then starts
with a When. Now it gives way to the scenario's own, as it already does when the scenario starts with a Given
(`A_woven_Given_and_When_before_a_frameworks_first_step_leave_the_boundary_to_the_framework`), so the box holds all the hook did.

### 4.3 The handler's path, `StepCollector.NoteCallInStepType`

An act over a client no setup call went through draws no boundary, and ends the matter: no later call draws one, and each reads the phase it
reads today. An explicit `StartAction()` then decides, where today it is ignored because the client had drawn one.

- **After a setup call** a When or a Then is such an act, and no step attribute after it draws a boundary either (§13, finding 8).
- **Before any setup call** the word can be the last test's, which a suite's own fetcher can go on answering while the next test's hook runs.
  That word is usually Then, so a Then is no act (F9 keeps its box). A When is, for this path alone: a step attribute says itself where the
  test is.

F3 to F5 stay as they are. Each could be given a boundary, and an earlier cut did. It drew new boxes round acts, because this lane cannot
see one that makes no HTTP call: Given on one client, a When that publishes, a Then on another client, and the box held the publish (F8).
A framework that wants the boundary at its steps can start them through `StepCollector.StartStep`, which is public: that gives F3 and F4 theirs,
at the first When after a Given (RUN, F11 to F13). The wiki says so.

### 4.4 Ingest, `IngestPipeline.AddSetupBoundaries`

- **No boundary past an act.** The steps give one only at a test's first Action step. The other way it is found, from the calls' own
  phases, stops at the first call phased Action, and at the first Given that follows an act. Without those two, `--phase-from-steps` would
  bring back I11's box and I15's.
- **A call its capturer did not phase counts as an act from the start of the first Action step** (§13, finding 6), as `--phase-from-steps`
  would have it. Until then the box ran on to the first call that did say Action.
- **An act none of whose calls were captured ends the box, and does not take it away** (§13, finding 5): where the capturer phased a call
  Setup before it, the boundary is at the Given that follows the act.
- **A hook with no Given gets no box** (I2), unlike in-process. An earlier cut drew one, from any call stamped before the first When. That
  call can be the act's own: I9 is 0.4 ms early, and a call with no timestamp reads as earlier than everything (I10). A capturer that phases
  its calls, the hook's Setup and the act's Action, has the box today (I14).
- **A marked Background still counts for nothing here** (Q5).

### 4.5 The empty box, `PlantUmlCreator`

A call its Setup variant leaves out no longer counts towards there being a setup to box, and no longer opens the box. Where a step's bar stands
does not move (K3): the last setup call is still found as it is today, left out or not.

Two faults stood in the way of that, and went with it. **A call and its answer are now left out together,** by the phase the call was made in
(§13, finding 1). Each half was judged by its own mark and its own place, and the tracker SqlClient, Npgsql, MySqlConnector, Oracle,
ClickHouse and SQLite share marks the request alone, so a statement left out still had its answer drawn, in a box of its own. **A boundary
that another replaced is not in the picture,** so it no longer ends a run of identical calls (finding 9).

### 4.6 What does not change

- **No public member** is added, removed or renamed, and no default moves.
- **Every box drawn today stays as it is, but for one that held an act or nothing** (RUN: all 31 in the Reqnroll probe, arrow for arrow;
  I1, I5 and I12 to I14, in both modes; F1, F2 and F9; K2 and K3), and the one §4.2 names, of a hook's own `[WhenStep]`.
- **A call's recorded phase**, in all three lanes. A hook's call reads `Unknown`, in the box or out of it (RUN, S06 to S08), so
  `kronikol query … --phase setup` does not list it. Q4.
- **History.** Neither a marker nor a phase is in a fingerprint (READ, `STEP_PHASE_PLAN.md` §7.4), so no rule version and no mark.
- **Plain suites,** with step attributes or without, but for an empty box and an answer without its call.

What does change beyond the box, for a hook's calls before a first When: they take the suite's `SetupVerbosity` where one is set, with
`SeparateSetup` off as well, as a call with no recorded phase takes its variant from its side of the boundary (READ,
`PlantUmlCreator.cs:373-375`). At `Summarised` a SQL statement classed `Other` leaves the diagram, as it does in a scenario with a
Given. The changelog has to say so.

### 4.7 What the prototype proved (RUN)

`prototype/setup-boundary.patch` is §4.2 to §4.5.

- **Reqnroll:** a box in 33 of the 39, where 5.35.2 has 27. S06, S17 and S21 gain one that holds the hook's calls and nothing else, and
  no other scenario moves. With the reporter's workaround on, two read differently from the plain run: S13 (Q2), and S19, whose own
  explicit call then comes second.
- **The other two lanes and the empty box:** the last columns of §2.3, and K1 and K4 have no empty box.
- **The page's filter:** on S06 it takes out exactly what the box holds.
- **The core suite:** 12,753 tests, of which 12,749 pass and 2 are skipped. The 2 that fail are the adapter halves of `A_When_first_draws_none` and
  `When_Then_Given_When_draws_none`, which §5 restates. No other suite was run on the patch.

This is the sixth cut. What the others got wrong is worth keeping:

| Cut | What it did | What showed it |
|---|---|---|
| 1 | The boundary at every test's first Action step. It would have silenced S19's explicit call, and it reached step attributes, where a `[WhenStep]` can be a mere label | reading it against S19 at 5.35.2, and `A_woven_When_under_a_fetchers_Given_draws_no_boundary` |
| 2 | The explicit call kept, step attributes still reached | the same fact |
| 3, 4 | One rule for all three lanes, a boundary at the first act each could see. New boxes round acts in the two that cannot see every act or trust the clock | an independent review |
| 5 | Those two lanes narrowed, and a marked Background counted as setup on ingest. That brought the clock back (I16) and boxed a Background's own act (I17) | the same reviewer's second look |

### 4.8 Set aside

| Option | Why not |
|---|---|
| Close the issue as fixed and change nothing | Honest for the issue's own two defects. It leaves the workaround needed and two lanes boxing the act. Q1 |
| Tell people to call `StartSetup()` in the hook | Works today (S12), and is what the wiki would say if Q1 is no |
| Work the boundary out while drawing, from the step bars | One place instead of three, but `ShowStepDelimiters = false` draws no bars, an explicit `StartAction()` has to win, and the captured stream would lose its marker |
| Ingest: a hook's calls boxed when they come well before the When | Needs a margin, and any margin is a guess about someone else's clock. #240's work on comparing times is the place to look again |

## 5. Tests

**Red** facts fail on 5.35.2 and are written first. **Pin** facts pass there and hold what a wrong cut broke.

**`StepBoundaryTests`** (core)
- Red: a framework's When first draws the boundary, after its bar. Replaces the adapter half of `A_When_first_draws_none`; the step
  attribute's half stays.
- Red: a framework's When, Then, Given, When draws one, before the first act. The adapter half of `When_Then_Given_When_draws_none`; the
  attribute's half stays.
- Pin: a framework's Then first draws none, nor does a When after it.
- Pin: with no Given, a `StartAction()` in a later step moves the boundary (S19).
- Pin: a `StartAction()` just before the first When, and one inside it, each leave the boundary at that step. The second logs two
  markers, and the last that says it replaces one decides.
- Pin: an `AND` first with an HTTP call, a When, then a `StartAction()` in the Then logs nothing, as `CallInSetupStep` still backs that
  boundary.
- Red: a hook's `[GivenStep]` and `[WhenStep]`, then a framework's When first: the boundary is the framework's.

**`StepPhaseHooksTests`** (core), which drives the real Reqnroll hooks on real contexts
- Red: a call between `BeforeScenario` and a first When stands before the boundary, over one client shared by two scenarios. This is the
  issue's shape.

**`StepBoundaryDiagramTests`** (core)
- Red: a message sent before a framework's first When is in the box and the When's is not. Pin: with nothing before it there is no box.
- Red: a call carrying both variants before a first When is drawn at the Setup one, with `SeparateSetup` on and off.
- Red: a setup whose only call is left out draws no box (K1), nor does the last part of a split diagram (K4). Pin: with a second call that is
  drawn the box holds that one (K2), and the bar of a step whose only call is left out stays inside (K3).

**`StepBoundaryHandlerTests`** (core)
- Red: F6 and F10. Pin: F3 to F5 and F7 to F9, the phase each call reads in F6, and an unknown word, which is no act.

**`IngestSetupBoundaryTests`** (core)
- Red: I6, I11 and I15, with and without `--phase-from-steps`, and calls with no steps phased Action, Setup, Action. Pin: the rest of I1 to I17.
- `A_first_step_that_is_a_when_draws_no_boundary` holds as it is. Its comment gives the old reason and is corrected.

**Adapters.** Red: a scenario whose set-up calls and whose first step is a When, in `StepPhaseScenarioTests` (LightBDD on xUnit v2, through
`OnScenarioSetUp`) and `BDDfyStepPhaseTests` (a `Setup` method).

**Playwright,** `StepBoundaryPaintTests`. Red: a call before a framework's first When is painted in a Setup frame, and the Setup filter
takes it out. Pin: a framework's When, Then, Given, When with no hook paints no frame. The fact of that name drives step attributes, so it
proves nothing about an adapter.

**Mutations,** each to be caught by a named fact: the yield of §4.2 dropped; the When test read as any Action word; `isFrame` dropped from
it; the handler's flag never set, set by a first Then, and not set by a Then after a setup call; each of ingest's three stops dropped; the Skip
test dropped; the box opened before the variant is chosen.

## 6. Documentation

**Now, with no release (R0),** as these are false today:

| Page | What is wrong |
|---|---|
| `Report-Configuration.md:129`, `SeparateSetup` | Says the HTTP client marks the boundary, and that a Given whose calls went elsewhere marks none. Both false since 5.31.0. This is the page #196 quotes as the right one |
| `Ingesting-External-Captures.md:662-664` | "the one the test's client logs before its first request after a request made in a `Given` step": the same |
| `Integration-NUnit.md:333` | Names `StartAction()` alone, where the MSTest, TUnit and xUnit pages have the `[WhenStep]` after a `[GivenStep]` |
| The `SeparateSetup` row of the three Reqnroll pages, and of the NUnit, MSTest, TUnit and two xUnit pages; `Diagram-Customisation.md:62` | "HTTP calls": every tracked call since 5.31.0, not HTTP alone |

**With R1:** the boundary in words wherever it is stated.
- `Diagram-Customisation.md` § Setup Separation, points 2 and 3, and `:94`, where a `StartAction()` replaces more than "a boundary the same
  step drew".
- `Content-Formatting.md:357`.
- The boundary sentence of the BDDfy, three LightBDD and three Reqnroll pages, and the three LightBDD pages' `SeparateSetup` rows ("calls
  made during GIVEN steps").
- `Ingesting-External-Captures.md:285` and § The Setup partition.
- `Phase-Aware-Tracking.md`: a hook's calls are in the box and read `Unknown`. A framework with no adapter can start its steps through
  `StepCollector.StartStep`.

**In the source, with R1:** `ReportConfigurationOptions.SeparateSetup`, `IngestRequest.PhaseFromSteps`' remarks, the summaries of
`AddSetupBoundaries`, `NoteCallInStepType` and `NoteExplicitBoundary`, and the `--separate-setup` lines of `kronikol ingest --help`
(`IngestCommand.cs:944-946`).

## 7. Releases

### 7.1 R0: the wiki, no version

The first table of §6. It can go at any time, and it is worth doing if everything else here is declined.

### 7.2 R1: a patch

§4, §5 and the rest of §6. A patch by `CLAUDE.md`'s rule: bug fixes, nothing new to call, and the change in what a report draws is called
out in the changelog (Q6). The number is claimed at the push, as other sessions have release branches open.

Also in R1: a line in Kronikol4J's `docs/REMAINING_PARITY.md`, under the 5.31.0 entry it changes (the port has the explicit `startAction`
alone, so no fixture moves); this plan's row in `PLANS_STATUS.md`; `ROADMAP.md` row 1.15, whose "fires once per handler instance" is this
issue, and a row for #196, which the roadmap does not place.

### 7.3 Acceptance

`probes/run.sh`, `run-fetcher.sh` and `run-ingest.sh` on the published packages read as the prototype's columns of §2, with the workaround
and without.

### 7.4 The issue

A comment and the close, once R1 is out (Q7). A draft, to be posted only at the owner's word:

> Both defects here were fixed in 5.31.0: the boundary is drawn at the step, once per test, whichever client or tracker makes the calls, so
> a client shared by the run and a Given that only seeds a database both get their Setup partition.
>
> One case in your suggestion was still missing: a scenario with no Given step whose `[BeforeScenario]` hook makes the setup calls. From
> X.Y.Z the boundary is the scenario's first When, so those calls are in the partition too, and you can drop the `[BeforeStep]` hook. On
> 5.31.0 to 5.35.2, keep it if your hooks seed data. A scenario whose first step is a Then still has no partition, as the act may already
> have run by then.
>
> Report-Configuration still described the old behaviour and is corrected.

## 8. Edit sites

| File | What |
|---|---|
| `src/Kronikol/Tracking/StepCollector.cs:223-232`, `:307-343` | §4.2, §4.3 |
| `src/Kronikol/Ingestion/IngestPipeline.cs:1340-1412` | §4.4 and its summary |
| `src/Kronikol/PlantUml/PlantUmlCreator.cs:289-310` | §4.5 |
| `src/Kronikol/ReportConfigurationOptions.cs:111-119`, `IngestPipeline.cs:249-255`, `src/Kronikol.Tool/IngestCommand.cs:944-946` | the rule in words |
| The test files of §5 | |

Peers' work in progress (READ, 2026-12-27): #221 edits other methods of `IngestPipeline.cs`. #240's branch changes where `BuildStepWindows`
ends a window, and this plan reads only where one starts.

## 9. Risks

- **A diagram changes on upgrade** for an adapter's scenario whose hook makes calls and whose first step is a When: they move into a box,
  and to `SetupVerbosity` where one is set. In an ingested or fetcher suite a box that held an act goes. Both are the fix.
- **A fetcher that answers a stale When.** If the last test ended inside a When and a suite's own fetcher still says so while the next
  test's hook calls over HTTP, that test has no box, where today it has one. It takes a fetcher that is not reset, a test that failed in
  its When, and a hook that calls through the tracked client. The adapters' own fetchers are flow-local (READ).
- **Two clients called at once, with a custom fetcher.** Where a Given calls over one client and the When over that and another at the same
  time, which call is seen first decides whether the test has a box. 5.35.2 drew one every time, with the other client's act in it whenever
  that came first.
- **An ingested act that no call was captured of.** When, Then, Given, When with a hook's call before and none in the first two steps had the
  hook's box, by luck. It has none now, unless the capturer phased the hook's call Setup.
- **A capturer that phases a stray early call Action.** A test with no steps, or with no Given among them, then has no box. By the capture's own
  word an act came first.
- **The workaround in a retry that calls `ClearSteps`.** Each attempt's explicit call replaces that attempt's own boundary, and the last one that says
  so wins, so the box runs over the first attempt's act. A scenario with a Given does that today, and one that starts with a When now does too.
- **An extra record per test.** An adapter's test that starts with a When now logs a boundary, so an NDJSON capture has one more line for
  it. Every reader `STEP_PHASE_PLAN.md` §5.6 tested leaves markers out. With `SeparateSetup` on and step bars off, a run of identical calls
  no longer folds across that boundary (READ, `SequenceCollapser.cs:172-176`).

## 10. Open questions

- **Q1. Is R1 worth a release?** The issue's own two defects are fixed. What R1 adds on the adapters is narrow (§2.5), and how many suites
  use the other two lanes is not known. (a) R0 and R1. (b) R0, a wiki note that a hook needs `StartSetup()`, and close.
  **Recommended: (a).** The reason is not the missing box. It is that two lanes draw the act as setup and the page's filter then hides it,
  which is a wrong picture, and the change is small and takes a box from nobody else.
- **Q2. A scenario that starts with a Then (S13).** (a) No box, as today. (b) The box, as the issue suggests and the workaround draws. The
  act of such a scenario may be in the Then or may have run in the hook, and a step attribute's Then draws none for that reason. None of
  the consumer's 613 starts with one. **Recommended: (a).**
- **Q3. Should step attributes follow the adapters' rule?** A plain suite that seeds in a constructor or `[SetUp]` and starts with a
  `[WhenStep]` has no box either. (a) Leave them. (b) The first `[WhenStep]` whatever came before. The issue asks about the BDD adapters
  alone, and a plain test's body can act outside its steps: a `[WhenStep]` in a tear-down would box a whole test that has no other step.
  **Recommended: (a).**
- **Q4. The phase of a hook's calls.** They read `Unknown` in the data while the picture has them in Setup. (a) Leave it. (b) Give a call
  with no phase the one its side of the boundary says, when the report is made. This is `STEP_PHASE_PLAN.md`'s Q12 (c), and it reaches
  every service-side call too. **Recommended: (a) here,** and (b) as a plan of its own if the owner wants `--phase setup` to list what the
  box holds.
- **Q5. A Background a tests file marks (I7).** In-process its calls are boxed, and ingested they are not, unless the scenario has a Given of its own.
  (a) Leave it, and say so in the wiki. (b) Count a marked Background as setup. The fifth cut did, and it gave the box to I7 and I8, but it also
  boxed the act of a scenario whose Background made no call and whose first call is stamped a moment early (I16), and a Background's own When where the
  scenario only checks (I17). A Given of the scenario's own runs the first of those risks today. **Recommended: (a) here,** and (b) once #240's way of
  comparing times has landed, as a line in `ROADMAP.md` Appendix C.
- **Q6. A patch or a minor?** The case for a minor is that some scenarios gain a box they never had, which is what made 5.31.0 one. There a
  whole kind of suite gained a feature. Here an existing one stops missing a case and drawing wrong ones. **Recommended: a patch.**
- **Q7. When to answer the issue?** (a) With R1, in one comment that also says when the workaround can go. (b) Now, as its two defects have
  been fixed since 5.31.0, with a new issue for the rest. **Recommended: (a).**

## 11. What it leaves

- A hook's calls read `Unknown` (Q4), step attributes keep their rule (Q3), and a scenario that starts with a Then has no box (Q2).
- An ingested hook with no Given has no box unless the capturer phases the calls (§4.4), and neither has a marked Background's setup (Q5).
  Where the scenario has a Given of its own, a marked Background's When stays in the box (I12, I13), as this lane does not read those steps.
- **The handler's path sees HTTP calls and nothing else.** F3 to F5 have no boundary. And with one client, a When that makes no HTTP call
  between a Given and a Then puts that act in the box, as it does today: the boundary waits for the Then's call (READ). The same act on an
  adapter is drawn right (S09).
- An ingested test with a Given has its boundary by the clock, as today, so a call stamped a moment early or late falls on the wrong side.
- **A step attribute's act inside a framework's step with no word, with a framework's Given before the When,** is in the box, as it is today.
  Leaving it out took boxes from scenarios whose helper is a `[WhenStep]` in name only (§13).
- A later part of a split diagram can have a box with a step's bar alone in it, where that step's one call is left out. The step is setup, and
  the page's filter hides it with the rest.
- A call another thread logs between a step's bar and its boundary puts that bar in the box. After a Given it can today.
- The page's Setup filter, in a report with no box, goes by the first When.

## 12. Log

- **2026-12-27, 28.** Written. The issue was reproduced on 5.9.1 and found fixed in 5.31.0. The probe was widened with hooks, which gave
  §2.2, and the other two lanes were run on the same shapes, which gave §2.3. An independent review of the fourth cut found fifteen faults, most
  of them real: that cut drew new boxes round acts in the handler's path and in ingest, and changed what one explicit `StartAction()` means on
  LightBDD. The rule was narrowed to what each lane can know, and the review's empty box (§2.4) was confirmed on 5.35.2 and added. A second look
  at the fifth cut found nine more places. The Background went from the fix to Q5, F10 and I15 joined it, and the empty box was closed without
  moving a step's bar. Each sequence the two reviews named is a shape in the probes or a fact in §5.
- **2026-12-28.** Green-lit in full and executed. §13.
- **2026-12-28, the published packages.** All four probes on 5.38.3 from nuget.org (`results/*5.38.3*`) read as the prototype's, arrow for
  arrow: 37 of 43 Reqnroll scenarios with a box, 33 of the 39 left to Kronikol, with the workaround and without; the fetcher's shapes, where
  F11 to F13, which the prototype never ran, read as on 5.37.0; the 17 ingest shapes, with `--phase-from-steps` and without; the four with calls
  left out. With `SeparateSetup` off the 43 scenarios read as on 5.37.0. CI on the release commit passed, 33 of 33 jobs, and so did the
  history action's live lane on the published tool, 12 of 12. #196 has its comment and is closed.

## 13. The record

**R0** went to the wiki the same day: 11 pages, what 5.31.0 had left behind (§6, first table). **R1** is 5.38.3, with the second table of §6,
the Kronikol4J ledger line, and #196 answered and closed.

### 13.1 What differs from §4 as planned

Sections 4.2 to 4.5 say what the code does. The plan as green-lit had none of the paragraphs that name a finding. They come from an
independent review of the finished change, which ran 2,503 random scripts of its own on both versions, and from the random check below.

| # | What the review found | Outcome |
|---|---|---|
| 1 | A SQL statement `SetupVerbosity` leaves out still drew its answer, alone, and now in a Setup box of its own | **Fixed.** Older than this plan after a Given; the new boundary brought it to scenarios that start with a When |
| 2 | A `[WhenStep]` a hook runs is in the box of a scenario that starts with a When | By design (§4.2) |
| 2 | So was one that ran inside a framework's step with no word of its own | **Fixed**, for the new rule alone |
| 3 | With `SeparateSetup` off too, a hook's call takes `SetupVerbosity`, which can leave it out | By design (§4.6), and the changelog says so |
| 4 | With a custom fetcher and two clients called at once, the box comes and goes | Stays (§9). A boundary at the other client's call would put a message the When sent first in the box |
| 5 | Ingest dropped a box that held no act, where the first act made no captured call | **Fixed** where the capturer phased the calls. Else it stays (§9): only a clock says that the call was a hook's |
| 6 | Ingest boxed an act where only some calls carry a phase | **Fixed** |
| 7 | An explicit `StartAction()` the fetcher's path used to ignore now decides, over an act | By design (§4.3) |
| 8 | A step attribute's boundary, after an act a fetcher named, held one act more than before | **Fixed** |
| 9 | A boundary that another replaced split a loop in the box | **Fixed**, after a Given too |
| 10, 11 | A split part with a bar alone in its box; a call logged between a bar and its boundary | Stay (§11), as in 5.37.0 |
| 12, 13 | Eight sentences in the source and the help that said more than the code does; two facts that could not see finding 1 | **Corrected** |

### 13.2 The checks

- **Facts.** 52 of the 244 cases in the changed classes fail on 5.37.0's library: 28 of 142 on steps, the handler and the drawing, 16 of 43 on
  ingest, 6 of 24 on SQLite, 1 of 27 on LightBDD and 1 of 8 in a browser.
- **Deliberate breaks.** 34, each caught (`results/mutations.txt`). Three had survived until a fact was written for each.
- **Random tests** (`random/`, `results/random.txt`). 21,000 of them, on 5.37.0 and on R1, against §4's rule written out again in Python. They
  found what was wrong with the first fix of finding 2, which took boxes 5.37.0 drew after a Given, and with finding 5's outcome as first
  written down, which lost a box the capturer had vouched for.
- **The probes of §2** on R1's library read as the prototype's columns, arrow for arrow, on all three lanes.
- **The full suites.** CI ran them on this tree before the release, plan files aside: every test project, the browser suites in Chromium, the
  examples and the Release build.
- **Acceptance** on the published packages comes after the release. §12 says what it gave.
