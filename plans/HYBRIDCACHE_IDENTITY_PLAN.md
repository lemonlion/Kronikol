# A cached fetch belongs to the caller that asked for it: carry the scenario through HybridCache (#214)

**Written:** 2026-12-27, at `16559d9f` (5.35.2) · **Status:** executed, R1 as 5.36.1 and R2 as 5.36.3; green-lit on
2026-12-27, every question in section 9 at its recommendation · **Issue:** #214, open, filed on 2026-10-27 on 5.12.1 ·
**Harness:** [`HYBRIDCACHE_IDENTITY_PLAN.harness/`](HYBRIDCACHE_IDENTITY_PLAN.harness/README.md), every probe re-runnable.

Code citations are to `16559d9f`, wiki citations to the wiki's `origin/master` at `4f39b4c`, and citations of the cache to
dotnet/extensions at its tags `v9.3.0`, `v9.10.0`, `v10.11.0` and `v11.1.0`.

---

## 0. Summary

**The issue is right, and it understates the loss. Its suggestion fixes part of it and, built as written, would break the
application under test.**

**What happens.** When the token given to `HybridCache.GetOrCreateAsync` can be cancelled, Microsoft's default cache runs the
fetch on a thread-pool work item without the caller's execution context (below, a *cut* fetch). Kronikol finds a call's
scenario through that context, so every call the fetch makes is lost to its scenario:

- what the factory calls, which the issue reports;
- the cache's own read and write of the distributed cache (the L2);
- every call the next host makes, because the request to it goes out without the scenario's headers.

With the default settings those calls are recorded nowhere, and nothing says so. And a token that can be cancelled is the
normal case: a request's token, or a test's.

**Measured on the published 5.35.2** (section 2): of the six calls one request makes, one stays in its scenario. A test that
calls its service itself records no call at all.

**The cause.** Kronikol keeps what it knows of a scenario in the execution context, and bridges each place that cuts the
context separately: TestServer with headers, gRPC with metadata, brokers with message headers. It has no bridge for the
default cache's fetch.

**The plan.** Two patches, with nothing new to call:

- **R1: a fetch is recorded as its caller's.** Everything a fetch's calls record when the token cannot be cancelled, they
  record when it can: the scenario, how it was found, the step, the phase and the trace. The factory still sees no
  `HttpContext` and no `Activity`, as in production. This covers the factory, the hosts it calls and the L2 write.
- **R2: the L2 read too.** The cache reads its L2 before it runs anything of the caller's, so the read needs a hook of its
  own.

A prototype of both was run on four versions of the cache. It records what an uncut fetch records in all of 172 compared
lines, where 143 differ today. It changes none of the observations of the cache's own behaviour (up to 270 a version). Each of
26 deliberate breaks of it is caught by one of the probes, and the core suite passes on it as released.

The ten questions for the owner are in section 9, each answered as recommended.

---

## 1. The issue, claim by claim

Found on 2026-10-27 on 5.12.1: one suite's report listed 71 database reads as background calls, each made inside a request a
scenario made. The code reads a list through `HybridCache` with `RequestAborted` as its token.

| The issue says | Checked |
|---|---|
| With a token that can be cancelled the default cache runs the factory on an unsafe work item, without the caller's context | True on 9.3.0, 9.10.0, 10.11 and 11.1.0 (3.2, P1) |
| Inside the factory there is no `HttpContext`, no test framework context and no `TestIdentityScope`, so the resolver answers `None` | True (P1, P7) |
| The query is a background call with `CaptureBackground` on, and is dropped with it off | True (P1) |
| With a token that cannot be cancelled the query is in its scenario | True. The late L2 write can still be lost (2.3) |
| Both overridable `GetOrCreateAsync` overloads need wrapping, the second being the `ReadOnlySpan<char>` one | No: the base class sends that one to the `string` one. But Hybrid 11 adds two whose factory has another shape, and those do need it (4) |
| Only an attributed identity should be carried | The aim is right. Built as "pass the others straight through", it makes the application throw (4) |
| Carry the identity, not the whole context, so the factory runs as it does in production | Right, and a requirement here (5) |

What it does not say: the L2 calls and the next host's calls are lost too, and so is what places a call under its step.

---

## 2. What happens, measured

### 2.1 One request (P1)

A host on TestServer reads through `HybridCache`. The factory queries the host's database and calls a second host, which
queries its own. The L2 is tracked with the wiki's `TrackingDistributedCache` recipe.

| Call | The token cannot be cancelled | It can |
|---|---|---|
| Test → Orders API | the scenario's | the scenario's |
| Orders API → Redis, the read | the scenario's | **nobody's** |
| Orders API → its database | the scenario's | **nobody's** |
| Orders API → Supplier API | the scenario's | **nobody's** |
| Supplier API → its database | the scenario's | **nobody's** |
| Orders API → Redis, the write | the scenario's | **nobody's** |

The same on Hybrid 9.10.0, 10.11.1 and 11.1.0. With `CaptureBackground` off, its default, the last five are recorded
nowhere. The call to the Supplier API is made: its request carries no identity headers, so the next host has none either.

### 2.2 It is the ordinary path

- [Microsoft's documentation](https://learn.microsoft.com/aspnet/core/performance/caching/hybrid) passes the caller's token to
  `GetOrCreateAsync`, and minimal APIs and MVC bind a request's `RequestAborted` to a `CancellationToken` parameter.
- xUnit v3's analyzer rule [xUnit1051](https://xunit.net/xunit.analyzers/rules/xUnit1051) asks each test to pass
  `TestContext.Current.CancellationToken`. In a real xUnit v3 run
  (P6), a test that calls its service itself records "no calls". On NUnit 4, MSTest and TUnit the call is nobody's too (P9).

### 2.3 The write of a fetch that is not cut can be lost too

The cache answers its caller first and writes the L2 afterwards. A request may have ended by then, and its `HttpContext` with
it. With `TrackDependenciesForDiagrams` alone, which begins no scope, 5.35.2 lost that write in 7 of 30 runs, and in every
run where the write is recorded after the request has ended (`p1-track-only`).

### 2.4 Field by field (P7)

Five trackers (HTTP, gRPC, Kafka, messages, SQL) inside a fetch, asked for by nine kinds of caller: a request in each of two
steps at once, the test itself in a step, a test whose steps a fetcher tells, a scope, a consumed message, a detached hosted
service, a detached flow on a scenario's document, and a fetch inside a fetch for a test and for a request. Every line
recorded is compared with the same fetch when its token cannot be cancelled. **143 of 172 lines differ** on today's
behaviour.

---

## 3. The root cause

### 3.1 Identity is ambient, and every cut has a bridge of its own

| Where the context is cut | What carries the scenario across |
|---|---|
| TestServer, which starts a request on the same kind of unsafe work item (`HttpContextBuilder.SendAsync`), and a socket | request headers |
| gRPC | call metadata |
| Kafka, Service Bus and the other brokers | message headers |
| A Cosmos DB change feed | the document's owner |
| A hosted service's start | nothing, on purpose: it is detached (`ServiceCollectionExtensions.cs:93`) |
| **`HybridCache`'s fetch** | **nothing** |

### 3.2 The cut

`DefaultHybridCache.StampedeStateT.cs`:

| | 9.3.0 | 9.10.0, 10.11.0 | 11.1.0 |
|---|---|---|---|
| `ThreadPool.UnsafeQueueUserWorkItem(this, false)` | `:58` | `:58` | `:62`, `:82` |
| reads each tag's last invalidation | `:186` | `:180` | `:233` |
| reads the L2 | `:196` | `:190` | `:243` |
| runs the factory | `:274` | `:268` | `:324`, `:330` |
| writes the L2 | `:374` | `:368` | `:447` |

The probes ran 10.11.1; its source was read at the tag `v10.11.0`. Everything after the first row runs in one async method,
`BackgroundFetchAsync`, on the cut flow. Microsoft queues it so that one caller's cancellation cannot stop a fetch that others
wait for (the comment above the call says so).

Upstream knows: dotnet/extensions#5648 is open. On 2026-10-07 a maintainer said it will not be in .NET 11 and that they want
to look at it for .NET 12, and its milestone is 12.0. A user reported there on 2026-10-05 that a workaround in the factory
cannot reach the cache's own Redis calls. Suites on 9.x, 10.x and 11.x keep the cut whatever 12 does.

### 3.3 How many others cut a flow under a caller's code

P5 read the IL of 738 assemblies: the newest version of each package in this machine's NuGet cache, and ASP.NET Core 10.0.16.
31 of them cut a flow somewhere, nearly all for a timer, a connection or a pipe of their own. `HybridCache` is the only one
found that runs the caller's own delegate on the cut flow. So the fix belongs at this cache, not at the thread pool.
FusionCache's `HybridCache` adapter keeps the caller's flow (READ, 2.10.0).

### 3.4 Why nobody saw it

- A call that resolves to no scenario is dropped without a word unless `CaptureBackground` is on.
- The wiki says the opposite: "any background work dispatched during that request will inherit the test identity
  automatically" (`Background-Thread-Correlation.md:168`).

---

## 4. Why the suggestion falls short

The suggestion: resolve the scenario when `GetOrCreateAsync` is called and run the factory in a `TestIdentityScope` for it,
carrying only an attributed identity.

| As written | What it does | Measured |
|---|---|---|
| Wraps the factory | Both L2 calls stay nobody's. An L2 hit runs no factory, so its one call is lost | P8: read `unknown`, query kept, write `unknown` |
| Lets a caller without a scenario straight through | The cache joins callers of one key only when their state types match (`DefaultHybridCache.Stampede.cs:79`), and a wrapped call has a state type of its own. One caller with a scenario beside one without: the second gets an `InvalidOperationException` **inside the application** | P3, all versions |
| Wraps "a registered `HybridCache`" | A suite's own mock answers `null`, as its set-ups name the state type | P3 |
| Covers the overloads .NET 10 has | Hybrid 11 adds two whose factory takes a `HybridCacheEntryContext`. They reach suites on net10.0, because the 11.x package brings the 11.0 abstractions. A wrapper built on 10.0 falls to the base class's route: when the first caller leaves, the value is not cached and the factory runs twice | P3 |
| Uses a `TestIdentityScope` | An inherited identity becomes a stated one, so a call made after its test ended stays in the scenario, where today it expires (`BackgroundAttribution.cs:154`) | P3 |
| The same | The call's cause reads `background`, not `request` (`PartyTable.cs:82`), and the request's trace is gone, so with two steps at once the call is placed under their parent and not under its own step | READ, P7 |

The integration package the issue speaks of already wraps the cache this way. Its wrapper and this plan's work beside each
other, whichever is registered first (P8).

---

## 5. What the fix must do

1. Record a cut fetch exactly as the same fetch is recorded when its token cannot be cancelled.
2. Leave the cache as it was: its answers, exceptions, joining, cancellation, options and L2 traffic.
3. Show the application's code what it sees in production. Inside a cut fetch that is no `HttpContext`, no `Activity` and no
   ambient value of the application's own, so a factory that wrongly reads one still fails in tests.
4. Touch only the cache that cuts the flow. A mock, another cache or a test's own fake stays as registered.
5. Never break on a cache newer than Kronikol: what this build does not know is passed on, or the cache is left alone.
6. Keep nothing of a caller alive after its fetch, however long the entry stays cached.
7. Do no harm once the cache flows the context itself (3.2).

---

## 6. The design

The prototype (`prototype/prototype.patch`, research written before its facts) has everything in this section but for what
building R1 changed, which section 11 lists: the caller's state goes on untouched (6.5), the suite's lookups are asked in more
places (6.4), and three things about registrations (6.5).

### 6.1 The caller's flow, given to the fetch

A new internal `CallersFlow` holds two things, taken when the cache is called:

- the caller's `ExecutionContext`, which is one reference;
- what the request being served says in its tracking headers, read at once, because the request may end before the fetch does.

When the fetch begins, `Resume()` gives its flow Kronikol's own ambient values as they are in the caller's context (6.2), and
notes whose flow it was given. The rest of the caller's context is never restored. It is used for one more thing: the suite's
own lookups are asked in it (6.4). A cache hit costs only the taking.

A fetch that is not cut is given the same. It has the ambient values already, and gains the request, which is what its late
L2 write lacks (2.3). Its lookups are still asked where it is, as a test's own factory can move on, into a step of its own
for one. So when Microsoft's cache flows the context itself one day, nothing here has to change.

The fetch has two parts, and they see the caller's request differently:

- **What the caller handed over**, the factory, sees it as the caller's own flow does: while it is being served, before any
  scope the factory begins, and not after. A factory can be the first to build something that lives on, a consumer or another
  host, and that would otherwise be the request's for the rest of the run.
- **The cache's own part**, its reads and writes around the factory, still sees it once it has ended, as the write comes
  after the answer by design. Where something in that part has since said whose it is, or that it is nobody's, it does not.

Whether the request is still being served is asked in the caller's context, where its `HttpContext` is.

### 6.2 Kronikol's ambient values, listed

Kronikol keeps eleven values in `AsyncLocal` fields on its tracking side. Each becomes a `FlowValue<T>`: the same slot, which
also adds itself to a list. `Resume()` copies the whole list, so a value added later is carried without anyone remembering to.

| Value | Declared | Left out, in a cut fetch | Lines of P7 that change |
|---|---|---|---|
| the scope's identity | `TestIdentityScope.cs:50` | a scope's, a message's or the middleware's scenario is lost | 31 |
| the scope's mark | `:53` | a step started in the fetch cannot tell whose flow it is in | 4 |
| the served call's trace | `:58` | with two steps at once, a step started in the fetch goes under the wrong one | 1 |
| the detached flow | `:64` | a hosted service's call reads as one that lost its scenario; a document's owner is lost | 28 |
| from a message | `:221` | a consumer's clean-up leaves the message's scenario in place | 1 |
| the phase | `TestPhaseContext.cs:11` | a call has no phase | 8 |
| the step | `StepCollector.cs:21` | a call of the test's own is not placed by its step | 10 |
| the ambient trace | `TrackingTraceContext.cs:11` | a tracked proxy's span loses its parent | 1 |
| the capture store | `RequestResponseLogger.cs:17` | Kronikol's own tests lose their isolation | 10 |
| the pending focus, request and response | `DiagramFocus.cs:11-12` | the focus a test set lands on a later call | 2 and 1 |

P7 reads the mark and the ambient trace themselves, as it does what a consumer's clean-up leaves; the other counts are
recorded calls and steps. The other `AsyncLocal` fields of the core belong to writing a report or to its tests. A fact names
each of them, so a new one has to be put on one side or the other.

### 6.3 One reader of the request being served

Nine places read the request through `IHttpContextAccessor`. A new internal `ServedRequest.Of(accessor)` reads the headers
of the current `HttpContext` or, in a flow given its caller's, what they said there. The middleware, which is handed its
request, reads it the same way. A fact names the files that may read an `HttpContext`, so a new tracker cannot be a tenth.

| Reader | Takes | In a cut fetch today | R1 |
|---|---|---|---|
| `TestInfoResolver.cs:87`, for every tracker given an accessor | the scenario | nothing | the caller's |
| `TestTrackingMessageHandler.cs:209` | the scenario and the trace | nothing, and a new trace | the caller's |
| `MessageTracker.cs:365` | the scenario and the trace | nothing | the caller's |
| `GrpcTrackingInterceptor.cs:682`, `KafkaTracker.cs:282` | the trace | a new one | the caller's |
| `TestInfoResolver.cs:149` and `TestTrackingServerBridge.cs:19`, two public helpers | the scenario | nothing | the caller's (not in the prototype) |
| `TestTrackingMessageHandler.cs:362`, `HeadersToForward` | the headers it names | nothing | nothing (6.7) |
| `MessageTracker.cs:353`, `IsCurrentRequestFromMyHost` | which host is serving | false | false |

The trace matters as much as the scenario. The report places a service's onward call under its step by the trace of the call
it ran inside (`ReportGenerator.cs:5544`), and the next host's calls take theirs from it.

A tracker given no accessor does not read the request in the request's own flow, and does not here.

### 6.4 The suite's own lookups, asked where the caller was

A framework knows its running test by the context it runs it in, so on a cut flow its lookup throws or answers nothing. In a
flow that was cut from its caller's, every lookup a suite hands Kronikol is asked inside the caller's context
(`ExecutionContext.Run`), by one method, `CallersFlow.Ask`:

- `CurrentTestInfoFetcher`, for every tracker, for `CreateHttpFallbackFetcher` and for `DeferredLogFlushHandler`;
- `CurrentStepTypeFetcher`, for the HTTP handler;
- `Track.TestIdResolver`, for an assertion, a woven step and a step's phase, which a test's own factory can hold.

The source stays `TestContext`, so a call made after the test ended still expires. Proved in real runs of xUnit v3, NUnit 4,
MSTest and TUnit (P6, P9). A fact scans the source for a lookup asked any other way.

### 6.5 The cache

A new internal `HybridCacheCarrier` replaces each `HybridCache` registration, keyed or not, once, with the same lifetime. The
original is built as it was. The result is wrapped only when it is Microsoft's default cache, known by its type's name as the
type is internal. Both `AddTestTrackingContextPropagation` and `TrackDependenciesForDiagrams` do this (Q2): 27 files of the
templates and examples call the second and none the first.

The wrapper passes each call on as it came, but for the factory, around which it puts one that gives the fetch its caller's
flow first:

- **The caller's state is not touched.** The cache joins calls for one key by the type of their state and throws when it
  differs (section 4), and never looks at the factory. The prototype put the state in a carrier of its own, whose type had to
  vary with the state's alone, and even so a call that reached the same cache some other way would have thrown. With the state
  left alone that cannot happen, whoever holds the cache.
- **The new factory is not an async method.** The cache calls it straight from `BackgroundFetchAsync`, so what it restores
  lasts to the end of the fetch, the L2 write included. An async one would undo it on return.
- **The caller's own flow is given back.** For a key the cache will not take (empty, too long) it runs the factory on the
  caller's own flow. The wrapper takes back what it gave, and leaves what the factory itself changed there.
- **Members this build does not know are passed on.** A subclass built on 10.0 inherits the base class's own route for Hybrid
  11's new overloads, which writes the value itself and so changes caching (section 4). At first use the carrier compares the
  running `HybridCache` with the members it was compiled against. If there are more, it emits a small subclass that passes
  each one on, carrying the factory where the member takes one (Q3). Where that cannot be done, because no code can be made at
  run time (Native AOT) or a member is one the emitter cannot express, the cache is left as registered and the run's
  diagnostics say so.

And three things about what is registered, each found while building R1:

- **A suite's own instance stays an instance.** The container disposes of what a factory gave it and not of an instance, so a
  fake that several hosts share would have been disposed of by the first to stop.
- **The cache is constructed without `ActivatorUtilities`.** It has two constructors that take as many arguments, and
  `ActivatorUtilities` refuses to choose between them for a container that does not implement `IServiceProviderIsService`. The
  application's cache could then not be resolved at all.
- **A factory that gives no cache** still gives none.

### 6.6 The read of the L2 (R2)

The cache reads its L2 before it calls the runner, so R1 cannot reach that read. In R2 the carrier builds the cache through a
service provider that hands it the application's `IDistributedCache` in a thin wrapper. Only this cache sees the wrapper; the
application's own registration is untouched. Two rules keep the cache as it was:

- a `MemoryDistributedCache` is handed over as it is, because the cache leaves an in-memory L2 out and knows it by its exact
  type (`DefaultHybridCache.cs:89-90` in 10.11.0);
- an `IBufferDistributedCache` stays one.

On a read, the wrapper has to know which caller the fetch is for. The cache passes its L2 the very string it was given, so the
carrier gives it a fresh string for each call, and a `ConditionalWeakTable` finds the caller's flow by that instance. Two
scenarios asking for one key cannot be confused: in P4 all 200 reads are the first caller's, and with one string for both none
is.

The table holds the flow weakly. The cache can keep a key for as long as its entry, and a flow has its caller's whole context.
The factory the cache was given holds the flow too, until the cache has no more use for that. So a cached key keeps nothing
alive: 0 of 300 callers' contexts after a collection, with all 200 entries still cached (P8).

Both the read and the factory give the fetch its caller's flow. The read comes first. A later cache may read its L2 in an async
method of its own, where what is set in the flow is undone when that returns, and then the factory gives it again.

A read is the caller's part of the work (6.1), as the factory is. What it starts and leaves running, such as the connection of
the L2's client, is recorded as when it is started on the request's own flow.

### 6.7 What stays as it is

- **The first read of each tag.** The cache asks its L2 when a tag was last invalidated before it reads the key (3.2), and
  nothing of Kronikol's runs before that. The read stays nobody's, once per tag and cache. The one for all tags (`*`) comes when
  the cache is constructed, on the flow of whoever resolves it first, with Kronikol or without.
- **The read of the L2 of a default cache registered as an instance**, or by a factory that does not declare that it returns
  one. The L2 is handed over while the cache is constructed, before its type is seen. All else its fetches call is still their
  caller's, as the factory gives the flow (6.5).
- **A fetch belongs to whichever scenario misses first**, and of two that wait for one fetch, to the one that began it. This
  is so today for a token that cannot be cancelled. On a host that several scenarios share, a scenario can therefore have the
  fetch in one run and not in the next, where today it never has it. History reads a scenario that swings between two sets of
  calls as `alternating`, a standing state made for a warm cache among others (`HistoryAnalyzer.cs:632`), and not as a change.
- **`HeadersToForward`** copies headers of the current `HttpContext`, and a cut fetch has none, so they are not sent (Q5).
- **The application's spans.** A cut fetch has no `Activity`, in production as in tests, so its calls' spans start traces of
  their own.
- **A cache registered after the setup call** is not carried. This is the rule hosted services have
  (`ServiceCollectionExtensions.cs:88-91`), and `ConfigureTestServices` runs after the application's registrations.
- **An application's own wrapper around the default cache.** With Scrutor 5 and later it is covered, as `Decorate` registers
  the original again under a key. Made by hand, or with Scrutor 4, it hides the default cache and is left alone (P8, Q4).
- **A flow the application cuts itself** stays cut. `TestIdentityScope.Begin` in it says whose it is.
- **What a factory, or a read of the L2, starts and leaves running** is recorded as when it is started on the request's own
  flow. Under `AddTestTrackingContextPropagation` it keeps the request's scope, as any work a request starts does. Under
  `TrackDependenciesForDiagrams` alone it is nobody's once the request has ended.
- **What the write of the L2 starts and leaves running** is the request's for the rest of the run, as the write itself has to
  be the request's after that has ended. It matters where the L2's client first connects on a fetch's write, which takes a fetch
  told not to read the L2.

### 6.8 Designs not taken

a. **The suggestion as written.** Section 4.

b. **Giving the cache a token that cannot be cancelled** and waiting with the caller's outside. The factory would run on the
   caller's flow and see its `HttpContext`, which hides a real production bug, and callers who all leave would no longer
   cancel the fetch.

c. **Restoring the caller's whole context in the fetch.** It hides the same bug.

d. **Hooking the thread pool.** 30 other assemblies of the survey cut a flow for work of their own, Kestrel, Npgsql and
   StackExchange.Redis among them. That work must not inherit a scenario.

e. **Guessing by time**, giving a lost call to the scenario running then. Two at once make it a guess, and a call in the wrong
   scenario is worse than one in none.

f. **Reaching the factory through the L2 alone**, with no wrapper around the cache. A cache with no L2 has no such hook, and
   giving it one makes it serialize what it did not.

g. **A package of its own.** A suite that is losing calls does not know it, so it would not install it. `HybridCache` itself
   is in the ASP.NET Core framework the core already refers to.

h. **Compiling against the 11.0 abstractions.** As a package reference it would move every suite's `Microsoft.Extensions.*`
   up. As a second assembly loaded when needed it works, but it knows only the members of the day it was built (Q3).

i. **Waiting for .NET 12.** Nothing is promised, and the older caches stay in use.

j. **An option to turn it off.** It would be new public surface, so a minor, for a cache that behaves as it did. It can follow
   when a suite needs it.

### 6.9 Cost

A hit takes about 210 ns where the bare cache takes about 95, and a fetch about half a microsecond more than its two (P4 part
D, the best of sixty short rounds, as other sessions were busy). A suite that hits its cache a million times pays about a
tenth of a second.

As released, in a Release build, on 11.1 and a machine less busy (`r2/cost.txt`, two runs of about 400 short rounds): a hit takes
62 ns where the bare cache takes 40, and 165 with an L2 behind it, for which each call has a key of its own. A fetch takes one to
two and a half microseconds. With an L2 it costs about a microsecond more than the bare cache's. Without one the two runs disagree
on which is the faster.

---

## 7. Releases

Neither release names its number here: each takes the next free patch when it is pushed, claimed first by a message to the
other sessions. A release writes its facts first and sees each fail for its own reason. The prototype was written before any
fact, so it is a reference and not the code to ship.

### 7.1 R1, a patch: a fetch is recorded as its caller's

**Why a patch.** It fixes shipped behaviour and adds nothing to call: every new type is internal.

**Files:**

- new in `src/Kronikol/Tracking/`: `FlowValue.cs`, `CallersFlow.cs`, `ServedRequest.cs` and `HybridCacheCarrier.cs`, without
  6.6;
- the eleven declarations of 6.2, and the readers of 6.3 and 6.4 in the core, `Kronikol.Extensions.Grpc` and
  `Kronikol.Extensions.Kafka`, which can see the core's internals already;
- `ServiceCollectionExtensions.cs`, both setup calls; `Kronikol.csproj`, internals visible to the emitted subclass and to the
  new test project;
- new `tests/Kronikol.Tests.HybridCache/`, in `Kronikol.sln`. It is a project of its own because the newest cache brings the
  11.0 abstractions, which the core suite should not run on. It takes `Microsoft.Extensions.Caching.Hybrid` `11.*`, and 9.3.0
  with `-p:FloorRun=true`: one with members this build does not know, one without. CI finds the project and its floor run
  without an edit (`ci.yml`, "auto-discovered remainder").

**Facts.** Red on 5.35.2 unless marked as a guard.

`HybridCacheFetchTests`, on a TestServer host with the five trackers of 2.4:

1. `A_fetch_that_can_be_cancelled_records_what_one_that_cannot_records`, a theory over the nine callers, comparing every line:
   each field of each call but the ones that are new in every run, so that a field added later is compared too.
2. `The_next_hosts_calls_are_the_scenarios`.
3. `A_fetchs_calls_are_recorded_with_CaptureBackground_off`.
4. `The_write_to_the_L2_is_the_callers_once_its_request_has_ended`, over both tokens and both setup calls. The L2 waits until
   the request has ended before it records, so no run depends on a race.
5. `TrackDependenciesForDiagrams_alone_carries_a_fetch`, the same theory for the other setup call.
6. `A_fetch_of_a_test_that_has_ended_expires`. Red: `None`, not `Expired`. And
   `What_a_fetch_leaves_running_is_not_its_requests_for_ever`, on both setup calls: what it records once the request has
   ended, by itself, for a message and detached, is what the same work records when it was started on the request's own flow.
7. `A_fetch_two_scenarios_share_is_the_first_ones`.
8. `Twenty_scenarios_at_once_each_keep_their_own_calls`.
9. `The_factory_sees_no_HttpContext_and_no_Activity`. A guard.

`HybridCacheUnchangedTests`, guards, each seen to fail on a mutation:

10. `A_carried_cache_answers_as_the_bare_one_does`: P4's script in ten parts on both, with no L2, an L2, a buffer L2 and an
    in-memory one, and two bare caches compared as a control. It covers hits, values a caller could change, throws, refused
    keys, options, tags, ten callers at once with and without a scenario, two types for one key, the first caller leaving, and
    on 11.x the new overloads alone and beside the old.
11. `The_callers_own_flow_is_as_it_was_after_a_key_the_cache_refuses`, also when the factory throws, and for the new overload.

`HybridCacheRegistrationTests`:

12. `A_suites_own_HybridCache_is_left_as_registered`: an instance, a mock made by a factory, another implementation. A guard.
13. `A_cache_is_carried_once_however_often_the_setup_runs`. A guard.
14. `A_keyed_cache_is_carried` (keyed caches came with 9.10).
15. `The_lifetime_and_the_options_stay_the_applications`. A guard.
16. `Every_member_a_subclass_can_override_goes_on_to_the_cache`, by reflection over the running `HybridCache`. It fails on the
    first cache that brings a member the emitter cannot pass on.
17. `A_cache_whose_new_members_cannot_be_passed_on_is_left_as_registered`, through an internal switch for dynamic code, with
    its diagnostic.
18. `A_caller_of_the_cache_itself_joins_one_of_the_carried_cache`: one instance, reached both ways. A guard.
19. `A_container_that_does_not_say_what_it_can_resolve_still_gives_the_cache`. A guard.
20. `The_cache_has_nothing_to_dispose_of`: it fails on the first cache that has, as the container would then dispose of the
    carrier and not of the cache. A guard.

`CallersFlowTests` in `Kronikol.Tests`, which cut a flow themselves and need no cache:

21. `A_flow_given_its_callers_has_every_ambient_value`, a theory over the eleven.
22. `Every_AsyncLocal_of_the_core_is_carried_or_named_with_its_reason`, by reflection.
23. `A_suites_lookup_is_asked_where_the_caller_was`, a theory over the seven that ask one, with
    `Work_inside_work_asks_where_the_first_caller_was` and `Work_that_inherited_its_callers_flow_asks_in_its_own`.
24. `A_caller_that_stopped_its_context_from_flowing_gives_nothing`, `A_callers_own_flow_is_given_back` and
    `Nothing_of_the_callers_own_is_left_behind_by_asking`.
25. `No_code_asks_a_suites_lookup_itself` and, in `ServedRequestTests`, `No_tracker_reads_the_request_itself`: scans of the
    source, so that a new tracker cannot be one more place that loses a call.
26. `ServedRequestTests`: one theory row for each reader of 6.3 in the core, for each part of the work (6.1), while the
    request is served and after, and one fact each in `Kronikol.Tests.Grpc` and `Kronikol.Tests.Kafka`:
    `A_call_in_a_flow_given_its_callers_carries_the_requests_trace`.
27. `AdapterOverrideFlowTests`: each adapter's own `TrackingDiagramOverride` asks its framework by `CallersFlow.Ask` too.

**Mutations**, each caught by a fact above. All were tried on the prototype (`prototype/mutations.txt`):

- each of the eleven values left out of the list;
- the request, or only its trace, not given; the request's flow given only where the fetch was cut;
- the identity lookup, or the step type's, asked on the fetch's own flow; a nested fetch asking the outer fetch;
- a caller without a scenario passed straight through; the state in a type of the carrier's own;
- an async factory; the caller's flow not given back; a new overload not passed on; any cache wrapped.

**Docs:**

- Wiki `Background-Thread-Correlation.md`: `:168` says which work inherits (`Task.Run`, `QueueUserWorkItem`) and which does
  not. `:22` lists `Task.Run` among the work that loses the test, which it does not. A short section on `HybridCache`, with
  what stays as it is (6.7).
- Wiki `Diagnostics-and-Debugging.md`: a Common Issues entry, "Calls behind a HybridCache are missing", and `:514`.
- Wiki `HTTP-Tracking-Setup.md`: "How It Works Internally" gains the caller's flow, and the `HeadersToForward` row its limit.
- Wiki `Tracking-Custom-Dependencies.md`, the `IDistributedCache` example: behind a `HybridCache`, its writes are the
  scenario's from R1 and its reads from R2.
- Wiki `FAQ.md:15`, and `Service-Card.md`'s list of upgrades that move the card's hash once.
- `CHANGELOG.md`, with the behaviour change: scenarios gain calls they made all along, history reads them as changed once
  (Q6), and a dependency reached only through a cached fetch appears for the first time.
- The doc comments of both setup calls. Kronikol4J `docs/REMAINING_PARITY.md`, Not mirrored. `ROADMAP.md`, an Appendix C row
  for 6.7's leftovers.

**Acceptance:** P1, P6 and P9 on the published packages, as `p1-repro`, `p6-xunit3` and `p9-frameworks` run them.

### 7.2 R2, a patch: the read of the L2

**Files:** new `CachesServices.cs` (the provider), `CarryingDistributedCache.cs` (the wrapper) and `FetchesByKey.cs`; the key in
`CarryingHybridCache.cs` and `NewerHybridCacheMembers.cs`; `HybridCacheCarrier.cs`; the doc comment of the setup call.

**Facts**, `HybridCacheL2Tests`:

1. `The_read_of_the_L2_is_the_callers`, over a miss and a hit, on `IDistributedCache` and on `IBufferDistributedCache`. Red.
2. `A_key_two_scenarios_ask_for_is_read_as_the_first_ones`, with one string for both. Red.
3. `A_keyed_L2_is_read_as_the_callers` (from 9.10). Red.
4. `An_in_memory_L2_is_still_left_out`. A guard.
5. `The_application_still_resolves_the_IDistributedCache_it_registered`. A guard.
6. `Nothing_of_a_caller_outlives_its_fetch`: P8's hits, joined calls, and fetches whose L2 read is off. A guard.
7. `The_first_read_of_a_tag_stays_nobodys`, which pins the limit of 6.7.
8. R1's facts 1, 5 and 8 with an L2 behind the cache, so that its read and its write are compared field by field too, for all
   nine callers and both setup calls. Red. The garbage collector runs all through fact 8, as the table holds a flow weakly.
9. `What_a_fetch_leaves_running_is_not_its_requests_for_ever`, now also for what the read of the L2 leaves running.
10. `The_read_before_a_factory_given_the_entrys_context_is_the_callers` (from 11.0), as the override that is made at run time has
    to ask by a key of the call's own too. Red.
11. `What_the_factory_calls_does_not_depend_on_how_the_L2_is_read`, on a stand-in for a cache to come that reads its L2 in an async
    method of its own.
12. `Every_call_on_the_wrapper_goes_on_to_the_L2`, over every member of both interfaces; and fact 10 of R1 now also sees whether a
    call on the L2 can be told to stop. Guards.
13. `The_cache_asks_its_L2_for_nothing_the_wrapper_does_not_have`: it fails on the first cache that tests its L2 for more than
    buffers. A guard.

**Mutations**, each caught by a fact above (`r2/breaks.tsv`): the read not given; one string for every caller; the key changed; the
caller held by the key; the in-memory L2 wrapped; a buffer L2 handed over as a plain one; an L2 not wrapped, by type and by key; the
application's own factory given the wrapper; the read outside the caller's part, and the write in it; the fetch given its flow by the
read alone; a token, a refresh or a removal not passed on; the newer overloads asking by the caller's own string.

**Docs:** the same pages, one line each. #214 closed with a comment that names both releases and says the integration
package's wrapper can go (Q9).

---

## 8. Related

- **#215** (a scenario that hands work to a hosted service cannot claim it): another cut, made on purpose. `CallersFlow` is
  the piece it would need if the owner wants the work claimed. Not decided here.
- **#216** (one background count mixes start-up work, hosted services and lost calls): R1 takes one kind of lost call out of
  that count, and a hosted service's own fetch then reads `Detached`, not `None`. The count itself is that issue's.
- **#201** (no verb lists background calls): why finding these 71 took reading the background calls by hand.
- **`BACKGROUND_ATTRIBUTION_PLAN.md`** (3.17.0): inherited and stated identities, which this plan keeps apart.
- **`GRPC_IDENTITY_PROPAGATION_PLAN.md`** (4.13.0): the same kind of bridge, for the same kind of loss.
- **`CALLS_UNDER_THEIR_STEP_PLAN.md`** (#225): the trace that places a call under its step.

---

## 9. Questions for the owner

Answered on 2026-12-27: "implement the plan in full (go with all your reccommendations)". Each stands as recommended.

1. **One release or two?** **Recommended: two patches.** R1 covers what the issue reports, and more. R2 puts a wrapper in
   front of the application's L2, the more intrusive half, and can be judged alone.

2. **Which setup calls carry the cache?** Only `AddTestTrackingContextPropagation`, as the issue suggests, or
   `TrackDependenciesForDiagrams` too? **Recommended: both.** The templates and examples use only the second, so with the
   first alone most suites would see no change.

3. **Hybrid 11's new overloads, and whatever 12 adds.**
   - a. Emit the subclass that passes them on (6.5). About 50 lines of IL generation, the first in the core.
   - b. A second small assembly built on the 11.0 abstractions and loaded when they are there. Plain C#, but it needs a new
     build for each release of Microsoft's that adds a member.
   - c. Leave a cache with unknown members alone. Simple, and it fixes nothing for suites on the current 11.x.

   **Recommended: a.**

4. **An application's own wrapper around the default cache, made by hand.** Leave it, and say so in the docs, or wrap it too?
   **Recommended: leave it.** Telling such a wrapper from a mock is a guess, and keyed ones are covered.

5. **`HeadersToForward` in a cut fetch.** Leave them out as today, or read them when the cache is called? **Recommended: leave
   them.** Reading them means copying headers on every cache call, hits included, and nobody has asked.

6. **History.** The affected scenarios read as changed once. Accept that and say so, or bridge it with a new history rule as
   #232 did? **Recommended: accept.** #232 bridged a change in how a call is recorded. Where the same release moved calls from
   one test to another, it let the scenario read as changed once. Here the next host's calls could not be marked anyway.

7. **Say when a call made during a scenario is dropped?** A diagnostic would have shown this defect on the first run that had
   it. **Recommended: yes, but as part of #216, not here.** It needs that issue's reading of what is expected and what is
   lost.

8. **A public way to hand a flow on**, for work a suite cuts itself? **Recommended: no.** `TestIdentityScope.Begin` covers it,
   and P5 found no second library that needs it.

9. **When to close #214, and when can the integration package drop its wrapper?** **Recommended:** the wrapper can go after
   R1, which covers what it does and more, and the issue closes after R2. If R2 is declined, it closes after R1.

10. **Placement.** **Recommended: now**, by the roadmap's first rule, that what is shipped and wrong comes first. No roadmap
    row; the `PLANS_STATUS.md` row is its record.

---

## 10. Assumption ledger

| # | Assumption | Basis | If wrong |
|---|---|---|---|
| A1 | The default cache's type is `Microsoft.Extensions.Caching.Hybrid.Internal.DefaultHybridCache` | SOURCE, 9.3.0 to 11.1.0; RUN | The cache is left as registered: today's behaviour. The new project runs on the newest 11.x and goes red |
| A2 | The cache calls the factory straight from the async method that later writes the L2 | SOURCE (3.2); RUN, P4 | The L2 write is nobody's again. Nothing breaks, and fact 4 goes red |
| A3 | It reads the L2 from that method too, through methods that are not async, with the key string it was given | SOURCE (`DefaultHybridCache.L2.cs`, `GetFromL2DirectAsync`); RUN, P4 | R2's read is nobody's again, never another scenario's |
| A4 | It joins calls by their state type and result type | SOURCE (`DefaultHybridCache.Stampede.cs:79`); RUN, P3 and P4 | Fact 10 goes red |
| A5 | No other library runs a caller's delegate on a cut flow | RUN, P5: 738 assemblies and four ways to cut a flow (`UnsafeQueueUserWorkItem`, `SuppressFlow`, `Thread.UnsafeStart`, `UnsafeRegisterWaitForSingleObject`). Not every library, and not a private thread or a queue | Another bridge on the same `CallersFlow` |
| A6 | Each framework's running test is found through the execution context | RUN: xUnit v3, NUnit 4, MSTest, TUnit. READ: xUnit v2, LightBDD, BDDfy, Reqnroll | A test that calls its service directly keeps losing the call on that framework. Requests are not affected |
| A7 | Nothing in a suite depends on the registered cache's concrete type | The type is internal, so only reflection could | A suite that reaches into the cache's private fields finds the wrapper |
| A8 | The emitted subclass behaves on every platform with dynamic code | RUN on Windows only | CI runs the new project on Linux before the release |
| A9 | The cost does not matter in a test run (6.9) | RUN, best of sixty rounds on a busy machine | Measured again on a quiet machine in R1 |

---

## 11. Log

- 2026-12-27, at the owner's request to "critically analyse" #214 "and if it has any validity to it, create a detailed well
  researched plan to fix the underlying problem (which may be different from the proposed solution)":
  - Worked in a worktree of its own (`C:/Code/Kronikol-214`, branch `plan/214-hybridcache-identity`, from `16559d9f`). No
    other session had #214.
  - Read the cache's source at four tags, the `HybridCache` base class at 10.0 and 11.0, TestServer's request start, and
    dotnet/extensions#5648, #6543 and #5568.
  - P1 reproduced the issue and found the L2 calls, the next host's calls and, later, the late write of a fetch that is not
    cut. P3 built the suggestion and measured its faults. P5 looked for other libraries with the same shape.
  - The prototype went through three versions, each corrected by a comparison: the first threw for two overloads on one key
    (P4), did not carry the request's trace and needed a table for the L2 write; the second lost the late write of an uncut
    fetch.
  - On the third version the core suite passed as released (12,751 passed, 2 skipped), and so did step tracking (2,237), gRPC
    (264), Kafka (400, 3 skipped), DispatchProxy (8), MediatR (8), xUnit v3 (33) and NUnit 4 (49). Not run: the end-to-end
    suite, the other packages' suites, and anything on Linux. The prototype was then taken out of `src/`, and its patch
    checked to apply to `16559d9f` and to give back the files that were measured.
  - Two of its checks were blind at first. P4 said 0 while the overload forwarding was removed, until it compared the cases
    where that matters. And one run used a stale `Kronikol.dll`, because MSBuild takes a reference from a `.dll` among the
    project's own items before it looks at the hint path; the probes now exclude their output folders and print the build they
    loaded.
  - Found beside it, and not part of this plan: on NUnit, `CurrentTestInfo.Fetcher` names each test by its fixture
    (`src/Kronikol.NUnit4/CurrentTestInfo.cs:20` reads `DisplayName`; P9 prints it), so the diagnostic report lists a test's
    calls under its class's name.
  - The branch was moved onto `895980fe`, which changes tests and plans only, so every citation stands.
- 2026-12-27, green-lit: "implement the plan in full (go with all your reccommendations)".
- 2026-12-27 and 28, R1 built from its facts, on `895980fe`:
  - Red first: 27 of the 31 fetch facts on 5.35.2's code, and 32 unit facts on skeletons of the new types
    (`r1/red-on-5.35.2.txt`, `r1/red-on-skeletons.txt`). Reading each reason mattered: 18 of the first 28 had failed on a
    check of my own, before they came to the defect.
  - Changed from the prototype while building: the caller's state is no longer wrapped, only the factory (6.5); assertions, woven
    steps and a step's phase ask where the caller was too (6.4); a suite's own instance stays an instance, the cache is built
    without `ActivatorUtilities`, and a factory that gives no cache still gives none (6.5).
  - An outside review of the code found one defect that every fact had passed: a request given to a fetch was seen by all that the
    fetch started, before any later scope, message or detachment, and for ever. A consumer or a host first built in a cached
    factory would have had other scenarios' messages recorded as the first one's. The work is now in two parts (6.1), held by ten
    facts that failed on the code as reviewed (`r1/red-review.txt`). The review also found that each adapter's own
    `TrackingDiagramOverride` lost its test in a cut fetch, two facts that proved less than they said, and that keyed caches came
    with 9.10 and not 10.0.
  - Two faults found beside it, each fixed here with its facts. `AddTestTrackingContextPropagation` wraps each hosted service, and
    the wrapper disposed of nothing, so a service's own clean-up never ran (`r1/red-hosted-services.txt`). And NUnit's
    `CurrentTestInfo.Fetcher` named each test by its fixture.
  - Checks: the core suite (12,844 passed, 2 skipped, and two facts about this release's own files, fixed and run again), the new
    project on 9.3.0, 9.10.0, 10.11.1 and 11.1.0, gRPC, Kafka and every framework adapter's suite, 58 deliberate breaks, each
    caught (`r1/breaks.tsv`), and CI. One script of the new project failed by chance twice in 58 runs, on a tag still being read;
    it was fixed and repeated 704 times. Released as 5.36.1.
- 2026-12-28, R2 built from its facts, on R1's release:
  - Red first: on R1's code 29 of the project's facts fail, and in each of the 18 comparisons the lines that differ are the read's
    alone (`r2/red-on-r1.txt`).
  - An outside review of the first version found three things. What the read starts and leaves running would have been its
    request's for the rest of the run. The flow was given once only, so a cache to come that reads its L2 in an async method of
    its own would have lost what R1 gives. And nothing covered the key in the override made at run time (`r2/red-review.txt`). The
    second was answered with less code and not more: the table holds a caller's flow weakly, as the factory holds it (6.6).
  - Checks: the project on 9.3.0, 9.10.0, 10.11.1 and 11.1.0 (112, 116, 116 and 130 facts), 20 deliberate breaks, each caught
    (`r2/breaks.tsv`), and CI. Released as 5.36.3.
  - A browser job of R1's CI, `E2E (Popups & Flows)`, failed on the commit before the one that was released, 13 facts in three
    minutes, and so did two jobs of other branches that day. It is not this change: the drawing engine comes from
    cdn.jsdelivr.net, and `r1/no-cdn.js` gets both of the failures' faces by stopping requests to it. The report then says
    "PlantUML engine unavailable" where its diagram would be, which the suite takes for a diagram drawn. A test that fails on such
    a page now says so in its output (`PlaywrightTestBase.EngineOutage`).
