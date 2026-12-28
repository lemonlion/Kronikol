# Tracker verdicts plan: #198

**Written:** 2026-12-27, at 5.35.2 (main at `895980fe`, whose `src/` is 5.35.2's). **Status: green-lit in full on 2026-12-28**, with the
recommendations of §10. R2 (§10, Q6) is released as 5.42.3, 2026-12-29. R1 (§5 to §7) is released as 5.42.2, 2026-12-29. What building it changed is in §13, and where that differs from §5, §13 is what shipped.

Evidence labels: **RUN** (measured here, on the published 5.35.2 packages unless the line says the prototype), **READ** (in the source,
`file:line` at `895980fe`), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #198, not re-measured). Wiki lines are
at `4f39b4c`. Every RUN line has its probe and its output in [`TRACKER_VERDICTS_PLAN.harness/`](TRACKER_VERDICTS_PLAN.harness/README.md).

#198 reports two false alarms on `DiagnosticReport.html`. A client the host builds and no scenario uses is "Never Invoked, likely a
misconfiguration". A component that needs no `IHttpContextAccessor` is marked "⚠ 0 of 1". It suggests keeping the first verdict only when
the run has HTTP client spans no tracked call explains, and making `HasHttpContextAccessor` a `bool?`.

Both reports are right. Neither suggestion would fix them. The page judges how the trackers were wired, and never what happened, so it says
the same of a healthy suite and a broken one. The fix is to look where the answer is, warn of what was seen to go missing, and state the
rest as fact.

## 0. Summary

1. **The report is right (RUN).** Both alarms reproduce word for word on the published 5.35.2.
2. **It is worse than reported (RUN).** The same claim is printed on the console at the end of every run, `DiagnosticMode` or not, once per
   instance. BreakfastProvider, Kronikol's reference consumer, passes 212 of 212 with all 15 of its trackers in use, and the run tells it
   that "79 tracking component(s) were registered but never invoked", in 3,115 characters. The page for the same run lists none (§2.4).
3. **The page cannot tell a healthy suite from a broken one (RUN, §2.2).** Two unused clients, a client whose requests a stub answered
   before Kronikol's handler, and an application that sends through its own `new HttpClient()` all get the same words. So does the fault the
   warning was written for in 2.3.0, an EF Core interceptor on options the context does not read, and its harmless twin, a context nobody
   queried.
4. **The suggested rule is wrong in five of the eight HTTP cases tried, and cannot be made right today (RUN).** It misses three faults, each
   because there is no span to read, and accuses two suites with nothing wrong. On BreakfastProvider, which drives the same Spanner client
   as the reporter's suites (`Google.Cloud.Spanner.Data` 5.12.0), it leaves 40 of 183 spans unexplained, all of them the Spanner client's
   own calls. And 29 of the 31 extension packages write no span id on the calls they record, so their traffic could never be told from
   untracked traffic (READ).
5. **The accessor column is right in one of five situations (RUN, §2.3).** It warns of three trackers that lost nothing, and shows `✓`
   beside one whose call was lost. A call that really is lost for want of an accessor is reported nowhere, on the page or the console (F6).
6. **`bool?` would break components silently (RUN).** One that says `true` today would compile against the new interface and read as "does
   not apply". It is not needed either: a type that never mentions an accessor can already be told from one that says it has none.
7. **The cause: Kronikol can count what reaches a tracker and nothing else, and the page explains a zero by guessing (§4).**
8. **The design: three things are looked at where they happen (§5).** What enters a client the factory built, before any other handler. What
   EF Core says it ran on a context with no interceptor. And a lookup that finds no scenario while the request being served names one. Each
   is something seen, not inferred, and those are the only warnings. Everything else is a fact, said once, with the client's name.
9. **A prototype does all of it.** Its 30 facts are all red on the published 5.35.2 and all pass on it, with today's 57 tests of the same
   surfaces, and each of 29 mutations is caught (§6). It also caught a mistake of this plan's own: a probe case written as healthy turned
   out to lose all of its 3,000 calls (§2.3).
10. **One release, a patch (§7).** Nothing new to call, and nothing a run records changes: not the diagrams, the data files, the history or
    `kronikol query`.
11. **Six questions for the owner (§10)**, each with a recommendation.

## 1. How far each claim was checked

| The issue says | Verdict | Evidence |
|---|---|---|
| A client built and never used is "Never Invoked, likely a misconfiguration" | Right | RUN (`results/5.35.2/issue.txt`) |
| It is followed by EF Core, HTTP and Redis causes, whatever was listed | Right | RUN, READ (`DiagnosticReportGenerator.cs:236-240`) |
| The same goes for a decorator over a publisher nothing publishes through | Right, for one that registers itself. A `TrackingProxy<T>` never does, so it is never listed at all (F10) | READ |
| "2 handlers were built for clients that sent no request" is what is known | Not quite. What is known is that no request reached the handler. A client whose requests something in front answered looks the same (§2.2) | RUN (`bypassed.txt`) |
| "Likely a misconfiguration" can stay for a run with HTTP client spans no tracked call explains | Wrong in five of eight cases | RUN (§2.2) |
| An invoked component with no accessor shows "⚠ 0 of N", one that never needs any included | Right | RUN (`own-component.txt`) |
| That is because `HasHttpContextAccessor` is a plain `bool` | Partly. The column warns of any tracker without one, needed or not, also where nothing was lost | RUN (`no-accessor-scope.txt`) |
| A `bool?` would say "does not apply" | It would, and would say it of every component that answers `true` today as well | RUN (`results/nullable-member.txt`) |

Line references in the issue are to `560ebb77` (5.9.1). The code it quotes is unchanged but for its place.

## 2. Where it stands today

### 2.1 Who says what (READ)

| Where | Reads | Says |
|---|---|---|
| Console, every run: `ReportDiagnostics.cs:104-113`, printed by `ReportGenerator.cs:751-757` | every **instance** with a zero | "Warning: N tracking component(s) were registered but never invoked: ... This usually means the component was added to the wrong pipeline or options. Enable DiagnosticMode for details." |
| `DiagnosticReport.html`, with `DiagnosticMode`: `DiagnosticReportGenerator.cs:225-252` | every **name** whose instances all have a zero | "⚠ N Component Type(s) Never Invoked", "likely a misconfiguration", and three causes |
| The same page, a name with some zeros | | "typically expected when using collection fixtures with uneven test distribution" |
| The accessor column: `AccessorCell`, `:301` | whether each instance holds one | `✓` when all do, `⚠ 0 of N` when none does and one was invoked |

A runner decides whether the console part is seen. `dotnet test` swallowed it in both CI logs read here, Kronikol's and BreakfastProvider's,
where not even the line every run prints is there. A test executable run directly shows it. So a warning that matters should not live on the
console alone (Q6).

### 2.2 One page for every case (RUN)

`probe/` builds a real host for each case, sends one request through it, and reads the console and the page. "The issue's rule" is the one
#198 suggests.

| Case | What is true | 5.35.2 | The issue's rule | Prototype |
|---|---|---|---|---|
| `issue`: two clients built, nobody uses them | fine | "likely a misconfiguration" | silent, right | the page names both and says they sent nothing; the console is silent |
| `bypassed`: a handler in front of Kronikol's answers | **1 request in no diagram** | the same words | silent, **wrong**: it was answered before any transport | a warning naming the client and the handler |
| `own-client`: the app sends through `new HttpClient()` | **1 request in no diagram** | the same words | accuses, right | the fact, and where to look |
| `own-client-beside-a-used-one` | **the same** | page: "typically expected"; console: "wrong pipeline" | accuses, right | the fact, and where to look |
| `own-client-nothing-tracked`: the test's client is untracked too | **nothing is recorded** | the same words | silent, **wrong**: the span listener starts with the first tracked call | the fact, and where to look |
| `own-client-in-memory`: that client ends in a stub in memory | **1 request in no diagram** | the same words | silent, **wrong**: no socket, no span | the fact, and where to look |
| `issue-beside-other-traffic`: as `issue`, and the app posts telemetry | fine | the same words | accuses, **wrong** | as `issue` |
| `sync-send`: the client is used with `HttpClient.Send` | used; not recorded, by design (#69) | "0 invocations", the same words | accuses, **wrong** | says so |
| `ef-wrong-options`: what the warning was written for | **1 query in no diagram** | the same words | not about EF Core | a warning naming the context that ran it |
| `ef-unused`: a context resolved and not queried | fine | the same words | not about EF Core | the fact |
| `phase-skip`: a tracker told not to track the setup, used only there | it saw 3 calls | "0 invocations", the same words | not about it | counts 3, says nothing |

The pages for `ef-wrong-options` and `ef-unused` are identical but for the database's name.

### 2.3 The accessor column (RUN)

| Case | What is true | 5.35.2's cell | Prototype |
|---|---|---|---|
| `no-accessor-scope`: none held; the host's scope names the scenario | the call is recorded | `⚠ 0 of 1` | `0 of 1` |
| `own-component`: the issue's second half | it needs none | `⚠ 0 of 1` | `—` |
| the test's own client, made by hand, in every case that tracks one | it runs outside any host | `⚠ 0 of 1` | `0 of 1` |
| `accessor-lost`: one held; the call is made where no request is current | **the call is lost** | `✓ 1 of 1` | `1 of 1` (see §11) |
| `no-accessor-lost`: none held, and nothing else names the scenario | **the call is lost** | `⚠ 0 of 1`, and no word of the loss | `⚠ 0 of 1`, and a warning naming the tracker and the scenario |

The last row had a second instance nobody planned. `many-scopes` runs 3,000 queries, each on a context of its own, and was written to
measure the page's size on a healthy suite. The prototype's console said that the interceptor had lost its calls. It had: 5.35.2 records
none of the 3,000 and says nothing. The case is kept as it was, beside a healthy twin whose interceptor is given `new
HttpContextAccessor()`, which records all 3,000.

### 2.4 A real suite (RUN)

BreakfastProvider's xUnit lane, in memory, at `640c190` (Kronikol 5.14.0, whose code for trackers is 5.35.2's), run from a copy with
`DiagnosticMode` on. Nothing in it is misconfigured (`results/consumer-*.txt`).

| | The whole suite | One class, `Pancakes_Creation_Tests` |
|---|---|---|
| Result | 212 of 212 passed | 8 of 8 passed |
| Trackers | 585 instances of 15 names, every name used | 19 instances of 9 names |
| The console | "79 tracking component(s) were registered but never invoked" | "1 tracking component(s) ..." |
| The page's never-invoked list | empty | MongoDB's tracker, "likely a misconfiguration", with causes for EF Core, HTTP and Redis |
| The accessor column | `⚠ 0 of 212` for the tests' own clients | `⚠ 0 of 8` for the same |
| The issue's rule | 40 of 183 HTTP client spans unexplained: `BatchCreateSessions`, `BeginTransaction`, `Commit` and `ExecuteStreamingSql` | none of 2 |

The second column is what a developer sees who runs one class: every tracker the class does not touch reads as a mistake. In the whole suite
the same MongoDB tracker, wired the same way, sees 16 calls.

By this data the prototype would say nothing about either run but one `Info:` line for the single class (INFERRED: it was not run there).
Every name in the whole suite is used, each handler of a factory's client saw a request, and every tracker in the host holds an accessor.

### 2.5 How a zero comes about

| Why a tracker counts nothing | A fault? | Who knows |
|---|---|---|
| No scenario uses the client, the database or the publisher | no | for a factory's client, whoever stands at its entrance |
| Another handler answered before it | yes | the same |
| It was passed something it does not count: a synchronous send, or a call its options skip | no | the tracker |
| The application uses another client or context | yes | EF Core, for a context. For HTTP, a span, sometimes |

The page says the last of these every time.

## 3. Findings the issue does not state

- **F1. The console says it on every run, once per instance (RUN).** Forty hosts that each build five unused clients print one name 200
  times, in a line of 8,581 characters. BreakfastProvider's is in §2.4. It ends "Enable DiagnosticMode for details" with `DiagnosticMode`
  on.
- **F2. The page and the console contradict each other about one tracker (RUN).** Of two clients of one caller, one used and one not, the
  page says that is "typically expected" and the console that it "usually means the component was added to the wrong pipeline". One judges
  names, the other instances, so a client one host uses and another does not reads the same way. BreakfastProvider's whole suite is the
  plain case: 79 on the console, none on the page.
- **F3. "0 invocations" is itself untrue for some (RUN, READ).** Six trackers (BigQuery, Bigtable, Event Hubs, Pub/Sub, Service Bus,
  Spanner) count a call only after their options have let it through, where the other 30 count first. Used only in a phase it was told to
  skip, such a tracker is "Never Invoked". Spanner's interceptor counts what it sees and does not register; the tracker inside it registers
  and is not told. And the HTTP handler does not count the synchronous sends it passes on.
- **F4. Neither says which client (READ).** The name in brackets is the caller's. `TrackingHttpMessageHandlerBuilderFilter.cs:23` gives the
  handler its client's name, which is what would let a reader say "yes, that one is mocked", and nothing prints it.
- **F5. One used client hides the rest (RUN).** The page judges a caller's clients as one group, so a client that is really bypassed reads
  as "typically expected" when any other is used.
- **F6. A call lost for want of an accessor is said nowhere (RUN).** A lookup that finds no scenario returns null, the tracker returns, and
  nothing is counted (`TestInfoResolver.cs:120-131`). The wiki has three troubleshooting entries whose symptom is "`WasInvoked` is true but
  the calls don't appear".
- **F7. The page lists every instance (RUN).** An interceptor made in `AddDbContext`'s options is one a scope, so one a request: 3,000
  requests make 3,018 table rows.
- **F8. "⚠ Unmatched HTTP Client Names" is the same mistake once more (RUN).** With both maps set, a client its port names correctly is
  warned of, because the name map was asked first. The verdict comes before the outcome is known (`TestTrackingMessageHandler.cs:117`).
- **F9. The wiki makes the inference too.** Integration-EF-Core-Relational-Extension L652: "If the interceptor shows as unused, the
  `DbContextOptions` it was added to are not the ones your `DbContext` is actually using." `ef-unused` shows the same.
- **F10. The wiki sends readers to a row that does not exist (READ).** Integration-DispatchProxy-Extension L217 says a bypassed proxy shows
  on the page as `TrackingProxy<IDistributedCache> | 0 | ⚠ never`. `TrackingProxy<T>` is no `ITrackingComponent` and registers nowhere (Q4).
- **F11. It has been met before, and stepped around (READ).** 4.16.2 fixed runs that ended "warning about `KafkaTracker (Kafka)` components
  never invoked" by having the tracker register only once it wraps a client (`KafkaTracker.cs:36-41`). That cured one package.

**Found beside it, and not this plan's.** The page counts a user action as an unpaired request and the background id as an orphaned test,
where the console does neither (RUN, `user-action.txt`, `background-kept.txt`). Those rules are #137's, whose plan is being written in
`C:/Code/Kronikol-137`. Agreed between the two sessions on 2026-12-27: #137 owns the unpaired and orphan rules, #198 the trackers. The two
do not edit the same lines.

`MessageTracker` ignores a request's scenario when the request carries no Kronikol trace id (READ, `MessageTracker.cs:379`), where every
other tracker needs only the name and the id. #214's first release rewrites those lines and keeps the condition. One word goes from it, in
whichever of the two releases is second. Until then such a call would be reported here with the wrong reason.

## 4. The underlying problem

`ITrackingComponent` was made in 2.3.0 "to enable automated detection of misconfigured components", and its first form came with a check a
suite could call to fail the run. The reasoning was that a tracker nothing went through is "a strong indicator of misconfiguration". It is
an indicator that nothing went through. In a host built by dependency injection that is the ordinary state of most things: resolving a class
builds its clients, and a suite that replaces a service at its interface builds clients nobody will use.

The accessor column repeats the pattern. Holding an accessor is one of four ways a tracker can learn its scenario
(`TestInfoResolver.cs:21-26`), so lacking one says little, and holding one says little too: ASP.NET Core's `HttpContextAccessor` is a view
of one static `AsyncLocal` ([source](https://github.com/dotnet/aspnetcore/blob/release/10.0/src/Http/Http/src/HttpContextAccessor.cs)),
empty wherever no request is being served.

So the fault is not a wrong threshold or a missing third state. Both checks read the wiring, which has many innocent explanations, and
report the one guilty one. What would settle each question happens somewhere nobody looks: at the client's entrance, inside EF Core, and at
the lookup that fails.

## 5. The design

### 5.1 What enters a client

`TrackDependenciesForDiagrams` registers a second `IHttpMessageHandlerBuilderFilter`, ahead of every other. The factory wraps each filter
around the next
([`CreateHandlerEntry`](https://github.com/dotnet/runtime/blob/release/10.0/src/libraries/Microsoft.Extensions.Http/src/DefaultHttpClientFactory.cs)),
so the first one registered has its turn last, and sees every handler the others added. It puts a handler of its own in front of them all,
which counts and passes on, and notes the names of those that stand between it and Kronikol's.

| Entered | Reached Kronikol's handler | Synchronous | It means | Said |
|---|---|---|---|---|
| 0 | 0 | 0 | nobody used the client | the page: "HTTP clients built and sent no request: ..." |
| 3 | 0 | 0 | something in front answered them all | **a warning**, naming the client and the handlers in front |
| 3 | 1 | 0 | some were answered in front, as a cache or an open circuit breaker does | the two counts in the table |
| 1 | 3 | 0 | retried | the two counts |
| 1 | 0 | 1 | sent with `HttpClient.Send` | the page: "passed on without recording" |

Only a client none of whose requests got through is warned of. A first version warned of any that were answered in front, which would have
accused every cache.

But for one arrangement (§9, 2) this is exact in both directions, where the spans are not. It needs no listener, no socket and no trace, and
it is about the client named and no other.

### 5.2 What EF Core ran

EF Core raises `CommandExecuting` for every command on every context, with the context in it, whether or not an interceptor is there
([`RelationalEventId`](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.diagnostics.relationaleventid.commandexecuting)).
From its first interceptor on, `Kronikol.Extensions.EfCore.Relational` listens to that one event and counts the commands of a context whose
options hold no `SqlTrackingInterceptor`. The SqlClient, Npgsql and MySqlConnector trackers listen to such events already.

- An interceptor that saw nothing **and** a context that ran commands with none: **a warning** naming both. That is the 2.3.0 fault, both
  halves of it. Each half is seen; that they belong together is likely, and the message says no more than both.
- Only the second: a count on the page. A suite may leave a context out on purpose.
- Only the first: a fact. Nobody queried it.

### 5.3 A call lost for want of an accessor

When every way to name the scenario has failed, the resolver looks once more, for the diagnostics only: is a request being served here, and
does it name a scenario? Any `HttpContextAccessor` can say. If so, the call is lost for exactly one reason, that its tracker could not read
the request, and the tracker and the scenario are noted. The message says which way: the tracker holds no accessor, or holds one that sees
no request there, as the wiki's lazy accessor does before it is wired (Background-Thread-Correlation L455). That is **a warning**, on the
console and the page, and the only thing that puts `⚠` in the accessor cell.

The remedy is one line, and the message on the page gives it: `HttpContextAccessor = new HttpContextAccessor()` on the tracker's options.
Any instance reads the request the flow is serving, wherever the host registers an accessor, as `TrackDependenciesForDiagrams` does (RUN,
`many-scopes-healthy`; BreakfastProvider does it in eight places). The wiki's lazy accessor is not needed for this at all.

It does not attribute the call. The owner decided on 2026-10-08 that a tracker given no accessor should not read the request
(`MONGODB_ACCESSOR_OPTION_PLAN.md` Q3), and this keeps to it: what is recorded is exactly what was recorded before.

Each tracker says who it is when it asks, through an internal `TestInfoResolver.ResolveFor(this, ...)`. A first version guessed from the
trackers that hold no accessor, and named the test's own client. Scenarios are counted, not calls, because some trackers ask twice for one
call.

This is narrower than "say when a call is dropped", which the owner placed in #216 (`HYBRIDCACHE_IDENTITY_PLAN.md` Q7, answered 2026-12-27)
because it needs a reading of what is expected. Here nothing is expected: a served request named the scenario.

### 5.4 One review, read by both

An internal `TrackerReview` holds all of it, and the page and the console take their words from it. A tracker is its name, and for a
factory's client the client's name too, over every host. So F2, F4 and F5 go together. `—` in the accessor column is for a component whose
type leaves `HasHttpContextAccessor` to the interface, which reflection can tell. #198's component needs no change to read so.

### 5.5 True counts

The six trackers of F3 count before their options are asked, as the rest do. Spanner's interceptor tells its tracker of a call it passes on.
The HTTP handler counts its synchronous sends apart from `InvocationCount`. A client name is "unmatched" only when neither map named the
call (F8).

### 5.6 The words

On the console, only what was seen to go missing is a warning:

```
Warning: 1 HTTP client(s) sent requests and none reached Kronikol's handler, so no diagram shows them: ProjectorClient (1) in TestTrackingMessageHandler (Invites API). In front of it: Answering.
Warning: EF Core's IdentityDb ran 1 command(s) no tracker saw, and SqlTrackingInterceptor (Identity Database) saw none.
Warning: SqlTrackingInterceptor (Audit Database) lost calls made while a host served 1 scenario(s) (An invite is read): the request names the scenario, and the tracker holds no IHttpContextAccessor to read it with.
Info: 1 tracker(s) saw no call: RedisTracker (Cache). That is normal for what no scenario uses. If a diagram lacks their calls, DiagnosticReport.html (DiagnosticMode) says where to look.
```

The first is one line however many clients there are, since a stub in front of one is often in front of them all. Each list names five and
counts the rest. An unused HTTP client is not mentioned there at all: that it is unused is known. For the issue's suites the first half of
the report then reads:

```
Trackers That Saw No Call
Nothing Kronikol records went through these. That is what a client, a database or a publisher looks like when no scenario uses it, and then nothing is wrong.
  TestTrackingMessageHandler (Invites API): HTTP clients built and sent no request: ProjectorClient, TokenClient
If a diagram lacks calls that one of these should have recorded, they went another way:
  HTTP: The service sends through a client Kronikol's handler is not on, such as one made with new HttpClient().
```

The places to look are those of the trackers listed, so a list without a database does not explain EF Core.

### 5.7 Options weighed

| Option | For | Against | |
|---|---|---|---|
| A. The issue's: keep the verdict when a span is unexplained | Uses what is there | Wrong in five of eight cases (§2.2), and on a healthy suite (§2.4). It would also accuse one tracker for traffic that has nothing to do with it | No |
| B. `bool?`, or a new `UsesHttpContextAccessor` | Lets a component say it | The first breaks components silently, so it is a major. The second makes each component say what its type already shows. Neither touches the tracker that loses nothing, or the one that does | No |
| C. Say only facts, warn of nothing | Smallest. No false alarm | Gives up the fault the warning was written for, and leaves F6 unsaid | Its words are kept |
| D. Count what became of every call in every tracker | The full answer to "why is it not there?" | Most losses are expected (start-up work, hosted services), and telling them apart is #216 | Left to #216 |
| E. Register a tracker only once something goes through it, as Kafka's does (F11) | No false alarm, and little code | It removes the alarm by removing the fact. A reader looking for a missing dependency would not learn that its tracker exists and saw nothing | No |
| **F. Look where the three answers are** | Speaks of what it saw, and says "nothing went through" where it saw nothing | One more handler in each factory client, one EF Core event (§9) | **Chosen** |

### 5.8 What does not change

Everything a run records: diagrams, the data files, history and its rules, the service card, `kronikol query`. The public API.
`ComponentName`, and what `TrackingComponentRegistry` returns. When and where the page is written.

What does: the words of two console lines and of one section of the page; `InvocationCount` of six trackers, which now counts calls their
options skip; and `UnmatchedClientNameRegistry`, which no longer records a client its port names. The changelog names each.

## 6. Tests

Written red first. The prototype's facts are in `facts/`, and run as they are. They run a real host and read the console's lines and the
page, so the same file runs on the published packages.

### 6.1 Facts

Thirty rows, all in `TrackerVerdictTests`. On 5.35.2 every one is red, and on the prototype every one passes, with today's 57 tests of the
same surfaces.

| Group | Facts |
|---|---|
| A client nobody used | It is named, and nothing is called wrong on either surface; it is listed beside a used one; a client one host uses is not listed for the host that does not; a generated client is named without its assembly |
| A client answered in front | The warning names the client and the handler, on both surfaces; a filter registered before or after Kronikol's; thirty clients make one line; a synchronous send answered in front |
| What is no fault | **A cache that let one request through; a retried request** (controls); a synchronous send, through the factory and by hand; tracking a host twice counts once |
| Other trackers | Named once for 200 instances; five named and the rest counted; one host's use is enough; only the listed trackers' places to look; a skipped phase is counted; 3,000 instances list fifty |
| EF Core | A quiet interceptor beside an untracked context that ran a command; a context resolved and not queried; a context left out on purpose |
| The accessor | A component that never mentions one; a call that found its scenario, by scope and by accessor; the lost call, with its tracker and scenario, and without the test's own client; an accessor that sees nothing; **a call made where no request is served** (control) |
| The name map | A client its port names, and one neither map names |

The controls are red on 5.35.2 for one reason only, the `⚠ 0 of 1` that stood beside every test's own client. They are there for the
mutations.

Eight of today's tests pin a verdict this plan removes (`prototype/prototype.diff`): five on the accessor cell in
`DiagnosticReportGeneratorTests` and three on the console's words in `ReportDiagnosticsTests`. Seven are moved to the new words, and one is
deleted, `A_group_with_no_accessor_warns_once_any_one_of_its_instances_was_invoked`.

Beyond the prototype: one fact in each of the five other packages of F3 (a skipped call is counted) and one for Spanner's interceptor; a
Playwright fact that the three warnings are painted as warnings and the quiet list is not, beside `DiagnosticPageAccessorColumnTests`, which
stays as it is; and a source guard that no extension calls `ResolveWithSource` itself, so a tracker added later says who it is.

### 6.2 Mutations

29 switches, built into one binary (`facts/mutants.py`), each run against the facts: all are caught (`results/mutations-prototype.txt`). Two taught
something:

- **Counting only the asynchronous sends that enter a client** passed every fact at first. A synchronous send answered in front would then
  read as an unused client. It has a fact now.
- **A run failed a fact that had nothing to do with its mutation.** Several facts asserted that no line starts with "Warning:", and an older
  line does ("InternalFlowSpanStore has 0 spans") for whichever fact runs first. Nine repeats did not show it. The facts now switch that
  part of the diagnostics off.

### 6.3 Proof before the tag

The whole core suite, the end-to-end suite and `release.slnf` in Release, as for every release; the EF Core, BigQuery, Bigtable, Event Hubs,
Pub/Sub, Service Bus and Spanner suites; and after publishing, `probe/run.sh` with the published packages, whose output must equal
`results/prototype/`.

**Not done here:** the machine was shared with some twenty other sessions and had no CPU to spare. The whole core suite and the end-to-end
suite have not been run on the prototype, 36 of the 40 lookups in the extension packages are not converted in it (each is one word), and it
was not run on a real suite (§2.4 says what its data implies). The first two are part of any release here, and the third is worth doing
before the tag.

## 7. Release

One patch. It fixes false statements and adds nothing to call. The new warnings are what the old one claimed to be. It closes #198.

**Documentation**, with the release:

- **Changelog**, with the three behaviour changes of §5.8 and the console's new warnings.
- **Wiki, 29 lines on 18 pages.** `Diagnostics-and-Debugging.md`: the console list (L59), the TrackingComponentRegistry section (L283-346)
  and, in the three "not appearing in per-test reports" entries, the warning that now names the cause.
  `Integration-EF-Core-Relational-Extension.md` (L486-496, L597, L652). `Integration-DispatchProxy-Extension.md` (L215-229, Q4).
  `Event-Annotations.md` (L39). Ten extension pages share one sentence ("unused components are automatically detected and surfaced as
  console warnings"), which a script can change, and four more say it their own way. Four pages that call `InvocationCount` "operations
  logged" or "tracked" (Bigtable L149, Event Hubs L177, Pub/Sub L165, Spanner L393) should say "seen". `Background-Thread-Correlation.md`
  (L455-490) and `Multi-Host-Test-Architectures.md` (L161-185) can give the one-line accessor of §5.3 in place of the lazy wrapper.
- **Doc comments:** `ITrackingComponent` (its summary, and `HasHttpContextAccessor`'s last sentence), `TrackingComponentRegistry`,
  `UnmatchedClientNameRegistry`, and `ReportConfigurationOptions.DiagnosticMode`.
- **Kronikol4J:** nothing to port. Its page has no component table (READ, `DiagnosticReportGenerator.java`).

## 8. Edit sites

Lines at `895980fe`.

| File | Change |
|---|---|
| `src/Kronikol/Reports/TrackerReview.cs` (new) | The one review (§5.4) and the console's lines |
| `src/Kronikol/Reports/ReportDiagnostics.cs:104-113` | Takes them |
| `src/Kronikol/Reports/DiagnosticReportGenerator.cs:183-254`, `:261`, `:288-312` | The component table, what went missing, the quiet list; the sentence on unmatched names; the accessor cell |
| `src/Kronikol/Tracking/ClientEntrance.cs` (new), `ServiceCollectionExtensions.cs:20` | The entrance and its filter, registered first and once |
| `src/Kronikol/Tracking/TestTrackingMessageHandler.cs:37`, `:65`, `:116-122`, `:124-131`, `:226` | The client's name and the entrance; the unmatched name after the port map; synchronous sends; `ResolveFor` |
| `src/Kronikol/Tracking/TestInfoResolver.cs:82-121` | `ResolveFor`, and the note when it fails |
| `src/Kronikol/Tracking/UnreadRequests.cs`, `UntrackedCalls.cs` (new), `TrackingComponentRegistry.cs:35-38` | What was lost, and what ran untracked; cleared with the registry |
| `src/Kronikol.Extensions.EfCore.Relational/UntrackedContexts.cs` (new), `SqlTrackingInterceptor.cs:35` | §5.2 |
| `BigQueryTracker.cs:31-34`, `BigtableTracker.cs:31-37`, `EventHubsTracker.cs:50-52`, `PubSubTracker.cs:51-53`, `ServiceBusTracker.cs:52-54`, `SpannerTracker.cs:37-43` | Count first |
| `SpannerTrackingInterceptor.cs:41`, `:81` | Tell the tracker of a call passed on |
| 40 calls of `ResolveWithSource` in 30 files of 24 extension packages, `SqlDiagnosticTracker.cs:77`, `:256`, `:488` and `MessageTracker.cs:393` | `ResolveFor(this, ...)`, or the connection or tracker a command, sender or observer works for. The prototype has EF Core's, BigQuery's and the core's. `Kronikol.csproj` lets two more packages in (Bigtable, MassTransit) |

## 9. Risks

1. **One more handler in every client the factory builds.** It counts and passes on, and keeps no request. A suite that asserts on the list
   of handlers would see it.
2. **A filter registered ahead of the entrance.** One inserted at position 0 after `TrackDependenciesForDiagrams` has its turn later still,
   and a handler it puts first stands outside the entrance. The client then reads as unused. That takes a suite's own `services.Insert(0,
   ...)`. A filter added the usual way, before or after, is covered (a fact). The factory's own filters stay ahead of it (§13).
3. **A subscription to EF Core's events for the process.** To four events, from where an interceptor is registered or made. It cannot fail
   the command it counts, and a suite without the package never makes it.
4. **Warnings where there was silence.** A suite that loses calls for want of an accessor will be told on its next run, and what to do about
   it. That is the point. A suite that answers a client in front of Kronikol's handler on purpose, by a guard against calls out of the
   test say, is told every time, truthfully, until it names the client's hosts in `ExcludedHosts`. The page says so. (This plan said at
   first that there was no way.)
5. **One case loses its line on the console.** Where nothing in a run is tracked at all (`own-client-nothing-tracked`), today's guess
   happens to print something. After this the console's only word on it is its first line, "Report diagnostics: 0 log entries across 0
   test(s)". The page still lists the client. A warning for "no tracker saw a call" was considered and left out: a run of one test that
   calls nothing would get it.
6. **Other plans in flight.** #214's first release (its `ServedRequest`) edits `TestInfoResolver.cs`, `MessageTracker.cs:365` and the HTTP
   handler, so whichever ships second rebases a few lines. #137 touches neither the same lines nor the same rules. #233 changes how the
   unpaired table prints an address.

## 10. Questions for the owner

1. **One release, as a patch?** Recommended: yes. The facts and the measurements could ship apart, but the facts alone would take away the
   old warning before the new ones exist.
2. **Keep one `Info:` line on the console for trackers nothing went through?** After this it is about trackers that are not HTTP clients,
   printed once, each named once. (a) Keep it. (b) Leave it to the page. Recommended: (a). For Redis, MongoDB or a wrapped connection it is
   the only sign on the console that a tracker may be on the wrong instance. (b) is quieter, and right if you would rather hear only of
   faults.
3. **May `InvocationCount` change for the six trackers of F3?** It would count a call the tracker was told to skip. Recommended: yes. The
   interface says "processed", and the other 30 count that way. A suite that asserts the number for one of the six, with a phase switched
   off, would see it rise.
4. **The proxy the wiki promises (F10).** (a) Correct the wiki. (b) Make it true, so `TrackingProxy<T>` registers and shows on the page: new
   behaviour, a minor of its own. Recommended: (a) here, and an issue for (b).
5. **List the addresses of HTTP calls no tracker recorded, from the spans?** It would help with the `own-client` cases, as a list and never
   as a verdict. Recommended: not here. It is blind in two of those four, and before it could tell a recorded call from an unrecorded one,
   29 packages would have to write the span each call ran under (§0, item 4).
6. **Put the three warnings in the report as well?** `dotnet test` hides the console (§2.1) and the page is opt-in, so most people would
   meet them only in the report's Diagnostics tab, its data file and the `!` line `kronikol query` prints. It is a line for each, as
   orphaned calls have (`ReportGenerator.cs:286`). Recommended: yes, as a second patch, once the first has run on real suites. A warning
   that proved wrong there would be louder than the one this plan removes.

## 11. What it leaves

- **A call lost by a tracker that holds an accessor** (`accessor-lost`), or that names no scenario for any other reason: #216.
- **An application that sends through a client of its own.** The page says which built client went unused and where to look. It cannot say
  that the application did so (Q5).
- **The position of Kronikol's handler** behind one that answers: #157. The warning of §5.1 tells a suite that it has that problem.
- **`TrackingComponentRegistry` keeps every tracker for the life of the process.** With one interceptor a request, that is a few thousand
  objects. What they cost was not measured.

These go to ROADMAP's Appendix C when the plan ends, unless the owner files them.

## 12. Log

- **2026-12-27.** The issue checked on the published 5.35.2, and its rule tried on eight cases before anything was designed. Four first
  ideas were wrong and are recorded where they were corrected: warning of any request answered in front (§5.1), guessing which tracker lost
  a call (§5.3), the `many-scopes` case (§2.3), and facts that depended on their order (§6.2). A read of the prototype from the start found
  six more faults before the last build, a warning for each of thirty clients among them. The unpaired and orphan rules were in the
  prototype for an hour and went to #137. BreakfastProvider's suite was run last, and is the plainest evidence here.
- **2026-12-28.** Green-lit by the owner, with the recommendations: "Go with your recommendations and implement the plan in full". Built on
  5.37.0. The first thing tried, turning each of the 40 lookups over by one word, would have raised false alarms in Cosmos DB's, MongoDB's,
  Kafka's, gRPC's, EventBridge's and Elasticsearch's trackers and in the HTTP handler; §13 is what was done instead.
- **2026-12-28, R1.** The first version passed its facts and every deliberate break, and an independent review found eleven faults in it. The
  rewrite passed too, and a second review found nine, four of them real losses it excused. The same reviewer read the fixes and found nine
  more, two of which would have failed a run or a client. Each round's cases were small real hosts, and none of the faults was one the facts
  had asked about. BreakfastProvider's suite was run on the published packages and on each version, and recorded the same calls throughout.
  Released as 5.42.2.
- **2026-12-29, R2.** The three warnings are entries of the run's diagnostics (§13.5). It passed the core and EF Core facts, CI, a real host in
  five cases and a merge of three shards, and BreakfastProvider's suite, whose report gained nothing. The comment of Appendix A is on #198.
  Released as 5.42.3.

## 13. What building it changed

The prototype warned in more cases than it should have, and its own facts passed. So it went with the first version built from it, and with
the second. What follows are healthy suites the shipped rules leave alone, and real losses they do not excuse. They were found by reading
every place a tracker looks a call up (READ), by running the wiki's own examples (RUN), and by two independent reviews, whose small hosts
were run on the published packages and on this (RUN). The second reviewer then read the fixes, which had brought faults of their own: two
that would have failed a run or a client.

One definition now holds for all three warnings: **a call made for a scenario the report holds, and missing from it.** Whatever else a
tracker missed is a count.

### 13.1 What entered a client (§5.1)

- **Whether a request is recorded is asked of the run's log, at the end.** A handler in front may forward it to another tracked client (#157
  describes one), or a stub there may write down by hand what it answered. The prototype subtracted two totals and would have called both
  missing. The first version built followed each request with a marker and asked which handler had it, and lost it wherever the work went on
  in another flow: through a `HybridCache`, or on a worker. The log has the answer: a record of the same method and path, of that scenario or
  of nobody, **made while the request was in the client**. The path may be longer or shorter by what a gateway adds or strips, a stub may
  write a label of its own at the service's root, and one record makes up for one request, and for those that handed it on. The time matters
  most. `GET /` is the test's own
  call to the API as well, and `POST /graphql` goes to every such service, so without it one call hid another's loss (RUN: three facts).
- **The application answers too.** A cache that has the entry, a resilience fallback, a check that refuses a request without its key: nothing
  was sent, and nothing is missing (RUN, four hosts). Such a handler is of an assembly the application refers to, and one the suite wrote
  never is, as the suite refers to the application. A host names its application, so in one that runs an application apart from the suite, as
  `WebApplicationFactory` does, the two are told apart. But an assembly says who can use a handler, and not who put it there: a fake that a
  client's package ships, and the suite switched on, reads the same (RUN, three hosts). So it makes a fact of a loss, on the console's one
  `Info:` line, and never silences it. In a host the suite builds itself nothing tells, and the warning says what may stand there.
- **Nothing of the count may fail what it counts.** It runs in the application's own `CreateClient`, and at the end of the run before
  `Run.json` is written. A builder of the suite's without services and a record at a relative address did fail them (RUN).
- **One that failed in front went nowhere.** No access token was to be had, a circuit was open, the caller gave up: no diagram lacks it. Nor
  does one lack a synchronous send, which Kronikol records nowhere, or a request the handler would not have shown: of nobody's, to an
  excluded host, in a phase it does not track, or marked to be ignored.
- **One client in two hosts is two, where different handlers stand in front.** The stub in the one was hidden by the other's traffic.
- **The filter goes in behind the factory's own.** A suite swaps `HttpClient`'s logging by replacing the first filter there is, and it took
  out Kronikol's instead (RUN).
- **A client that is polled, and always answered in front, kept every call**: 125 MB for a million (RUN). The first hundred of
  each scenario are kept, and the rest are counted.
- **A caller's one client is named too.** The page listed the clients of a caller only when it had several, so a single client's two counts,
  the only sign of a cache's work, were nowhere.
- **The page's advice was not something a suite could do** ("put the tracking handler outside"). It says now what does work, and what every
  fact here does: make the stub the client's primary handler.

### 13.2 What EF Core ran (§5.2)

- **The pair was a coincidence as often as a fault.** "One interceptor saw nothing, and another context ran commands with none" also describes
  a fixture that seeds through a context of its own, a read replica or a second host the suite leaves out, and a test that looks at the rows
  by a context of its own. `WithSqlTestTracking` knows the type of the options it is given, and four narrower rules were tried on it: any
  related type, the context's own type or its options' type, the context's own type where it was built from another's, and the one that ships.
  Each accused a healthy suite but the last: **the context is built with another type's options, and the interceptor is on options of its own
  type, which none of its constructors takes.** A constructor that does take them reads them somewhere, and the suite left the rest out. One
  that only a derived context can call does not count, and EF Core asks for it. An
  interceptor added by hand names no context, so both halves are facts there, and so are they for one on a derived type's options where the
  application runs the base.
- **The number is the scenario's.** "55 command(s) in 1 scenario(s)" counted a host's seeding with one query of the scenario's. A second
  host's poller, started in the middle of a request in a flow the suite detached, is nobody's.
- **The wiki's most common pitfall never fired the old warning, and would not have fired this one (RUN).** Where a derived context takes its
  base's options, as the wiki shows it, nothing builds the derived type's options, so no interceptor is ever made, in either documented form.
  The page now shows the context with the options it was built with, and the watch starts at `AddSqlTestTracking` as well.
- **What the interceptor missed is measured, not read from the options.** The prototype looked for the interceptor in the context's options.
  One registered in EF Core's own services, or called by a suite's own interceptor, is not there and sees every command. The interceptor now
  says which commands it had, and EF Core's three events for a command that ended are read against that. EF Core raises none of them for a
  second after a command whose beginning nobody asked to hear of, so the watch asks for the beginning too: without it the command after a
  failed one was not counted (RUN). The options are read for one case alone, a suite's own interceptor that fails the command before
  Kronikol's is asked.
- **"No tracker saw" was more than anyone knew.** A suite may track the connection beneath, or the driver. A command on a connection Kronikol
  wraps is not counted, nothing warns where a driver's own events are tracked, and the words say "without Kronikol's interceptor".

### 13.3 A lost call (§5.3)

- **A failed lookup is not yet a lost call (§8's "each is one word").** Cosmos DB's handler and MongoDB's subscriber have a second way to the
  scenario, the document's owner, and a MongoDB claim learns its document from the reply. Kafka reads the scenario before it knows whether it
  records an entry, and may log it on the producer's own thread. gRPC and the HTTP handler look it up before they ask whether the phase is
  tracked, and EventBridge and Elasticsearch looked up before their exclusions. So the note is made where a tracker gives up a call it would
  have recorded, and never in the lookup. The public `TestInfoResolver` says nothing, as nobody knows what a suite's own code does with its
  answer.
- **A request is inherited by what starts while it is served.** A second host, built when the first one's request asks for it, migrates its
  database and starts its poller in a flow that still sees that request (RUN). Nothing there is the scenario's, and the accessor the page
  advised put it in the diagram. The rule tried first was that a tracker without an accessor that had once found a scenario has another way
  to it, so what it left out is a count. It accused a tracker used only at start-up, and it excused real losses for the whole run: a second
  host under the same name, a class of tests without the fallback another class sets, a write after the response (RUN, four hosts). What is
  known is narrower: **a host was built while this scenario's request was served.** What is left out of that scenario from then on is a count
  on the page. What was left out before, and of every other, is a warning. And nothing is noted in a flow the suite detached, as `AddTestTrackingContextPropagation()` detaches hosted
  services.
- **A host that registers no accessor leaves nothing to read.** There no warning can fire, and it is what the wiki's own EF Core setup made:
  its interceptor saw every command and no diagram had one (RUN, under `WebApplicationFactory`), which the page said registers an accessor
  and does not. The only sign had been the `⚠` this plan takes away. So a tracker that looked for a scenario and never found one is named,
  as a fact, with what to set, and the wiki's setup is corrected.
- **A request that carries its scenario already was recorded**, by a tracker of Kronikol's further out, so a second one behind it lost
  nothing.
- **The advice is what the tracker takes.** `UseHttpContextCorrelation = true` does nothing on a `MessageTracker` made without an accessor, and
  the fetcher a suite passes to `LogPair` cannot see its test from a host's request (RUN). A fact follows each piece of advice.
- **A wrapped connection registers twice**, itself and an inner tracker with an internal's name (`SqlDiagnosticTrackerForNpgsqlWrapping`).
  The registry is left as it is. The page and the console name the connection alone, and a loss is charged to it.

### 13.4 All three

- **A loss is a scenario's only when the report holds the scenario.** A test beside the diagrammed ones, or a start-up step that goes by a
  name of its own, sends requests that name it and has no diagram to lack a call. A request sent for nobody, which carries nobody's identity
  when background calls are captured, names no scenario either.
- **What a warning names is not listed below it as normal**, on either surface.
- **`MessageTracker` reads a request with no Kronikol trace id** (§3's last paragraph): #214's release came first, so the word went here.

**Accepted.** A stub in front that simulates a failure by throwing is not warned of. A client one request of which came through is judged by
that. A call of the same method and path that is recorded at the same moment reads as the request's record. A port map with 443 or 80 in it
names every such client, so one the name map missed is no longer listed. And a fetcher that answers nobody's identity, as the wiki's gRPC
sample does outside a test, is noted like one that answers nothing: the request named the scenario all the same.

**What it costs (RUN, both sides built alike).** An HTTP send through a factory's client allocates what it did, 3,072 bytes in that build,
and takes the same time within the noise of a busy machine: once one request has come through, the entrance adds to a counter and passes on.
An EF Core command the interceptor sees allocates some 30 bytes more. One on a context without it takes 3 to 5 µs more and 310 bytes, in a
process that uses the package at all.

The facts moved with it: 126 in the core, 30 for EF Core and a contract in each of 33 test projects, with 163 switches (`facts/mutants.py`), each caught by a fact (`results/mutations.txt`). On the published 5.39.0, 71 of the 82 in `TrackerVerdictTests` fail, and the other eleven are controls (`results/facts-5.39.0.txt`).

### 13.5 In the report itself (R2, §10 Q6)

- **An entry is the console's sentence, the remedy the page gives for that tracker, and the scenario's id where the loss is one scenario's
  alone.** The sentence comes from one place, so the console and the report cannot say two things.
- **On a real host (RUN, `probe/hosted` with a report folder, `results/released/hosted-report.txt`)** a stub in front leads every answer of
  `kronikol query`, that of `services` included, which ends by saying that a service missing from it was never called. The application's own
  cache and the wiki's two right EF Core setups add nothing, and neither does BreakfastProvider's whole suite (212 tests). Three shards
  merged, two of which lost a call, keep an entry each, with its own scenario.
- **Left out:** the tracker that found no scenario for any call (§13.3, the wiki's old setup) stays a fact of the console and of
  `DiagnosticReport.html`. Its calls may be start-up work or seeding, and an entry leads every answer about the run, so a healthy suite
  would carry it always.

## Appendix A. The comment closing #198, posted 2026-12-29

> Fixed in 5.42.2. The diagnostic page and the console no longer call a tracker misconfigured because nothing went through it.
>
> A client your host builds and no scenario uses is now listed by its own name ("HTTP clients built and sent no request: ..."), with no
> warning, and the console doesn't mention it. A component that never mentions an accessor shows "—", and one without an accessor isn't
> marked unless it lost a call for want of one. You don't need to change your component.
>
> We didn't use HTTP client spans to decide. In the cases we tried they were missing for real faults (a stub in memory makes no span) and
> present for harmless traffic, such as an SDK's own calls. On a healthy suite of ours that uses the same Spanner client as yours, 40 of 183
> spans had no tracked call, all of them the Spanner client's own. Kronikol now counts the requests that enter each client the factory
> builds, so it can tell an unused client from one whose requests another handler answered first. That one is still a warning, and it names
> both.
>
> Two more faults are reported by name where they were guessed at or not mentioned: EF Core commands on a context that doesn't read the
> options your interceptor was added to, and calls a tracker leaves out because it can't read the request.
