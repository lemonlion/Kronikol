# Spanner request values plan: #203

**Written:** 2026-12-27, at 5.35.2 (`main` at `895980fe`, whose `src/` is 5.35.2's). **Status: green-lit 2027-01-02** ("implement the
plan in full, going with your recommendations"), so every question of §9 at its recommendation. **Done: R1 is 5.47.0**, which closes #203,
and R2 and R3 are 5.47.1. §11 has what building it changed: history's rule 13 came between (5.45.1), so R3's rule is 14, and building R1
found F16 to F18.

Evidence labels: **RUN** (measured here on the published 5.35.2 packages with the real client, Google.Cloud.Spanner.Data 5.12.0,
and the EF Core provider 4.0.0, against `Spanner.InMemoryEmulator` 1.0.20; "Google's emulator" is cloud-spanner-emulator 1.5.63),
**READ** (in the source, `file:line` at `895980fe`), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from
#203, not re-measured). Wiki lines are at `4f39b4c`, and Kronikol4J's at `92d6b28`. Every RUN line has its probe and output in
[`SPANNER_REQUEST_VALUES_PLAN.harness/`](SPANNER_REQUEST_VALUES_PLAN.harness/README.md).

#203 reports that a Spanner call tracked through the gRPC interceptor is drawn without its values, at any verbosity: a statement
shows `@p0` and never what `@p0` was, and a commit shows the tables it wrote and nothing of what it wrote in them. It suggests
adding the parameters, each mutation's columns and values, and a read's keys.

**The report is right: everything it says is missing still is.** The suggestion is right in aim, and five of its details have to
change. The issue is wrong on one point. It calls the answers fine, and they have faults of their own, one of them a failed call
drawn as a success.

## 0. Summary

1. **It is a real defect.** Both blocks in the issue come out of the real EF Core provider (RUN). At `Raw` it also breaks a promise:
   `LogParameters` is obsolete because "Raw verbosity now always includes parameters" (`SpannerTrackingOptions.cs:31`), which is
   true only of the ADO.NET wrapper. The reference consumer tracks Spanner at `Raw` through the interceptor. In its published report
   of 2026-12-27, seven writes share two notes, `UPSERT CustomerPreferences` and `INSERT Feedback`, so neither a reader nor
   `kronikol query` can tell one write from another (RUN).
2. **The cause: the interceptor has no reader for a request.** The note is a by-product of naming the call. It holds the two
   things the label needs, the SQL and the table names (`SpannerTracker.cs:310-345`). Answers got a formatter, options and tests
   of their own in #58. That issue took the request side as done: it says the interceptor "currently logs request content (SQL
   text, parameters, mutation details)", over an example that shows only `@customerId`. No test since has held a note against what
   the client sent or what the application got back (§4).
3. **Where the suggestion has to change:**
   - A header such as `INSERT UserActionsGroups (Id, CustomerId, …)` changes the note's first line, and the first line is what
     history knows the call by. Its key moves (RUN), so every commit in every consumer's ledger would read as changed once. Values
     go after an unchanged first line, and no key moves (RUN).
   - Values "through `SqlRowFormatter.ValueText`" would come out as JSON text, `"cust-7"` in quotes, because these are protobuf
     values (RUN).
   - "As the ADO.NET wrapper writes them" copies two faults: an array is written `ids=System.Int64[]`, and a null reads as an
     empty string (RUN).
   - A cap that counts rows inside one mutation never bites. EF Core sends one mutation per entity, so 5,000 rows would make a
     note of some 470,000 characters (RUN). The cap has to count rows over the whole commit.
   - The wrapper writes parameters at `Raw` only, so "at Detailed and Raw" makes the two routes differ unless both change (Q1).
4. **The answers are wrong as well** (F6 to F10, F14). A DML statement that changed one row is answered `0 rows`. A value too large
   for one message corrupts the rows around it. A batch whose second statement fails is drawn as a success, `1 statement [1 row]`,
   while the application's call throws.
5. **`Failures.md` sends a Spanner user in a circle** (F2). It says to set `LogParameters` and `Raw`. The first is not read, and
   the second changes nothing on this route. The same hint would take written values for placeholders, so it has to change with R1.
6. **Three releases.** R1, a minor, is what the issue asks for: what a call sent. R2, a patch: what a call answered. R3, a patch
   under the next history rule: the failed batch, and the calls that are missed or misnamed. R1 and R2 move no Spanner call's history
   key (RUN for R1, READ for R2). A working prototype of R1's notes and hint and of R2's rows is in the harness.

**What you are asked to decide** (§9 has the reasons):

| | Question | Recommended |
|---|---|---|
| Q1 | Are a statement's parameters shown at `Detailed`, the default, or at `Raw` only? | At both, on all three Spanner routes |
| Q2 | A new option, `MaxRequestRows` (default 10, 0 leaves the values out)? | Yes |
| Q3 | Are written rows shown in the form the answers use, `{OrderId: 1, Status: new}`? | Yes |
| Q4 | Fix lists and nulls in the other SQL packages' parameters too? | Yes, in R1 |
| Q5 | Do R3, which needs a history rule? | Yes, for the failed batch above all |
| Q6 | File an issue for EF Core's own interceptor, which records no values either? | Yes |
| Q7 | Comment on #203 and close it when R1 is published? | Yes |

## 1. How far each claim was checked

| # | The issue says | Verdict | Evidence |
|---|---|---|---|
| 1 | `ExecuteSqlRequest`, streamed too: the SQL alone, `Params` and `ParamTypes` never read | **Confirmed** at both verbosities | RUN, READ `SpannerTracker.cs:310-319` |
| 2 | `ExecuteBatchDmlRequest`: each statement's SQL without its `Params` | **Confirmed** | RUN, READ `:315` |
| 3 | `CommitRequest`: one `INSERT {table}` per mutation, with no columns, values or delete keys | **Confirmed**, for a key, a range and "all keys" alike | RUN, READ `:330-345` |
| 4 | `ReadRequest`: `Read table: {table}` | **Confirmed** | RUN, READ `:323` |
| 5 | EF Core's `SaveChanges` writes are commit mutations | **Confirmed**, outside a transaction. Inside one they are batch DML, so the same code is drawn both ways | RUN |
| 6 | The same note at `Detailed` and `Raw` | **Confirmed** | RUN, READ `:327` |
| 7 | "The responses are fine: rows, row counts, the commit's timestamp" | **Wrong** for DML counts, split values, lists and failed batches (F6 to F10) | RUN |
| 8 | `LogParameters`' message holds for the wrapper, not for the interceptor | **Confirmed.** The wiki contradicts itself on it: `Integration-Spanner-Extension` L83 against its options table | READ |
| 9 | The wrapper writes `-- Parameters: customerId=…, p0=…` | **At `Raw` only** (`TrackingSpannerCommand.cs:202-203`), as the other packages that record parameters do, and `ids=System.Int64[]` for a list | RUN, READ |
| 10 | Suggestion: each value through `SqlRowFormatter.ValueText` | **No.** It gives a protobuf value's JSON text | RUN |
| 11 | Suggestion: a header with the columns | **No.** It moves the history key, `3d666aaf` to `08610fae` | RUN |
| 12 | Suggestion: capped like a response's rows | **Yes, counted over the request.** One mutation holds one row in EF Core and in the client's own commands | RUN |
| 13 | Suggestion: values go through `CaptureRedaction` | **Holds** for the note and both phase variants (`CaptureRedaction.cs:84-114`). But a pattern that looks for a column's name finds the written rows, and not a parameter (`p0=ann@example.com`) or a key, which carry no column name (Q1) | RUN, READ |

The issue's line numbers are 5.9.1's. `RequestContent` was at L277-295 and is at L310-328 now.

## 2. Where it stands today

### 2.1 What each route records of what was sent

| Sent | Interceptor and server observer, `Detailed` and `Raw` | ADO.NET wrapper |
|---|---|---|
| A statement, streamed or not | The SQL | `Detailed`: the SQL. `Raw`: the SQL and `-- Parameters: …` |
| A batch of DML | Each statement's SQL | |
| A commit | Each mutation's kind and table, on one line | |
| A read | `Read table: Orders` | |
| `PartitionQuery`, `PartitionRead` | No note, at `spanner:///unknown` | |
| `BatchWrite` | No note, labelled `Other`, at `spanner:///unknown` | |
| A synchronous call on the low-level `SpannerClient` | No record at all | |

The wrapper sees only commands made with `CreateCommand()`, so the empty cells never reach it. The ADO.NET client's own synchronous
methods (`ExecuteNonQuery()`, `ExecuteReader()`) send asynchronous gRPC calls and are recorded (RUN), so the last row concerns code
that holds a `SpannerClient` itself.

### 2.2 Who reads a request's note

A Spanner note is "statement-shaped" (`DependencyCategories.cs:96`): its first line is taken as the call's identity.

| Reader | What it reads | Values after line 1 | The issue's header |
|---|---|---|---|
| History's fingerprint (`CallOperation.cs:36`, `InteractionShape.cs:85-86`, `:502`) | Line 1: its first 120 characters, once ids and numbers in it are marked | The same key, under each rule still kept, 6 to 12 (RUN) | Every key moves (RUN) |
| Warm-up marks, the component diagram's endpoints, `--group-by route`, the service card, `diff --body`'s pairing (`CallOperation.cs:9-14`, `CallPairing.cs:102`) | The same key | The same | Moves |
| `Failures.md`'s Call column (`FailuresDigestGenerator.cs:438`) | Line 1, 120 characters | No value is quoted (RUN) | Column names quoted |
| Folding of repeated calls (`SequenceCollapser.cs:126`) | Not the note | The same | The same |
| `CaptureRedaction` | The whole note and both variants | A pattern for a value finds it (RUN). One for a column's name finds rows only | The columns stand on line 1, apart from the values |
| `ParameterCaptureHint` | The whole note, for anything that looks like a placeholder | **Fires on values**: `@ann`, `$100`, `?id=1`. On 363 of 997 random commits and reads (RUN) | The same |
| `query body`, `grep`, `diff --body` | The whole note | Two writes can be told apart, up to the cap. Past it `diff --body` calls them identical and does not say they were capped (F15) | The same |
| Ingest's content claims, opt-in (`IngestAttribution.cs:370-379`) | The whole note | A claimed id among the values can now attribute the call | The same |

So one rule, "line 1 does not change", keeps seven readers as they are. It also keeps values out of `Failures.md`, whose contract is
that a body is an address and never quoted. A report made with the new notes has no written value in `Failures.md`,
`Failures.jsonl`, `service.json`, `Run.json` or the agent files (RUN). Of the readers that take the whole note, the hint and
`diff --body` have to change with it.

## 3. Findings

| | Finding | Evidence | Fixed in |
|---|---|---|---|
| **F1** | The issue: no value a call sends is recorded, at any verbosity | RUN | R1 |
| **F2** | `Failures.md` and `query failures` tell a Spanner user to "Set both LogParameters = true and Verbosity = Raw on the tracker and re-run" (`ParameterCaptureHint.cs:25-28`). At `Raw` the hint still fires on every statement with a placeholder, five of five. It fires as well on a BigQuery body with no parameter at all, for the `:false` of `"useLegacySql":false`, and would fire on written values (§2.2) | RUN | R1 |
| **F3** | A list parameter is written as its .NET type, `ids=System.Int64[]`, and a null as nothing, `gone=`, which is how an empty string reads. All twelve places that write parameters do this, in nine packages. `ValueText`'s own summary says a value is "written as the same value is in a row (as JSON)" (`SqlRowFormatter.cs:55-61`), where a list is `[1,2,3]`. A map and a JSON document are written as their type's name too (READ) | RUN, READ | R1 |
| **F4** | A commit's first line grows by a name per row: 75,000 characters of `INSERT Orders; ` for 5,000 rows, 300,000 for 20,000. A report draws the first of these as 127 lines of one name, 2,389 px tall, and nothing else. After R1 it is two lines and the rows, 451 px | RUN | R1 |
| **F5** | A failure in Kronikol's own capture fails the application's call. Two were made to fail for the test, after the server had committed: a timestamp that cannot be written, and a suite's redaction rule that throws. Each reached the application as its commit's own exception. The other SQL trackers have a guard since #193 (`SqlCaptureFailure`); Spanner is not on it | RUN, READ | R1 |
| **F6** | A DML statement is answered `0 rows` whatever it changed. The count is in the message's `stats` (`rowCountExact`), which is never read (`SpannerResponseFormatter.cs:21`, `:104-111`). The application was told 1 row | RUN on both servers | R2 |
| **F7** | A value too large for one message is split, marked `chunked_value`, and its pieces are counted as values. The application read 3 rows; the note says 4 and shows `{Id: true, Name: 12, …}` | RUN on Google's emulator | R2 |
| **F8** | A list in an answer is `[2 items]` (`:206-207`). So is a STRUCT, which Spanner sends as a list | RUN | R2 |
| **F9** | The server observer gives an answer to whichever waiting call of the same method it meets first (`SpannerTracker.cs:215-228`). With two in flight, the statement that succeeded was drawn `Error`, and the one that failed as answered, in 490 of 1,000 | RUN | R2 |
| **F10** | **A batch whose statement fails is drawn as a success.** The gRPC call succeeds and carries the failure in `status`, which is never read. The application's call threw `SpannerBatchNonQueryException`; the note says `1 statement [1 row]`, with no error for `Failures.md`, `flow --errors-only` or history to see. At `Raw` the server's message is in the note, and the call still counts as a success. This is #232's class, missed there. The server observer never reads the answer at all, so it has the same fault | RUN, READ | R3 |
| **F11** | A synchronous call on a `SpannerClient` leaves no record: the interceptor does not override `BlockingUnaryCall` | RUN, READ | R3 |
| **F12** | `BatchWrite` is `Other`, and it and the two partition calls name neither database nor table and have no note (`SpannerTrackingInterceptor.cs:145-206` has no case for them, nor has the observer's copy, `SpannerTracker.cs:246-302`). A `BatchWrite` group that fails says so in its own `status`, which is not read either | RUN, READ | R3 |
| **F13** | The wiki's Dapper table says parameters show at `Detailed` with `LogParameters`; the code writes them at `Raw` only (`TrackingDbCommand.cs:237-239`). The shared option has no doc comment saying it needs `Raw` | READ | R1 |
| **F14** | An answer that comes in a phase the tracker leaves out, or on a flow where it cannot tell the test, is dropped and leaves its request open (`SpannerTracker.cs:116-120`). The SQL packages take the open call first, so the answer is its request's (`SqlDiagnosticTracker.cs:315-324`) | RUN, READ | R2 |
| **F15** | `kronikol query` knows a capped body by a footer after a JSON document (`CaptureFootnote.cs:27-35`, `BodyCache.cs:86-89`). A Spanner note is text, so `diff --body` calls two capped notes byte-identical with no word that they were cut. True of the answers today, and of requests after R1 | READ | R1 |
| **F16** | A parameter's value with a line break in it ends the comment that the parameters' line is. Rule 13 (5.45.1) reads the whole note to learn how its statement is written, so the value's second line can change what the first line's strings are taken for, and with it the call's key: `copied`, `from "Orders"` put a literal of the statement in the ledger. Met in every package that records parameters, and R1 would have brought it to Spanner's default | RUN on 5.45.4 | R1 |
| **F17** | A cell of a type that is a sequence of itself (Newtonsoft's `JObject`) ends the process with a stack overflow in `SqlRowFormatter.IsPlainJsonType`; with F3's fix a parameter of one would have too | RUN on 5.45.4 | R1 |
| **F18** | `SqlRowFormatter.Cut` and the answers' own cut a long value within a character of two units | RUN on 5.45.4 | R1, R2 |

A test hid F7. `FormatPartialResultSets_ChunkedValues_CountsRowsCorrectly` (`SpannerResponseFormatterTests.cs:310`) never sets
`ChunkedValue`: it covers rows that span messages, and its name says it covers values that do. The in-process server never splits a
value either (RUN), so no suite that uses it can meet the fault.

## 4. The underlying problem

A Spanner call is two protobuf messages that hold everything: the SQL, the values, the keys, the counts, the failure. Kronikol
reads neither one whole. It reads the fields the label needs, then writes a note from those.

- **On the request side** there is no formatter at all, only two short switches (`SpannerTracker.cs:310-345`). #58 built the answer
  side and recorded the request side as complete.
- **On the answer side** the formatter reads rows and columns, and not the three fields that say otherwise: `stats`,
  `chunked_value`, and a batch's `status`.
- **The tests could not tell.** The commit facts build `new Mutation.Types.Write { Table = "Feedback" }`
  (`SpannerTrackingInterceptorTests.cs:234`), an insert with no columns and no values, and assert that the table is in the note.
  The one probe with the real client since (`CLIENT_FLOORS_PLAN.md` R2a) printed labels and statuses, not notes.

Adding the values alone would close #203 and leave the next field to be found the same way. The fix is one reader for each side
that takes the whole message, tested on messages the real client sent.

## 5. The design

### 5.1 The rules

1. **Line 1 is what 5.35.2 wrote.** It is the call's identity to seven readers. A value never goes on it.
2. **Nothing recorded today is lost.** Every line of today's note is still there, in order. The one exception is F4. A commit's line
   1 names each mutation, as today, until it is as long as the key made from it, and gives the rest by kind and count:
   `INSERT Orders; … ; ... (4991 more: 4991 INSERT Orders)`.
3. **Through the interceptor and the observer, a value reads the same wherever it is shown:** as a parameter, a written row, a key or
   a row read back. One writer serves all four, so a `grep` or a redaction pattern for the value itself finds it in each. The ADO.NET
   wrapper has .NET values, not protobuf ones, and keeps the SQL packages' writer: `True` for `true`, `[bytes: 4]` for base64.
4. **The cap counts over the whole request.**
5. **Kronikol's own failure never reaches the application** (F5).
6. **A note is made only for a record that is made, and once.** Today it is built before the tracker knows whether the call is
   tracked at all.
7. **The application's messages are never changed.** §5.6 has the case where that is easy to get wrong.

### 5.2 What the notes say (RUN, the prototype on the real client's requests)

The issue's example in a report, today and after R1. The page is the published 5.35.2's own, unchanged:

![Today](SPANNER_REQUEST_VALUES_PLAN.harness/picture/before.png)

![After R1](SPANNER_REQUEST_VALUES_PLAN.harness/picture/after-r1.png)

The same as text, its ids shortened:

```
INSERT UserActionsGroups; INSERT UserActions; INSERT UserActionResources
INSERT UserActionsGroups {Id: 11111111-…, CompletedAt: null, CreatedAt: 2026-10-26T20:11:25Z, CustomerId: cust-7, SpaceId: space-3}
INSERT UserActions {Id: 22222222-…, CompletedAt: null, GroupId: 11111111-…, Kind: verify}
INSERT UserActionResources {Id: 33333333-…, ActionId: 22222222-…, CompletedAt: null, Url: https://example.com/r/1}

UPDATE `UserActionResources` SET `CompletedAt` = @p0
WHERE `Id` = @p1
-- Parameters: p1=33333333-…, p0=2026-10-26T20:16:25Z
UPDATE `UserActions` SET `CompletedAt` = @p2
WHERE `Id` = @p3
-- Parameters: p3=22222222-…, p2=2026-10-26T20:16:25Z
…
```

The others (each line after the first is new):

```
UPDATE Orders                                      DELETE Orders
{CustomerId: cust-7, OrderId: 1, Status: paid}     key (cust-7, 2)

Read table: Orders                                 Read table: Orders
columns OrderId, Status                            columns OrderId, Status
key (cust-7, 1)                                    keys >= (cust-7, 0) and <= (cust-7, 500)
limit 5

SELECT OrderId, Status FROM Orders WHERE CustomerId = @customerId AND OrderId IN UNNEST(@ids) AND (@gone IS NULL)
-- Parameters: customerId=cust-7, ids=[1, 2, 3], gone=null
```

| Case | Written as |
|---|---|
| A commit of one kind on one table | Rows alone. With more than one kind, each row starts with its own, as above |
| More rows than `MaxRequestRows` | The first ones, then `... (4990 more rows not shown)`, as a capped result ends |
| A batch of more statements than the cap | Every statement stays, since its tables are named only in its SQL. Parameters follow the first ones, then `... (40 more statements' parameters not shown)` |
| A key | Its parts in primary key order, in parentheses. The request does not name the columns, so neither does the note |
| `all` in a key set | `all keys` |
| INT64, NUMERIC, TIMESTAMP, DATE, JSON | As sent, which for these is text |
| BYTES | The base64 text sent, as the answers show it, so a key can be matched between calls |
| A list | `[red, blue]`, stopping at 500 characters with how many are left. A STRUCT is sent as a list and reads as one, `[1, null]`, without its field names |
| Long text | Cut at 500 characters with its length after it, as in the answers, and never between the halves of a surrogate pair |
| `Mutation.Send` and `Ack` | `Unknown mutation`, as today: they are in the 5.12.0 client and not in 5.0.0, the package's floor |

### 5.3 Where the code goes (R1)

- **`SpannerRequestFormatter`** and **`SpannerValueText`**, new and internal: the prototype's, which compile on the 5.0.0 floor
  (RUN).
- **`SpannerTracker`**: `RequestContent` and `FormatCommitContent` go. An internal `LogRequest` takes the request itself and makes
  the note when a record needs it, once for the record and its variants, as `LogRequestAfterCall` does with a `Lazy`. The public
  `LogRequest(operation, content, rawContent)` stays as it is.
- **The interceptor** (`:44`, `:84`) and **the server observer** (`SpannerTracker.cs:202`) call it. **The wrapper**
  (`TrackingSpannerCommand.cs:202-203`) adds its parameters at `Detailed` too, if Q1 is (a), each cut at 500 characters there. It cuts
  no text today, and a 2 MB string has no place in a note at the default. `Raw` keeps the whole text, as now.
- **`SpannerTrackingOptions`**:
  - `public int MaxRequestRows { get; set; } = 10;`: the most rows, keys, or statements with their parameters that a request's
    note lists. 0 leaves every value out. On the interceptor and the observer that is 5.35.2's note (RUN), but for a commit's long
    first line (F4). In the wrapper it takes out the parameters `Raw` shows today. Negative is 0.
  - `LogSqlText` off still leaves a statement out at `Detailed`, and its parameters with it. It also leaves the values out of a
    commit's and a read's note there, which stay as 5.35.2 wrote them. A suite that turned it off did so to keep what its calls
    carry out of the report, and an upgrade must not start recording it.
  - `LogParameters` stays obsolete and unread. Its message becomes true: "A statement's parameters are recorded with it, unless
    MaxRequestRows is 0. This property is no longer used."
- **The guard** (F5). The one method that logs a request and the one that logs an answer (`LogResponseCore`, which `LogFailure` and
  the observer call as well) catch what they throw, record it once through `SqlCaptureFailure`, and return. What is left in the
  report depends on what failed:
  - The request's values cannot be written: the note is line 1 alone.
  - The answer's note cannot be written: the call is answered without one.
  - The logger refuses the record, as a redaction rule that throws makes it: that record is missing, and the diagnostics say so. It
    is not tried again. `OpenCall` has marked the call answered by then, and the rule would throw again.
- **`WrapUnaryResponse`** (`:229-246`) awaits the call in one `try` and logs outside it, so a failure to log is never taken for a
  failure of the call.

### 5.4 Parameters in the other SQL packages (F3, R1, Q4)

- `SqlRowFormatter.ValueText` writes a list, a map or a JSON document as a row does, as JSON, by the rule the rows already use
  (`IsPlainJsonType`). It does not cut: `ScalarText` cuts what it returns, and would count the first cut's text.
- One helper, `SqlRowFormatter.Parameter(name, value)`, replaces the twelve copies of
  `$"{p.ParameterName}={(p.Value is null or DBNull ? "" : …)}"`. It writes `null`, and cuts at 500 characters what read as a type's
  name until now. Plain text stays whole, as today.
- When parameters are shown does not change in those packages: `LogParameters` and `Raw`.

### 5.5 The hint (F2, R1)

- **The hint reads the statement and nothing else.** For Spanner, a commit's or a read's note is no statement, told by its line 1
  and by what stands under it. For BigQuery, only the body's `query` text is read, and not where `queryParameters` holds the values.
  The prototype is quiet on every random commit and read, with values such as `@ann` among them, and speaks on 5.35.2's notes of
  statements with parameters (RUN).
- **For Spanner the advice becomes what is true there:** values are recorded from this release on, unless `MaxRequestRows` is 0. A
  newer tool reading an older report then says something useful.
- `ParameterCaptureHint.Message` is a public constant that the agent skill quotes (`SkillDriftTests`). It stays, and the category's
  own sentence is chosen beside it.
- **`BodyCache.CappedAtCapture`** (F15) also takes a footer that ends a text note, for its warning alone. What parses a body still
  asks for a document. The footers of §5.2 join the pattern: keys, and statements' parameters.

### 5.6 What a call answered (R2)

- **Rows are collected as each message arrives**, and only the rows a note may show are kept. Today the whole result is held until
  the stream ends (`TrackingAsyncStreamReader.cs:47`). The collector is read in a `try` of its own: inside `MoveNext`'s, a failure of
  it would be logged as the call's and thrown into the application (F5 again).
- **A split value is joined on a copy, on arrival.** Both parts of that matter:
  - The client joins the pieces inside the first message's own object, and Kronikol holds the same object. Joined at the end of the
    stream instead, texts of 2,000,000 characters came out as 2,951,468 and 3,902,902 (RUN).
  - Joined in place, the application itself would read the tail twice (READ, the client's `MergeChunk`).
  - **The naive fix passes on both emulators.** The client hands messages on as they arrive only when they carry resume tokens, and
    otherwise keeps them back until the stream ends. The protocol documents the tokens; the emulator's messages behaved as if they
    had none, and the doubled text appeared once the harness added them. It was not measured against Google's service.
- **A DML statement says how many rows it changed**, in the words the wrapper and every SQL package use: `1 rows affected`, or
  `at least 3 rows affected` for partitioned DML, whose count is a lower bound.
- **Lists are written out** by the writer of §5.2.
- **An answer takes its request's open call first** (F14), and with it the test and the phase, as the SQL packages do.
- **The observer pairs an answer with its request**: the same message object, else an equal one, and never by the method's name alone.
  It holds every request it sees, recorded or not, so the answer to an excluded call is dropped and not given to another.
- **`SpannerResponseFormatter`'s public methods** keep their signatures and their layouts, which differ: a unary answer lists its rows
  with no header line. They share the reading of the rows.

### 5.7 The failed batch, and the calls missed or misnamed (R3, Q5)

Each of these changes what history reads, so they ship together under one rule, the next free number at the push (12 was the last when this was
written, and 13 since 5.45.1, so it is 14).

| | Now | After |
|---|---|---|
| A batch with a failed statement | Answered, `1 statement [1 row]` | `Error`, with the server's message as its reason: `1 of 3 statements [1 row]`. The 3 is the request's, so the interceptor carries it to the answer |
| A synchronous low-level call | No record | Recorded as its asynchronous twin is |
| `BatchWrite` | `Other`, `unknown`, no note | Named by its first mutation, as a commit is, with its rows. A group whose `status` is not `OK` fails the call |
| `PartitionQuery`, `PartitionRead` | `unknown`, no note | The database, the table, and the statement or the read |

The server observer gets the other three with them, as it sees a synchronous call like any other. It has a second copy of the
classifier, which goes, and it starts reading the answer it is given, for its failure alone.

**The bridge** is `RecordedBefore`, as rules 9 to 12 did it. The first two rows need little: a status then, and marks for a call and an
answer that were not there. The last two need more. `HistoryRawCall` has a verb and a path for rules up to 10 and none for 11 and 12,
and its `Head7` reads null as "the same as now", so it cannot say that a call had no first line. That is five or six fields, each
carried by `HistoryJson` as well.

### 5.8 Rejected

| Idea | Why not |
|---|---|
| The issue's header line | Moves every commit's history key (RUN). It also takes two lines per row for EF Core, which sends one row per mutation |
| The whole request as JSON at `Raw`, as unary answers are | Line 1 would change once for every call and move every key. A key made from a document drops its text, so it would not name the table either |
| Written rows as JSON | The note opens with a statement, so no tool could read it as JSON anyway. The answers' rows have this form, and a consumer's redaction pattern then covers both halves (RUN) |
| Reusing `MaxResponseRows`, as ClickHouse.Driver's bulk insert does | A suite that must not store what it writes could not turn it off without losing the rows it reads. MongoDB has `MaxRequestDocuments` beside `MaxResponseDocuments` |
| Bringing `LogParameters` back as a switch | It would mean something else here than in the other SQL packages, where it does nothing without `Raw` |
| Capping a batch's statements too | The statement is the only place its table is named, so a cap would record less than today |

### 5.9 What does not change

Labels, addresses, phases, the public API but for one new option, the history key of a Spanner call under R1 and R2, the ADO.NET
wrapper's answers but for a scalar that is a list, a map or a JSON document, and Kronikol4J's Spanner module, which records over JDBC
and has no interceptor.

## 6. Tests

Each is written first and fails on 5.35.2 unless marked **pin**, which passes before and after.

**R1**, in `tests/Kronikol.Tests.Spanner` unless said otherwise. The requests are the ones the real client sent, parsed from the
bytes in the harness's `requests.ndjson`, so no fact can be written against a message no client makes.

| | Fact |
|---|---|
| T1 | Each kind of request gives the exact note of §5.2 |
| T2 | **Pin**: with `MaxRequestRows = 0` each note is 5.35.2's; at 10 its line 1 is, and its key under every kept history rule |
| T3 | Through the interceptor, unary and streamed, and through the observer: `Detailed`, `Raw`, `Summarised`, a phase with a verbosity of its own, and `LogSqlText` off, where a commit at `Detailed` keeps 5.35.2's note |
| T4 | Twelve mutations of one row list ten rows and `... (2 more rows not shown)`; a batch of twelve keeps all twelve statements |
| T5 | 5,000 rows make a note under 2,000 characters, whose line 1 accounts for every mutation, with the same key under every kept rule. Tables whose names look like ids, and one of 128 characters, are among the cases, since the key marks ids before it is cut |
| T6 | 2,000 random messages, seeded, never throw, and rules 1 and 2 hold for each. The harness's checker fails when the cut is made at 60 characters, so it can fail |
| T7 | Four things that throw leave the application's call and its result alone, with one diagnostic: the request's values (the note is line 1), an answer's note (answered without one), and a redaction rule on the request and on the answer (that record is missing) |
| T8 | A value in a request is redacted in the note and in both variants |
| T9 | `Failures.md` for a failing scenario holds no written value, and no hint where the values are `@ann`, `$100 off`, `https://example.com/?id=1` and `{"active":true}` (core) |
| T10 | The hint speaks on a DML statement whose line breaks after its table and on 5.35.2's notes, with Spanner's own advice; it is quiet on a BigQuery body with `"useLegacySql":false` or with `queryParameters` (core) |
| T11 | `ValueText` and `Parameter` for a list, a map, a JSON document, a null and a long text; a long list as a scalar is cut once and counts its own length; and a source scan that no tracker writes a parameter without the helper (core) |
| T12 | A request that is not tracked builds no note |
| T13 | `diff --body` on two commits that differ in their eleventh row says that both were capped (core) |

**R2**
- DML counts: exact, lower bound and none, streamed and unary.
- Split values: text and lists, over two and three messages, in the last row and past the cap. **One whose first piece the client has
  joined in place before the stream ends** is the fact that catches the naive fix.
- The messages the application reads are equal, field by field, to those the server sent, and a collector that throws changes nothing
  for the application.
- **Pins**: a unary answer's layout, the header's cut at 20 columns, and no note for a stream that brought no rows message.
- An answer in a phase the tracker leaves out, and one on a flow with no test, answer their request.
- Two observed calls answered in the other order, 100 times, and one of them excluded.
- The misnamed fact is renamed, and a true one written beside it.

**R3**: a contract fact for a failed batch, as `FailedCallContract` has for the others, through the interceptor and the observer; a
`BatchWrite` with one failed group; each newly recorded call; `ShapeGuardTests`' corpus under every kept rule.

**Mutations**, each to be caught: a value on line 1; line 1 cut before the key is full; the cap per mutation; `ValueText` for a
protobuf value; the guard taken out of each of its places; the hint reading the whole note; the join made at the end of the stream; the
join made in place; `stats` ignored; pairing by method name.

**No Playwright fact.** Nothing in the page changes. The notes of §5.2 were drawn by the published page with no error, at the same
width as today's and wrapped as the answers' rows are (RUN).

**Acceptance, before each tag:** the harness's probe on the build (`-p:OnBuild=true`), against the in-process server and Google's
emulator, prints §5.2's notes. CI's floor run covers the client's 5.0.0.

## 7. Releases

Numbers are those free today; the next free at the push.

| | Version | Contents | Bump |
|---|---|---|---|
| **R1** | 5.47.0 | F1 to F5, F13, F15 to F18: what a call sent | Minor: a new option, and values recorded that were not. #168's R2 (4.20.0) is the precedent |
| **R2** | 5.47.1, with R3 | F6 to F9, F14: what a call answered | Patch: bug fixes, nothing new to call |
| **R3** | 5.47.1 | F10 to F12, under one history rule | Patch: bug fixes |

R1 closes #203. If Q1 is (b), it still does: `Raw` has the parameters, and commits and reads have their values at both. If only one
of R2 and R3 is wanted, take R3 for its failed batch.

**Documentation with R1**
- **Changelog**: opens by saying that values a suite sends to Spanner are now in its report by default, how `MaxRequestRows = 0` keeps
  them out, and that a redaction pattern that looks for a column's name does not find a parameter or a key.
- **Wiki**:
  - `Integration-Spanner-Extension`: L76 and L83 (request content), "What Gets Captured", the options table with `MaxRequestRows`
    and `LogParameters`.
  - `Integration-Dapper-Extension` L30 (F13), and the `LogParameters` rows of the other SQL pages.
  - `Capture-Time-Redaction`: what a Spanner write now stores, with a pattern for the value itself as the example.
- **XML docs** on the options, `SqlTrackingOptionsBase.LogParameters` among them.
- **Kronikol4J's ledger**: its JDBC recorder writes the same `-- Parameters:` line (`SqlInteractionRecorder.java:162`), so F3 is to
  be checked there.

## 8. Risks

| Risk | What is done about it |
|---|---|
| Values reach reports that did not hold them, personal data among them | The changelog leads with it; `MaxRequestRows = 0` restores the old notes; a suite with `LogSqlText` off records none at `Detailed`. The answers have shown the rows read from the same tables at `Detailed` since 3.0.74, so this is the same data from the other side |
| **A suite's redaction pattern looks for a column's name.** `Email: [^,}]+` covers the rows read and the rows written. It does not cover `p0=ann@example.com`, as a parameter carries its own name, nor `key (ann@example.com)` | The changelog and the wiki say so beside the first point, with a pattern for the value. Q1's (b) keeps parameters out of the default |
| A redaction pattern that needs the end of a value misses one cut at 500 characters | True of the answers today. The wiki will say so |
| A consumer asserts on a Spanner note's exact text | Line 1 is unchanged, so `Contains` and `StartsWith` hold. The changelog shows a before and after |
| Notes get longer, and the page shows a note's first ten lines until it is opened (`TruncateLines`, by the lines of the note and not as wrapped) | A commit shows its first nine rows, as an answer does. In a batch each statement gains a line, so three of EF Core's updates fit where five do now. The rest is one click away, as today |
| A consumer's own `HistoryShapeTemplates` pattern reads a commit's line past the key's length | It would see the shortened line, and such a commit could read as changed once. The changelog says so |
| R2's reader sits in the application's stream | It only reads, on copies, behind R1's guard, with a fact that the application's messages are unchanged |
| R3's rule number is wanted by another plan | Taken at the push, as before |

## 9. Questions

**Q1. Parameters at `Detailed`, or at `Raw` only?**

- **(a) At both**, through the interceptor, the observer and the wrapper. *Recommended.* `Detailed` is the default and where the issue
  was met. The same `SaveChanges` is sent as mutations outside a transaction and as batch DML inside one, so (b) would show the values
  of one and `@p0` for the other. The answers already show the rows read at `Detailed`.
- **(b) At `Raw` only**, which is what the wrapper and the other SQL packages do (with `LogParameters` as well, in theirs). Mutations'
  rows would still show at both, as MongoDB's documents and ClickHouse's bulk rows do. This is the smaller change, and it leaves the
  issue's second example as it is at the default.
- **What speaks for (b):** a suite that redacts by column name is covered for rows and not for parameters (§8), so under (a) an upgrade
  could write a value that suite had kept out. #168's R2 took the same step for MongoDB at the default, but there the field names do
  reach the note.

**Q2. `MaxRequestRows`, a new option, default 10?** *Recommended: yes.* It is both the cap and the off switch. The alternative is to
reuse `MaxResponseRows` (§5.8).

**Q3. Rows as `{OrderId: 1, Status: new}`?** *Recommended: yes*, the form of the interceptor's answers. The alternative is JSON, which
the ADO.NET wrapper's answers use.

**Q4. Fix lists and nulls in the other SQL packages in R1?** *Recommended: yes.* `ids=System.Int64[]` is never what anyone wants, and
Npgsql's `= ANY(@ids)` meets it often (INFERRED). It changes the text of a null, a list, a map and a JSON document in eight other
packages, where `LogParameters` and `Raw` are both on. One history key can move with it: that of a statement made of `SET` lines alone,
which is read from the parameters' line (§10).

**Q5. R3 under a new history rule?** *Recommended: yes*, all of it. A failed batch drawn as a success misleads in exactly the report
someone opens because a test failed. The synchronous calls cost little beside it. `BatchWrite` and the partition calls are rare and
cost the most (§5.7), so the smaller choice is R3 without them, with an issue filed for the rest.

**Q6. An issue for EF Core's own interceptor?** `Kronikol.Extensions.EfCore.Relational` records no parameter value at any verbosity
(`SqlTrackingInterceptor.cs:75`, `:589`), which is this complaint for every other EF Core provider. The hint admits it, and no issue
is open. *Recommended: file it*, with the question of whether the SQL packages should show parameters at `Detailed` too. It is not in
this plan because its answer sets a default for every SQL package.

**Q7. Comment on #203 and close it with R1?** *Recommended: yes*, with Appendix B's text.

## 10. What it leaves

- **#200**, tracking an EF Core context configured with a connection string. One thing for it: the provider's public
  `UseSpanner(SpannerConnection)` overload, given a connection built with the tracked builder, records everything, `SaveChanges`'
  mutations included (RUN: the harness's context is configured so). The provider's internal extension is needed only where the
  application's own `UseSpanner(connectionString)` cannot be replaced.
- **A commit is labelled, addressed and excluded by its first mutation.** A commit of three tables is `INSERT INTO
  UserActionsGroups`, and excluding `Delete` drops a commit that starts with one. The note now shows the rest. Changing the label
  moves history.
- **A folded run of calls shows the first call's values** with `×5` after it, as it does for HTTP and MongoDB bodies.
- **The observer's successful answers have no note**, as documented.
- **`Mutation.Send` and `Ack`** need a higher client floor.
- **A statement made of `SET` lines alone was keyed by its parameters' line**, values and all. Solved since by rule 13 (5.45.1).

## 11. Log

- **2026-12-27.** Written. Four things were corrected by measuring:
  - The observer's mix-up (F9) was first written as certain, from one run. A second run did not show it, so it was counted: 478,
    510 and 490 of 1,000, in three runs.
  - The doubled tail (§5.6) did not appear on Google's emulator at first. It needs messages with resume tokens, so the naive fix
    would pass every test written against either emulator.
  - A list parameter was expected to read alike through both Spanner routes. The wrapper writes its .NET type, which became F3.
  - A commit's line 1 was first cut at 2,000 characters, as far as any reader looks. Drawn in a report, a commit of 5,000 rows opened
    with sixteen lines of `INSERT Orders;` (today it is 127). The key uses 120 characters, so the cut is made there: two lines.
- **2026-12-27, an independent review** of the draft against the source: fifteen findings, each checked again before it was taken. The
  largest: the hint would have read written values as placeholders, so R1 would have added false advice to `Failures.md`; the claim
  that redaction covers everything held for values and not for column names; the guard missed the stream; the observer's pairing still
  had a way to go wrong; the STRUCT form was one no client sends; and R3's history bridge was called one field and is five or six.
- **2027-01-02, green-lit and built.** What building R1 changed or added:
  - **F16.** Rule 13 reads all of a note for its dialect, which the plan could not know. Held to it, the prototype's notes moved a key. The
    reading ends where the parameters begin now (the review below has what the first answer to this broke).
  - **F17 and F18**, met in `SqlRowFormatter` on the way to F3. And a sequence that makes its values as it is read is left to the driver: read by
    Kronikol first, it would have none left, or do its work twice.
  - **§5.5's footer on a text note** is read for a Spanner call alone. A fact from #168's audit says that any other text which ends in such a
    line was not capped, and it is right.
  - A blank statement gets no parameters under it: theirs would be the first line of the note, and what the call is known by.
  - The trackers that listen to a driver's own events (Npgsql, SqlClient, MySqlConnector) list parameters at `Raw` whatever `LogParameters` says. Its
    documentation says so now; whether it should be so is for Q6's issue.
  - 68 deliberate breaks of the package's code, each caught; the harness's probe on the build (`results/r1-acceptance.txt`) prints §5.2's notes, but for the batch's.
- **2027-01-02, an independent review of R1's build**, when its facts, its breaks and CI were green: ten findings, all of them taken. What they
  changed of this plan:
  - **A parameter stands as it was sent.** The first answer to F16 put `-- ` before each further line of a value, so a key of several lines that a
    suite's redaction found in 5.45.5 was stored in clear. And a value was cut at 500 characters before the redaction saw it, in the rows of every
    SQL package as well, where a pattern for a token finds nothing in its beginning. `CaptureRedaction.ContentPatterns` goes over the whole value first.
  - **A batch has its statements first, and a line of parameters for each behind them all**, where §5.2 has each under its own. 5.35.2's note is then
    the beginning of the new one, whole, so no cap of the suite's own and no value can move what history reads in it: with the parameters between the
    statements 291 of 15,000 random batches moved their key under `MaxContentLength`. In Spanner's PostgreSQL dialect a string that ends in a
    backslash is open to the reading, and a quote in a parameter closed it, which put the value in the key.
  - **A statement sent without a parameter it names says `-- Parameters: none`.** The hint told its reader to update the package, and the missing
    parameter was the bug. For a BigQuery call, whose body is recorded whole, there is no hint at all.
  - A commit's line 1 goes on for 500 characters and is shortened only where that is shorter (it was from 120, six rows of a long name), since a
    suite's `HistoryShapeTemplates` can bring what stands further back into the key. One statement's parameters end at 10,000 characters.
  - Lists of the client's own types, a control character (which made a diagram draw the note as `[binary content]`), values cut alike in `query diff`,
    and an exception whose message cannot be read.
- **2027-01-02, R2 and R3 built, and released as one patch (5.47.1).** The review below found that R2 alone would have moved history's keys, which only rule 14 can bridge.
  - #252 had been filed for F9 by then. The observer looks for the request's own object, and then for an equal message of the same method, the one that was sent when the answer says its
    call was. The in-process server hands one object to both callbacks (READ, in its assembly).
  - The bridge is not the five or six fields of §5.7. A raw call can hold the whole call as rules 6 to 13 read it (`HistoryRawCall.Before14`), which the same code makes from the record as it
    was (`RequestResponseLog.RecordedBefore14`), and a mark for a call that was not there.
  - A data file does not say how a call was recorded before, so a merged run that makes one of these calls reads it as changed once. Keeping merged runs from rule 13 instead would have cost
    every merging suite its verdicts until its window had moved on.
  - Held to the real client on both servers (`results/r2-acceptance.txt`): a text of 2,000,000 characters in four messages is one value of 2,000,000, with resume tokens and without, where the
    released code showed four rows for three. Of 1,000 observed pairs none is swapped, where 478 to 510 were.
  - 103 deliberate breaks, each caught but one that changes nothing: the mark on an answer that had no status before and has none now.
- **2027-01-02, an independent review of their first build**: nine findings. Eight are answered in the code or said in the changelog, and the largest was F14's. An answer that 5.35.2 dropped is
  recorded now, and where it was a failure it gave its call a status that no rule had: 678 of 24,000 random calls moved. Such an answer is marked as none for the rules before 14. Further: a
  `BatchWrite` left at its first failed group said that none was committed; a text in hundreds of pieces was joined whole for the 500 characters a note shows; a copy was paired without its
  method; and a stream read on by a second call had its values under the wrong columns, which was so before. The ninth, that an answer should be written at its request's verbosity, holds only
  where the phase it comes in is left out: a fact of 5.16.1 has it follow the phase it ends in otherwise. The other SQL trackers had the same gap there, and have the same rule now.

## Appendix A. Harness

[`SPANNER_REQUEST_VALUES_PLAN.harness/`](SPANNER_REQUEST_VALUES_PLAN.harness/README.md): the probe, the prototype of R1 and R2, and
their output. The prototype was held to rules 1 and 2 of §5.1, to the keys of history rules 6 to 12 and to the new hint, on 56
requests of the real client and 2,000 random ones, with none broken. None of 40,000 random requests made it throw.

## Appendix B. The comment closing #203, to post only at the owner's word

> Fixed in 5.47.0. Through the gRPC interceptor and the server observer, a statement is now recorded with its parameters, a commit
> with the rows it writes and the keys it deletes, and a read with its columns, keys, index and limit, at Detailed and at Raw. The
> first line of each note is unchanged, so history reads no change.
>
> `MaxRequestRows` (default 10) caps the rows over the whole request, because EF Core sends one mutation per entity. 0 leaves the
> values out, as before. They go through `CaptureRedaction` like the rest of a note. A pattern that looks for a column's name finds a
> row but not a parameter, which carries its own name (`p0=…`), so redact those by value.
>
> The answers had faults of their own: a DML statement said `0 rows`, a value split over two messages corrupted the rows, and a batch
> with a failed statement was drawn as a success. 5.47.1 fixes those.
