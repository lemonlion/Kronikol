# Recorded address plan: #233

**Written:** 2026-12-27, at 5.35.2 (`v5.35.2`, `ba664232`; main at `16559d9f`, whose `src/` is 5.35.2's). **Status: complete. R1 released as 5.35.4, R2 as 5.36.2 (2026-12-28).** The owner
green-lit it the same day, with every recommendation of §10 ("implement the plan in full (go with all your recommendations)"). What building
it corrected is in §3 (F15 to F17) and in the log (§12); where that changed the design, §5 says what was built.

Evidence labels: **RUN** (measured here, against the published 5.35.2 packages and tool unless the line says the prototype), **READ**
(in the source, `file:line` at `16559d9f`), **INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #233, not
re-measured). Wiki lines are at `4f39b4c`, and Kronikol4J's at `4ce0c0c`. Every RUN line has its probe and its output in
[`RECORDED_ADDRESS_PLAN.harness/`](RECORDED_ADDRESS_PLAN.harness/README.md).

#233 reports that `kronikol query` and `Failures.md` print `/search/foo%20` as `/search/foo`. The data file holds the text
`Uri.ToString()` writes, with the space itself, and parsing that text trims it. The issue calls this rare, says it raises no false
alarm, and suggests giving `RecordedUri.TryAbsolute`, "the reader most of these share", the repair the merge has had since 5.28.2.

The report is right about the cause and right that it is rare. It is wrong that nothing worse follows. Measured here, `diff --body`
reports differences between two runs that did the same thing, `compare` calls a failing scenario's calls identical to its passing
neighbour's when the lost space is why it failed, and `kronikol ingest` loses the space for good. And the suggested edit is not
enough: it fixes three of the four readers the issue lists. It does not reach the fourth, ingest, the live OTLP tap, or the views that
lose the space without parsing anything.

## 0. Summary

1. **The report is right (RUN).** All four rows of its table reproduce on the published 5.35.2, on Windows and on Linux. So do the
   two effects it had only read in the code: `/foo` and `/foo%20` share a `--group-by path` row, and `diff --body` pairs them.
2. **Two of its statements are wrong and one is half right (RUN).** It does raise false alarms, and hides real ones (F1, F2). Ingest does
   lose the space, permanently (F3). History's verdict is right, as it says, but the evidence names one call as both new and gone (F7).
3. **The cause: an address is kept as display text, and every reader turns it back into an address by itself (§4).** Kronikol writes
   `Uri.ToString()` into every file, while the report's own schema calls the field a `uri`. Reading that text back holds two traps: the
   space at the end, and on Linux a path such as `/orders?page=1`, which parses as a file. Each has been repaired where its symptom
   was seen (4.6.1, 5.28.2), and never in one place. Microsoft's browser handler had the same fault with the same space
   ([dotnet/runtime#70025](https://github.com/dotnet/runtime/issues/70025)).
4. **The merge's repair is complete, so it can be the one repair (RUN).** Of 9,174 built addresses and 1,000,000 random ones, a plain
   parse loses only spaces at the very end, and escaping them again before parsing returns the address. The one exception in the million
   is an address .NET 10 itself writes wrongly (F14).
5. **What is printed without parsing loses more (RUN).** `http`, `grep`, `--group-by route` and history's evidence print the stored
   text through a helper that trims every kind of space. Addresses ending in `%20`, `%C2%A0` and `%E3%80%80` print alike there (F5).
6. **The design: one reader, one way to show an address on a line, and a guard (§5).** `RecordedUri.Read` becomes the only code that
   parses a stored address, and a fact fails the build when anything else does. The stored text, `uri` in `--json`, history's keys and
   its rule 12 do not change.
7. **The same cause has left other faults, which go with it (§3).** On Linux, ingest and the tap read a relative path as a file (F4). A
   path copied from a listing cannot be searched for (F6). `--merge-duplicates` draws one call twice when its last segment holds a
   space or a non-ASCII letter (F8). The OpenTelemetry export sends `url.full` as display text, which is not a URL (F9).
8. **It is rare, and should be ranked so (RUN).** BreakfastProvider's 18 reports hold 18,370 calls to 1,384 addresses, and not one
   holds a space, a non-ASCII character or any escape. The case for the fix is not how often it happens. It is that the tool misleads
   exactly the reader who is looking for a stray space, and that each reader added so far has had to learn this again.
9. **A prototype does all of it** ([`prototype/prototype.diff`](RECORDED_ADDRESS_PLAN.harness/prototype/prototype.diff), 21 files under
   `src/`, 118 lines added and 58 removed). Of its 78 test rows, 54 fail on 5.35.2's code on Windows, and three more on Linux. All pass
   on the prototype, on Windows, and on Linux under .NET 10 and .NET 11. The core suite passes on it but for four tests that failed under
   load and pass alone (§6.3), and all 32 mutants of it are caught (§6.2). Building the release proper, and a review of it, found seven more
   faults (F15 to F21, §3).
10. **.NET 11 has a fault of its own here (RUN, F12).** On 11.0.1 `new Uri("http://h/caf%C3%A9/foo%20")` drops the escaped space, so
    even `HttpClient` asks for another path. No reader can repair that. It looks unreported, and Q5 asks whether to report it.
11. **Two releases, both patches (§7).** R1 closes #233. R2 fixes what is folded and exported. With R1, history reads
    `behaviour-changed` once for an ingested call whose address ends in a space, and on Linux for a relative one (measured, §5.7). No rule
    is bumped.
12. **Five questions for the owner (§10)**, each with a recommendation. All five were taken as recommended.

## 1. How far each claim was checked

| The issue says | Verdict | Evidence |
|---|---|---|
| The four calls of its table print without their end space | Right, on Windows and Linux | RUN (`results/before-5.35.2.txt`, `results/issue-linux.txt`) |
| `--group-by method,path` reads the same paths | Right | RUN (`before-5.35.2.txt`) |
| The `Failures.md` Call column reads `GET /search/foo` and `GET /foo` | Right | RUN (the fact is red, `results/red-core-5.35.2.txt`) |
| Only a space at the very end is lost | Right for what is parsed. What is only printed loses any space there (F5) | RUN (`results/roundtrip-*.txt`, `results/unseen-5.35.2.txt`) |
| It raises no false alarm | Wrong (F1, F2) | RUN (`before-5.35.2.txt`) |
| History isn't affected | Right about the verdict. The evidence it prints is wrong (F7) | RUN (`before-5.35.2.txt`) |
| `/foo` and `/foo%20` would share a row, and `diff --body` would pair them (read, not measured) | Right, and the pairing prints differences that are not there | RUN (`before-5.35.2.txt`) |
| Ingest may not lose anything until the report is read back (read, not measured) | Wrong (F3) | RUN (`before-5.35.2.txt`) |
| `RecordedUri.TryAbsolute` is the reader most of these share | Three of the four listed. `diff --body` parses by itself | READ (`CallPairing.cs:176`) |
| A fix must still pair a report written before it | Right, and it does: the stored text stays (§5.1) | RUN (prototype) |
| It is rare | Right | RUN (§2.5) |

## 2. Where it stands today

### 2.1 What is stored (READ)

Every writer keeps an address as `Uri.ToString()`: the data file (`ReportGenerator.cs:6188`, `:6572` for XML, `:6993` for YAML), the
ingest feed (`InteractionRecord.cs:257`) and the exported span (`OtlpSpanMapper.cs:217`). A call's key in history, in `--group-by
route`, in the warm-up marks and on the service card is made from the same text (`CallOperation.cs:12`).

That text is a documented contract. A `HistoryShapeTemplates` rule is matched against "the path as the data file writes it", unescaped,
"`/a b/` where the request had `%20`" (wiki, Cross-Run-History L546).

### 2.2 Who reads it back

| Reader | Where | Parses with | The end space | `/orders?page=1` on Linux |
|---|---|---|---|---|
| The listing, `steps`, `flow`, `trace`, `compare` | `ReportIndex.cs:402` | `RecordedUri.TryAbsolute` | lost | right since 5.28.2 |
| `--group-by path` | `QueryCommand.GroupBy.cs:171` | `TryAbsolute` | lost, and two paths share a row | right since 5.28.2 |
| `Failures.md`, the Call column | `FailuresDigestGenerator.cs:431` | `TryAbsolute`, on the live address's own text | lost | right since 5.28.2 |
| `diff --body` | `CallPairing.cs:176` | its own | lost, and the wrong calls are paired | right since 4.6.1 |
| `kronikol merge` | `MergeableReportReader.cs:446`, `:503` | its own, with a private repair | right since 5.28.2 | right |
| `kronikol ingest` | `InteractionRecord.cs:328`, `:378` | its own | **lost for good** | **read as a file** |
| The live OTLP tap | `MappedSpan.cs:96` | its own | **lost for good** | **read as a file** |
| `http`, `grep --in uris`, `grep --number`, `--group-by route`, history's evidence | `QueryWriter.OneLine` | nothing: they print the text | trimmed | right |

### 2.3 What reading it back loses (RUN)

`probes/roundtrip-inverse.cs` builds an address from each escaped byte and 22 longer sequences, in eleven positions (the end of a path,
a query and a fragment, just before a `?` or a `#`, inside a path, under schemes of Kronikol's own, with no authority), alone and beside a
non-ASCII character. It then tries a million random ones. "Plain" parses the stored text as 5.35.2 does. "Read" escapes the spaces at
the end first.

| | .NET 10.0.16, Windows | .NET 10.0.12, Linux | .NET 11.0.1, Linux |
|---|---|---|---|
| 9,174 built addresses, lost by plain | 75 | 75 | 42 |
| the same, lost by read | 0 | 0 | 0 |
| 1,000,000 random addresses, lost by plain | 48,652 | 48,652 | 22,071 |
| the same, lost by read | 1 | 1 | 0 |

Every address plain loses ends in a space, but for the one that read loses too (F14). .NET 11's smaller numbers are F12, and not good
news. The text is also stable: reading it and writing it again gives the same text for every scheme and shape tried but F14's
(`results/text-stable-windows.txt`), so a merge of a merge holds what the run wrote.

### 2.4 What a line hides (RUN)

`QueryWriter.Flat` (`QueryWriter.cs:643`) trims with `string.Trim()`, which takes every Unicode space, and folds runs of spaces. The
listing is safe from it, because it prints `PathAndQuery`, which is escaped. The views that print the stored text are not. For six
different addresses (`results/unseen-5.35.2.txt`):

| Called | the listing | `--group-by route` | `http` and `grep` |
|---|---|---|---|
| `/foo` | `/foo` | `/foo` | `/foo` |
| `/foo%20` | `/foo` | `/foo` | `/foo` |
| `/foo%C2%A0` (no-break space) | `/foo%C2%A0` | `/foo` | `/foo` |
| `/foo%E3%80%80` (ideographic space) | `/foo%E3%80%80` | `/foo` | `/foo` |
| `/a%20b` | `/a%20b` | `/a b` | `/a b` |
| `/a%20%20b` | `/a%20%20b` | `/a b` | `/a b` |

### 2.5 How often it happens (RUN)

In the 18 reports of BreakfastProvider's run 52089274371 (5.14.0), 18,370 calls name 1,384 distinct addresses (`results/rarity.txt`). None
holds a space, a non-ASCII character or an escape, and none is relative, so none of the findings below shows there either. The same count over
the probe's own report finds 15 of 22 calls ending in a space, so the counter works. The reports are a consumer's data, so only the counts
are kept.

## 3. Findings the issue does not state

- **F1. `diff --body` reports differences that are not there (RUN).** Two runs call `/orders/foo` (200) and `/orders/foo%20` (404), in
  another order, and get the same answers. `diff old new --body s1/i1` pairs one with the other and prints `3 paths differ`, exit 0. The
  opposite case is worse for a reader: where the new run asks for `/stock/7%20`, it prints `call: Svc GET /stock/7` and `$.found: true →
  false`, so the server seems to have changed its answer when the client changed its question.
- **F2. `compare` says two scenarios made the same calls when they did not (RUN).** A failing scenario asks for `/items/9%20`, its passing
  neighbour for `/items/9`. The answer is `calls: 1 vs 1, identical`, above a footer that says the first differing call is usually the
  answer.
- **F3. `kronikol ingest` loses the space for good (RUN).** The feed holds `Uri.ToString()`'s text when Kronikol writes it, and
  `InteractionRecord.ToLog` parses that with no repair. The diagram, the data file and history of the ingested report all read
  `/orders/foo` for both calls, where the run's own diagram reads `/orders/foo%20`. The wiki promises that an ingest of a store written
  out "draws the diagram the run drew, byte for byte" (Ingesting-External-Captures L58). `RequestResponseLogRoundTripTests` lists `Uri` as
  carried, and checks it with one address that has nothing to lose.
- **F4. On Linux, ingest and the live tap read a relative address as a file (RUN).** `/orders?page=1` becomes `file:///orders%3Fpage=1` and is
  drawn `GET: /orders%3Fpage=1`, and `/orders/7%20` becomes `/orders/7%2520`. On Windows both are right. The wiki says relative paths are
  tolerated (L19). 4.6.1 and 5.28.2 fixed this for `query` and `Failures.md` alone, and not wholly: they ask for `://` anywhere in the text,
  so there too a path whose query holds a URL, `/redirect?to=http://svc/orders`, is still read as a file.
- **F5. The views that print the stored text lose any space at its end (RUN, §2.4)**, and run together a double one inside.
- **F6. What a listing prints cannot be searched for (RUN).** The listing prints `/foo%20/bar`. `--grep "/foo%20/bar"` answers `nothing
  matched`, because the filter reads the stored text, which is unescaped. The same goes for `/caf%C3%A9`.
- **F7. History's evidence names one call as new and gone (RUN).** `new: Caller>Svc GET /colours/red 200; gone: Caller>Svc GET /colours/red
  200`. The verdict, `behaviour-changed`, is right.
- **F8. `--merge-duplicates` keeps both views of a call whose last segment holds a space or a non-ASCII character (RUN).** The wire
  capturer's text is unescaped and the span's is as it was sent, and `InteractionMerger.KeyOf` compares the two texts. `/products/a%20b` and
  `/products/caf%C3%A9` are each drawn twice.
- **F9. The OpenTelemetry export sends display text as a URL (RUN).** `url.full` is `http://shop/products/a b`, where OpenTelemetry [defines
  it](https://opentelemetry.io/docs/specs/semconv/registry/attributes/url/) as an absolute URL according to RFC 3986. TcpTap's activity does
  the same. With an end space, Kronikol's own tap reads another address back.
- **F10. The live tap drops the path of a span whose URL is relative (RUN).** Given `http.url` as `/orders?page=1`, it logs
  `http://unknown/` on Windows, where an ingest of the same span keeps `http://unknown/orders?page=1`. One record, read by two rules. No
  instrumentation is known here to send such a URL, so this is a loose end tied, not a complaint answered.
- **F11. A report does not satisfy its own schema (RUN).** The schema says `"format": "uri"` (`ReportGenerator.cs:8256`), which JSON Schema
  [reads as RFC 3986](https://json-schema.org/draft/2020-12/json-schema-validation#section-7.3.5). With formats asserted, ajv finds 36
  violations in the probe's report (`results/ajv-formats.txt`): every address with a space, a non-ASCII character or no scheme.
  `SchemaValidationTests` turns format checks off, and its addresses hold nothing to escape.
- **F12. .NET 11 drops an escaped end space itself (RUN).** Where an address ends in `%20` and also holds a non-ASCII character, .NET
  11.0.1's `Uri` loses the end: 33 of the 33 such addresses in the table, and none of the 42 others. `HttpClient` given
  `/caf%C3%A9/foo%20` asks for `/caf%C3%A9/foo`. On .NET 10 it is kept. The cause looks like
  [dotnet/runtime#122038](https://github.com/dotnet/runtime/pull/122038). `kronikol` runs on .NET 11 where that is what is installed
  (`RollForward` is `Major`), and a test project on net11.0 loads the same library, so this is ours to survive though not ours to fix (§9).
- **F13. Some trackers lose the character before it is ever recorded (RUN, READ).** A name put into an address unescaped is a different
  fault, at capture. Redis records the key `"user:7 "` as `user:7`, and `user#7` with `#7` as a fragment, in the package and in TcpTap
  (`RedisTracker.cs:179-188`, `RedisProtocolDecoder.cs:444-453`). Cloud Storage records the object `report%20` as `report`. S3 and Blob
  Storage keep theirs. It moves history, so it wants a rule and an issue of its own (Q4).
- **F14. .NET 10 writes one shape of address twice over (RUN).** For a scheme other than `file:`, a path that begins with a Windows
  drive and holds a non-ASCII character comes out of `ToString()` with the path repeated. Dapper's tracker makes such an address for a
  SQLite file (`sql:///C:/Users/José/app.db/main/Orders`). The run writes it right, and a merge or an ingest, which reads the text and
  writes it again, does not. It is [dotnet/runtime#94572](https://github.com/dotnet/runtime/issues/94572), fixed in .NET 11, so nothing is
  proposed here beyond noting it.

Found while building it:

- **F15. A null in one line ends an ingest (RUN).** `"uri": null`, a null `serviceName` or `callerName`, a null among the `headers`, or a null
  `testId` that nothing attributes, stops `kronikol ingest` 5.35.2 with an unhandled exception. The reader asked only that the member be written.
  R1 reads a null text as an empty one, which every pass already takes. The first fix refused the line instead, and a review showed what that
  costs: `--attribute-by-window`, `--setup-window` and `--merge-duplicates` all place a call whose `testId` is null, and it dropped them.
- **F16. The span mapper parses the URL too, to name the call's service (RUN).** On Linux a span whose URL is a path left its service without a
  name (`""`), where Windows names it `http`. The plan's own probe printed it (`results/span-relative-linux.txt`), and §2.2 missed it.
- **F17. Four lines and a search the design had missed (RUN).** `history --calls`, the pairing notes and refusals for a relative address, and
  `--group-by path` for one. And `http` prints `/café/menu%20`, the stored letter beside an escaped space, which was in neither text the search
  read. A sweep over every verb found the first three, and is now a fact.

Found by the review of the first build (all RUN there, and each a fact now):

- **F18. An address without its scheme, `//svc/orders`, is a file on every system.** `Uri` takes it for a server's share, so 5.35.2 records
  `file://svc/orders` and escapes a query into the path. Read as a relative one, as the first build did, the call lost its service's name. R1
  reads it as `http://svc/orders`, which keeps the path and the name and mends the query.
- **F19. A space after an IPv6 host is no part of an address, and escaped it parses as a path.** `http://[::1] ` read as `http://[::1]/%20`. Only a
  feed can hold it. The repair now asks for something after the host.
- **F20. A search for `100%` found `/100 off`,** whose escaped form is `/100%20off`. The escaped forms are searched only for a text with a whole
  escape in it.
- **F21. The guard could be slipped past:** a `Uri` made with `new(...)`, a second parse on a line that holds an allowed one, and the files at the
  root of `src/Kronikol`. It sees all three now, and its own test holds each reader as 5.35.2 wrote it.

## 4. The underlying problem

Kronikol keeps an address in a form made to be read by people, and says nowhere that it does. `Uri.ToString()` is ["the unescaped canonical
representation"](https://learn.microsoft.com/en-us/dotnet/api/system.uri.tostring) of an address. .NET keeps a few characters escaped in it
["to support unambiguous reconstruction of a URI"](https://learn.microsoft.com/en-us/dotnet/api/system.uri), and the end space is the
one hole in that. The field is called `uri`, and the schema calls it one, so each reader took it for one and parsed it.

There were two traps in that, and each was met more than once:

| Trap | Repaired in | Left in |
|---|---|---|
| On Unix, `UriKind.Absolute` takes a path for a file | `diff --body` (4.6.1), `RecordedUri.TryAbsolute` (5.28.2) | ingest, the tap |
| `Uri` trims a space at the end | the merge's private `EndSpacesEscaped` (5.28.2) | everything else |

`RecordedUri` was added in 5.28.2 as the place for exactly this. Three readers were moved to it, the merge's repair went beside it instead
of into it, and nothing stops the next reader from calling `Uri.TryCreate`. So the fault is not that one method lacks a line. It is that
there is no one place an address is read, and no check that there is one.

#70025 shows it is an easy mistake. .NET's browser handler wrote `Uri.ToString()` into its requests, and lost an end `%20`. A .NET maintainer
answered that it "is not the format you want to send on the wire".

## 5. The design

### 5.1 One reader (R1)

`RecordedUri` (`src/Kronikol/Tracking/RecordedUri.cs`, internal) gains `Read`, and `TryAbsolute` is built on it:

```csharp
internal static Uri? Read(string? text)
{
    if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri))
        return null;
    // A bare C:/orders.db, a file with no scheme written, holds no escapes: a % in it is a %.
    if (!text.EndsWith(' ') || !uri.IsAbsoluteUri || !text.StartsWith(uri.Scheme + ":", StringComparison.OrdinalIgnoreCase))
        return uri;
    // Nor does a host, so a space after one is not a %20: http://[::1] would gain a path by it.
    var authority = text.IndexOf("://", StringComparison.Ordinal);
    if (authority >= 0 && text.IndexOfAny(['/', '?', '#'], authority + 3) < 0)
        return uri;

    var kept = text.TrimEnd(' ');
    var escaped = kept + string.Concat(Enumerable.Repeat("%20", text.Length - kept.Length));
    return Uri.TryCreate(escaped, UriKind.Absolute, out var whole) ? whole : uri;
}
```

- `RelativeOrAbsolute`, never `Absolute`. The runtime's own rule is that "a relative Uri wins over implicit Unix path unless uriKind ==
  Absolute" ([`UriExt.cs`](https://github.com/dotnet/runtime/blob/release/10.0/src/libraries/System.Private.Uri/src/System/UriExt.cs),
  release/10.0), so a path is relative on every system. Kronikol targets net10.0 alone.
- A relative address keeps its end space as it is, because `Uri` never trims one. Escaping it would change what the run logged.
- The scheme has to be written. The prototype repaired a feed's bare `C:/data/orders.db ` into `orders.db%2520`, as `Uri` takes a `%` in such a
  path for itself. `probes/shapes.cs` reads 38 odd texts of a feed on both systems; read this way they agree on all of them.
- `TryAbsolute` keeps asking for `://`, so a listing goes on printing `urn:orders:7` whole.

`diff --body`, the merge, ingest and the tap call it. The merge's `EndSpacesEscaped` goes. A file written before the fix, one written after
it and one by Kronikol4J, which writes the escape, all read as the same address, so `diff` pairs across them.

### 5.2 One way to show it (R1)

`RecordedUri.Visible` writes, as its escape, whatever a line cannot show: a space at the end or beside another, and any other space,
control or formatting character. A single space inside a path stays a space. `http`, both `grep`s, the `route` cell, the shape in `diff`'s
notes and in `flow`'s warm-up sentence, the report's warm-up tooltip and its background calls table, the diagnostics page, and a relative
address in the listing and in `Failures.md` print through it. Several of those are HTML or Markdown, where a browser hides an end space just
as a terminal does.

History's evidence needs care, and the first prototype got it wrong. A line in the ledger is `{caller}>{service} {method} {path} {status}`
(`InteractionShape.cs:19`), so a call with no method already has two spaces side by side, which are nobody's address. `InteractionShape.Shown`
therefore applies `Visible` from the path on. A relative address has no slash to say where its path starts, so there it takes the last segment
before the status: the sweep of §5.6 found `GET orders/{n}/notes  200` printed as it is kept. A SQL statement's text is safe: its spacing is collapsed before it becomes part of a key
(`FailureText.cs:47`).

### 5.3 Searching for what was printed (R1)

`--grep` on calls and `grep --in uris` match an address in any form a view prints it: the text the file holds, or, when the search text has an
escape in it, that text as `Visible` prints it, or the address escaped. The search text itself is never unescaped, which would make `%2F` match every
slash.

### 5.4 Ingest and the tap (R1)

`InteractionRecord.ToLog`'s three ways to place an address (as read; with an underscore in its scheme mended; else as the path of
`http://unknown/`) move into one internal function on top of `Read`, which the tap uses too. It reads one that leaves its scheme out, `//svc/orders`,
as an `http` one (F18). That fixes F3 and F4 in both, and F10. The mark
that history's rules 6 and 7 read keeps the older reading, end space trimmed, since that is what those releases wrote.

### 5.5 What is folded and what leaves (R2)

- `InteractionMerger.KeyOf` compares the address ingest records for each view, `AddressOf(text).ToString()`, so an address folds whichever
  way each capturer wrote it, escaped or not, whole or as a path alone. Built first on `Read`, it left `/products/a%20b` apart from
  `http://shop/products/a b`, since a relative address is kept as it was written.
- `url.full` is `AbsoluteUri`, in the export and on TcpTap's activity. A relative address goes as it was logged.

### 5.6 The schema and the guard (R1)

The schema drops `"format": "uri"` and says what the text is: unescaped wherever that is unambiguous, a space at the end included, which a
parser trims. A validator that asserts formats then passes (F11).

A fact reads the sources and fails on any `Uri.TryCreate`, `new Uri(` or `UriBuilder` outside a list, each entry with its file and what it
parses, and fails too when an entry of the list is no longer there. It is modelled on
`RelativeAddressRunTests.No_reader_asks_a_recorded_address_for_what_a_relative_one_refuses`, and has a test of its own on the three readers as
5.35.2 wrote them. As planned it read `Query`, `Ingestion`, `Reports/Merge` and `MappedSpan.cs`. As built it reads all of `src/Kronikol` but the
folders that make addresses, the tool, and both files of the tap, since `Failures.md`, one of the issue's four readers, sat outside the first
list. A second fact runs every verb of `kronikol query` over addresses that end in a space, and fails when a verb is added that it does not run.

### 5.7 History (RUN, prototype)

A run's own keys do not move, because the stored text does not. An ingested run's do, for the calls that were wrong. One feed, ingested
twice by 5.35.2 and twice by the prototype into one ledger (`results/ingest-history-*.txt`):

| Feed | Windows | Linux |
|---|---|---|
| Addresses ending in a space | `behaviour-changed` on the first new run, then quiet | the same |
| Relative addresses with a query or an escape | nothing | `behaviour-changed` on the first new run, then quiet |

Two more move the same way, seen in the review's runs of the readers and not measured through a ledger: an address without its scheme that has a
query, on every system (F18), and a run that hosts the live OTLP tap, for a span whose URL is a path (F10).

R2 moves history for a call that `--merge-duplicates` drew twice and now draws once. The plan inferred the same single notice on the first run. It
comes on the second: the two views were one line of the set, so only the number of calls moves, and a new number has to hold for two runs (RUN,
`probes/fold-history.sh`, `results/fold-history.txt`: ten runs, six by R1's tool and four by R2's).

The recommendation is to accept that and name it in the changelog, as 3.15.1 and 5.28.0 did for theirs. A rule 13 would need a frozen copy of
the faulty parse and a mark on every such record, to spare one notice about a call that really was recorded wrongly (Q2).

### 5.8 Options weighed

| Option | For | Against | |
|---|---|---|---|
| A. The issue's: put the repair into `TryAbsolute` | One method, three readers | Leaves F1, F3 to F11, and leaves the next reader free to repeat it | Its core is kept |
| A′. Pull request #245 (2026-12-11, an outside contributor): A, with `diff --body` and the merge on it as well | Every reader the issue lists, in 33 lines | Leaves F3 to F11 and the next reader | Its core is kept. This plan was written without having seen it |
| B. Store the escaped address (RFC 3986) in the files | What the schema says; any parser can read it | Old files need the reader anyway. Every address with a space or a non-ASCII letter changes text, and with it history's keys, `route` and the rules consumers wrote against the documented form (§2.1) | A question for v6 (Q3) |
| C. Store only the end space escaped | New files parse anywhere | Old files and feeds need the reader anyway. One address would have two texts, before and after, so `route`, the filters and history's keys would tell them apart, or move | No |
| D. Store both forms | Nothing moves | Bytes in every call for something the text already determines | No |
| **E. One reader, one way to show, a guard** | Old and new files alike; nothing stored changes | A program that parses `uri` by itself still has to know, so the schema and the wiki say it | **Chosen** |

### 5.9 What does not change

The stored text in JSON, XML and YAML, and so `uri` in `--json`; history's keys, rule 12 and the ledger; `HistoryShapeTemplates`; `service.json`;
the diagrams a run draws, which come from the live address; and what a merge writes, but for an address with no `//` and a space at its end,
which the merge's own repair passes over (READ, `MergeableReportReader.cs:449`). `compare` stops offering `first differing body` for
two calls whose addresses differ in the space, because they are no longer the same call. The `calls:` section above it now names the difference,
as it does for any two addresses.

## 6. Tests

Written red first. §6.1 and §6.2 begin with what R1 holds; what follows is the prototype's, whose facts are in `prototype/` and run as they are.

### 6.1 Facts

**As released (R1).** `Tracking/RecordedAddressTests`, `Otlp/RecordedAddressTests`, and facts in `HistoryShapesTests`, `TornLineToleranceTests`,
`RelativeAddressRunTests`, `IngestAttributionTests` and `RequestResponseLogRoundTripTests`, whose probe address ends in `%20` now. 58 were red on
5.35.2's code on Windows and three more on Linux; ten more were red with the rest of the release in place, and the review's twenty before their
fixes (`results/r1-red.txt`). Beside the groups below: every verb of `kronikol query` over addresses that end in a space, a verb added later
included; the sixteen shapes of odd text a feed can hold, alike on every system; a null in each member; a history line of every form.
`probes/every-file.cs` reads every file a full run writes, in JSON, XML and YAML, and finds no address without its end (`results/every-file.txt`).

**As released (R2).** Five addresses folded, five pairs in which a view names the path alone, and five pairs that must not be folded, in
`RecordedAddressTests`; eight exported and read back, in the OTLP suite's; TcpTap's activity. Fourteen are red without the fix
(`results/r2-red.txt`), and TcpTap's on 5.35.2's code. The fold that unescapes the text instead of reading it fails three.

**The prototype.** 78 rows: 66 in `Tracking/RecordedAddressTests`, two in `History/HistoryShapesTests`, nine in `Otlp/RecordedAddressExportTests`, one in
`TcpTapTests`. On 5.35.2's code 54 are red on Windows, and three more on Linux (`results/red-*.txt`). The other 21 are controls: an address that
has nothing to lose, a search that must find nothing, a method that is missing.

| Group | Facts |
|---|---|
| The reader | Every address of a table (271 escapes in eight positions, 2,168 addresses) reads back as recorded; a path is no absolute address on any system |
| `query` | The four calls of the issue; `/%20` is not the root; two rows, not one; `compare` names the call; `diff --body` pairs by address, refuses with the new address in its message, and pairs a file that holds the space with one that holds the escape; `http`, `grep`, `grep --number`, `route`; six addresses whose ends a line hides; a search in either form, with `%2F` finding no slash |
| Keys | The end space in `diff`'s two shape notes, `flow`'s sentence, the tooltip and the background table |
| `Failures.md`, the diagnostics page | The Call column, a relative address, the unanswered-calls table |
| Ingest | Every address of the table through `NdjsonInteractionWriter` and back; seven addresses that must read alike on every system; a span whose URL is a path keeps it; the older rules' reading |
| Merge | Every address of the table that ends in `%20`; a relative address as logged |
| History | The evidence and `query history` tell the two paths apart; **a call with no method prints as it is kept** (the control for §5.2) |
| Fold and export (R2) | Four addresses folded; six exported and read back; TcpTap's activity |
| `query.py` | The same searches as the tool, and the end space |
| Schema, guard | A report validates with formats asserted; nothing else parses a stored address, and the guard sees the three parses it replaces |

The three Linux rows are F4's, and CI's core lane runs there. With the code, `RequestResponseLogRoundTripTests` should take an address that ends in
`%20` for its probe, as its own list says `Uri` is carried.

### 6.2 Mutations

**As released (R1).** 65 mutants, on a copy of the tree (`probes/mutants-release.py`, `results/mutations-r1.txt`), each caught by a fact. `linux-span-host-parses` is the
same code on Windows, and was run on Linux. The first pass let two through, the partner's address in a pairing note and a `gone:` line, and both
have a fact now.

**The prototype.** 32 mutants, built into one binary behind an environment variable (`probes/mutants.py`), each run against the facts: all are
caught (`results/mutations.txt`). They turn off each print site, each reader's use of `Read`, and each half of `Read`, `Visible`, `Holds` and
`Shown`. Four are worth keeping in mind when the code is written:

- **`UriKind.Absolute` in `Read`** passed every fact on Windows at first. It fails only on Linux, or on a merge of a relative address, which is
  now a fact.
- **`Visible` for U+0020 alone** passes the four calls of the issue. Only the rows for `%C2%A0`, `%E3%80%80` and the like catch it.
- **`Visible` over a whole history line** passes every address fact. Only the call without a method catches it.
- **`Holds` that unescapes the search text** finds everything it should. Only `%2F` finding nothing catches it.

### 6.3 Proof before each tag

**As released.** The machine the suites usually run on was shared by 26 sessions, so they ran on GitHub, on the release's own commit through a draft
pull request (#247 for R1, #248 for R2): the core suite on Linux and as root in a container, every other test project, every end-to-end lane and
the Release build of `release.slnf`. The core and OTLP suites ran on Windows there too, on a throwaway branch, and the address facts on Linux
under .NET 10.0.12 and 11.0.1 in containers here. The first Windows run gave 12,851 passed and 26 failed: 25 facts of the report's `query.cs`,
which finds its engine by a relative path and had the repository on one drive and the temp folder on another, and one of R1's own, whose
expectation was wrong and was corrected. After publishing, `probes/before-after.sh` with the published 5.35.4 gave the prototype's output but for
one row, where two spellings of a relative address now count as one path (`results/after-5.35.4.txt`).

**As planned.** The whole core suite, the end-to-end suite and `release.slnf` in Release, as for every release; `Kronikol.Tests.Otlp` and `Kronikol.Tests.TcpTap`
for R2; the address facts on Linux under .NET 10 and .NET 11 (`probes/linux-facts.sh`); and after publishing, `probes/before-after.sh` with the
published tool, whose output must equal `results/after-prototype.txt`.

On the prototype the core suite gave 12,806 passed, 2 skipped and 4 failed, on a machine other work had saturated. The four run Node, ask a CDN
or wait 30 seconds, and their three classes pass alone on the same build, 132 of 132 (`results/suite-prototype.txt`). The OTLP suite gave 463
passed and the TcpTap suite 510 passed. The end-to-end suite has not been run on it.

## 7. Releases

| Release | Bump | Holds | Closes |
|---|---|---|---|
| **R1** | patch | The reader and everything that calls it (F1 to F4, F10), showing (F5, F7), searching (F6), `query.py`, the schema (F11), the guard | #233 |
| **R2** | patch | The fold (F8) and `url.full` (F9) | |

Both are patches: bug fixes, with nothing new to call. `RecordedUri` is internal. R1 comes first because R2 uses its reader. They are apart
because R2 changes what other systems receive: a dashboard keyed on `url.full` sees an address with a space or an accent change once (Q1).

**Documentation.** R1: the changelog, with the one-time history change and the feed's end space (§9); the wiki's Ingesting-External-Captures L19 (what `uri`
holds, and that an end space counts) and Querying-Reports L939 (`--grep` matches either form); the `--grep` help (`VerbTable.cs:72`); both copies
of the skill's `commands.md` (L303). R2: the changelog; Exporting-to-OpenTelemetry L30; Integration-Otlp-Extension L115. **Kronikol4J's ledger**, R1: the
schema drops `format: uri`, which the port keeps because it writes the escaped form (`ReportDataSchema.java:72`), and the background table and
tooltip print such an address escaped.

## 8. Edit sites

Lines at `16559d9f`. The rows marked *added* were found while building it (F15 to F17).

| File | Change | Release |
|---|---|---|
| `src/Kronikol/Tracking/RecordedUri.cs:17` | `Read`, `TryAbsolute` on it, `Visible`, `Holds`; `Escaped` with R2 | R1, R2 |
| `src/Kronikol/Query/CallPairing.cs:175-178` | `Target` through `TryAbsolute` | R1 |
| `src/Kronikol/Query/ReportIndex.cs:403` | The fallback for a relative address through `Visible` | R1 |
| `src/Kronikol/Query/QueryCommand.GroupBy.cs:122` | The `route` cell | R1 |
| `src/Kronikol/Query/QueryCommand.Payloads.cs:193`, `:328` | `--grep`; `http`'s line | R1 |
| `src/Kronikol/Query/QueryCommand.Search.cs:105-106`, `QueryCommand.NumberGrep.cs:86` | `grep` | R1 |
| `src/Kronikol/Query/QueryCommand.Diff.cs:206`, `:208`, `:259` | The shape in three notes. `:215`, the JSON, stays as it is | R1 |
| `src/Kronikol/Query/QueryCommand.Narrative.cs:823-826` | `flow`'s warm-up sentence | R1 |
| `src/Kronikol/Query/QueryCommand.History.cs:405-408`, `src/Kronikol/History/HistoryAnalyzer.cs:885` | `InteractionShape.Shown` | R1 |
| `src/Kronikol/History/InteractionShape.cs` | `Shown` | R1 |
| `src/Kronikol/Reports/ReportGenerator.cs:5135`, `:5274`, `:8256` | The tooltip, the background table, the schema | R1 |
| `src/Kronikol/Reports/DiagnosticReportGenerator.cs:129`, `FailuresDigestGenerator.cs:433` | The unanswered-calls table; the digest's relative address | R1 |
| `src/Kronikol/Reports/Merge/MergeableReportReader.cs:441-454`, `:503` | `Read` in place of its own parse and repair | R1 |
| `src/Kronikol/Ingestion/InteractionRecord.cs:326-329`, `:360`, `:366`, `:378` | `AddressOf`, on `Read` | R1 |
| `src/Kronikol.Extensions.Otlp/MappedSpan.cs:96` | `AddressOf` | R1 |
| `src/Kronikol/Ingestion/InteractionMerger.cs:192` | The key from the address ingest records, `AddressOf` | R2 |
| `src/Kronikol.Extensions.Otlp/OtlpSpanMapper.cs:217`, `src/Kronikol.Extensions.TcpTap/TcpTap.cs:991` | `url.full` | R2 |
| `query.py:454-455`, `:542`, in `.claude/skills/` and `templates/skills/` | `visible`, `holds` | R1 |
| `src/Kronikol/Query/VerbTable.cs:72` | The `--grep` help | R1 |
| `src/Kronikol/Query/QueryCommand.History.cs:373` *added* | `history --calls` through `Shown` | R1 |
| `src/Kronikol/Query/CallPairing.cs:182`, `QueryCommand.Diff.cs:221`, `:279`, `QueryCommand.GroupBy.cs:173` *added* | A relative address in the pairing notes, a refusal's rows and the `path` cell | R1 |
| `src/Kronikol.Extensions.Otlp/SpanToInteractionMapper.cs:318` *added* | The service's name through `Read` | R1 |
| `src/Kronikol/Ingestion/InteractionRecord.cs:241` *added* | A null text reads as an empty one, and a null header is left out (F15) | R1 |
| `src/Kronikol/Ingestion/IngestPipeline.cs:1294` *added* | The message of a predicate that threw | R1 |

## 9. Risks

1. **A feed with a stray end space.** A capturer that writes `"uri": "http://h/orders "` by accident was trimmed without a word, and will read
   `/orders%20`. It cannot be told from a real one, since Kronikol's own writer writes that space for a real `%20`. The changelog and the wiki
   say so.
2. **.NET 11 (F12).** An address that ends in a space and holds a non-ASCII character cannot be held by .NET 11's `Uri`. A run on .NET 11 loses
   nothing by it, as its client sent no space either. A .NET 10 run's file read by `kronikol` on .NET 11 prints that one address as today. The
   facts pass on both (RUN).
3. **`--grep` finds more.** A search text with a `%` now matches the escaped form too, so `--grep %20` finds every address with a space, where
   it found only a literal `%2520`.
4. **A script that reads the text output.** `http` and `grep` print `%20` where they printed nothing. `--json` keeps `uri`; its `summary` and
   `path` values change for these addresses, as they are the listing's.
5. **Other plans in flight.** #239 (body addresses) edits lines beside these in `CrossRunBodyDiff` (`QueryCommand.Diff.cs`) and in `query.py`'s
   `cmd_grep`, so whichever ships second has a small conflict to settle by hand. #221 edits `InteractionShape.cs` and #240 `InteractionRecord.cs`,
   both in other functions. Nothing in them contradicts this plan. (Read from their patches and worktrees on 2026-12-27.)

## 10. Questions for the owner

1. **One release or two?** Recommended: two patches, R1 then R2. R1 closes the issue and changes only how Kronikol reads and prints. R2 changes what
   an OpenTelemetry backend receives, and deserves a changelog entry of its own. One release would also be sound, and is one round of the release
   steps instead of two.
2. **History: accept one `behaviour-changed` on ingest, or bridge it with a rule 13?** Recommended: accept it, named in the changelog (§5.7).
3. **The schema: drop `format: uri` and say what the text is?** Recommended: yes, now. And add one line to `V6_PLAN.md`'s questions: whether v6's
   data file should hold the escaped address, which is option B, and the only fix that also serves programs that parse the field themselves.
4. **File the trackers' own losses (F13) as an issue?** Recommended: yes. "A Redis key or a Cloud Storage object whose name holds a space at its
   end, `#`, `?` or `%` is recorded as another name." It is a fault at capture, so its fix moves history and needs a rule of its own.
5. **Report the .NET 11 fault to dotnet/runtime?** Recommended: yes, from the owner's account. A draft with a four-line repro is in the harness
   (`UPSTREAM_DOTNET_DRAFT.md`). Filed on 2026-12-28 as dotnet/runtime#139934.

## 11. What it leaves

- F13 and F14, as above.
- `HttpRequestExtensions.GetUri` (public, used nowhere in `src/`) builds an address from ASP.NET Core's decoded path, so `%23` in a path starts a
  fragment (READ, `HttpRequestExtensions.cs:27`). Nothing of Kronikol's is wrong for it.
- Whether v6 stores the escaped form (Q3).

F13 is filed as #255. The others are in ROADMAP's Appendix C.

## 12. Log

- **2026-12-27.** The issue checked on the published 5.35.2, on Windows and Linux. The sweep, the siblings, the reference consumer's counts and
  the prototype. The first design covered U+0020 alone and applied `Visible` to a whole history line; reading `QueryWriter.Flat` and `ShapeCall`
  corrected both before this was written, and each has a fact. The .NET 11 fault was found by running the sweep there. The consumer's count was
  first taken from the first page of each listing (2,160 calls) and was taken again over all of them.

- **2026-12-27, building R1.** The tests came first: 58 red on 5.35.2's code on Windows, three more on Linux. Building it corrected the prototype
  four times (F15 to F17, and the drive path in §5.1), and a fact that runs every verb found two of them. A review by an agent that had the code
  and the goal, and none of these notes, found ten faults in the first build, F18 to F21 and the null `testId` among them; each is a fact that
  was red first. The machine had 26 sessions on it, so the suites ran on GitHub, through the draft pull requests #247 and #248. #245 came to light
  while listing the open pull requests to see how one is worded here; the search for existing work when this was planned had looked at issues only.

- **2026-12-28, R2.** What history says when the fold starts was measured, and is not what this plan had inferred (§5.7). F13 is filed as #255, and
  F12 as [dotnet/runtime#139934](https://github.com/dotnet/runtime/issues/139934), its repro run again on 10.0.12 and 11.0.1 that day. A browser
  test failed once on R1's commit (`SearchTabTests`, "0…" read for "0"): it read a count that may still grow, on a slow runner, and waits now.
  Reading this plan against the code while CI was queued found two more things: the fold did not see a path alone (§5.5), and §8 still said a
  null makes a line malformed, which the review had changed.

- **2026-12-28, after publishing.** The published 5.36.2 draws the 20 calls of fifteen pairs where 5.35.4 drew 28, and exports no `url.full` that is
  no URL where 5.35.4 exported nine of fifteen (`results/fold-pairs.txt`). Its history output is the recorded one. Running the history action's lane
  again once it could install the tool showed that the lane had not been able to pass since 2026-11-04: it saved every `History.run.json` of the
  checkout, and `STEP_PHASE_PLAN.harness` holds 58. It takes its own leg's now, and its last check counts a leg that passed in an earlier attempt.

## Appendix A. The comment that closed #233

> Fixed in 5.35.4. `kronikol query`, `Failures.md` and `diff --body` now read an address that ends in `%20` as the run recorded it, from reports
> already written as well as new ones.
>
> Two things in the report turned out worse than it says. `diff --body` paired `/orders/foo` with `/orders/foo%20` and listed differences between two
> runs that had done the same thing, and `kronikol ingest` dropped the space for good, so the ingested diagram and data file named another path. On
> Linux, ingest also read a relative path such as `/orders?page=1` as a file name. All three are fixed.
>
> The merge's repair is now the one reader every part of Kronikol uses for a stored address, and a test fails if anything else parses one. `http`,
> `grep` and `--group-by route` print a space nobody could see as `%20`, and `--grep` finds a path the way the listing prints it.
>
> If you ingest a feed whose addresses end in a space, history reports `behaviour-changed` once for those calls after the upgrade, because they are
> recorded correctly from then on.
