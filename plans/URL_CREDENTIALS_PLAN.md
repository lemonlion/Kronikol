# A credential in a URL: redact it wherever a record holds the URL, and keep less where nothing reads it (#221)

**Written:** 2026-12-27, at `16559d9f` (5.35.2) · **Status:** green-lit in full by the owner on 2027-01-02, every question of section 9
as recommended. R1 shipped as 5.45.5 the same day; R2 follows. Section 12 is the record, and says what had moved since 5.35.2. ·
**Issue:** #221, filed by the owner on 2026-10-29 from #125's finding F17. ·
**Harness:** [`URL_CREDENTIALS_PLAN.harness/`](URL_CREDENTIALS_PLAN.harness/README.md): every probe with its results, and the
prototype with its tests as one patch.

Code citations are to `16559d9f`. `main` has moved one commit since, `895980fe`, which changes tests only. Wiki citations are to the
wiki's `origin/master` at `4f39b4c`.

---

## 0. Summary

**The issue is right about the defect.** `CaptureRedaction.Secrets()` keeps an API key out of every file when a client sends
it as a header, and stores it when the client sends it in the URL.

**It is wrong about two things, and the defect is wider than it says:**

- **No history bridge is needed.** Every history rule Kronikol keeps already reads a query's names and drops its values. When
  the value is replaced, the name kept and the path left alone, no call line moves under any rule. Two rare cases do move, once
  (section 5.7). That removes most of the work the issue expects.
- **The history fragment is written by every run**, not only "when history is on", and it holds the value in its ordinary
  `path`.
- **A record holds a URL in seven places, and the issue names one.** Beside the call's address there are its phase variants, the
  marks older history rules read, a header such as `Location`, an error message, a browser action's label, and the note of an
  action or of a call that failed. Within a URL, a password can also sit before the host (`https://user:password@host`).
- **`kronikol ingest`, `kronikol export` and ProxyTap redact by default**, and all three let it through. So it reaches people
  who never chose a preset.

**Measured on the published 5.35.2, with `Secrets()` on** (P1): of 26 cases, most of them sent by real SDK clients, 17 leave the
credential in at least one file of the run. The same key sent as a header reaches none. A browser action's label also puts one in
`history.jsonl`, the ledger the docs say to commit (P11).

**The root cause** is not a missing list of names. The policy covers the members somebody remembered, and nothing fails when
one is missed. Several things are written about calls without passing it, and two files keep more than anything reads
(section 3).

**The plan** is two releases:

- **R1, a patch: keep less.** The fragment stops holding query values, and a service card's hosts stop holding user names and
  passwords. Nothing reads either. It helps every suite, with redaction on or off, and adds no option.
- **R2, a minor: the policy covers every place a record holds a URL**, and what is written about calls beside the records. It adds
  the list of names the issue suggests, covers the two taps and the command line, and adds two tests that fail when a new place
  appears.

A prototype of both brings the 17 leaking cases to 0, with the same history lines and the same service card behaviour.

Eight questions for the owner are in section 9. The first, which names are redacted by default, is the one that decides what
users see.

---

## 1. The issue, claim by claim

| The issue says | Found |
|---|---|
| `Apply` never reads `Uri` | **True** (`src/Kronikol/Tracking/CaptureRedaction.cs:84-114`). It does not read the phase variants' `Uri` or the internal marks' either |
| It is stored at `Raw` by every tracker that keeps the URL, and by the HTTP handler always | **True** (P1) |
| It is stored at `Detailed` and `Summarised` for a Blob call on the account itself | **True** (P1, rows 22 and 24) |
| It is in the history fragment "when history is on" | **Wrong.** `GenerateHistoryFragment` is on by default (`src/Kronikol/ReportConfigurationOptions.cs:943`), so every run writes `History.run.json` unless `KRONIKOL_HISTORY=off` |
| Rules 6 and 7 key a call by its query's values, and the fragment carries that as `path7` | **Wrong twice.** The rules read the string and then drop the values (`src/Kronikol/History/InteractionShape.cs:159-168`). And the values are in the ordinary `path` (`:366`): in the 58 fragments this repository holds from a consumer's runs, 282 of 12,754 calls carry some there, and none has a `path7` at all (`p2-rules/fragments.txt`) |
| The marks added in 5.27.6 and 5.27.9 keep the old URL | **True, and it matters.** With BigQuery against an emulator at `Detailed`, the stored URL is clean and the fragment alone holds the key (P1, row 13) |
| A fix "needs the same bridging as any other change to a recorded URL" | **Wrong** (section 5.7) |
| It affects "everyone who opted into `Secrets()`" | **Too narrow.** `ingest`, `export` and ProxyTap redact without being asked |
| A list of parameter names beside `DefaultSecretHeaders` would fit | **Right**, and R2 has it. On its own it closes one of the seven places |

---

## 2. What happens, measured

### 2.1 Where a credential lands (P1)

Each of 27 cases carries a credential of its own through the published 5.35.2 handlers with `Secrets()` on: 20 through real SDK
clients, and 7 through a plain `HttpClient`, one of them the control. The run then writes every report file, with the data file in
JSON, XML and YAML, and each file is decoded and searched for every credential (`p1-lands/scan-5.35.2.txt`,
`scan-prototype.txt`).

| How the credential travels | Files that hold it, 5.35.2 | Prototype |
|---|---|---|
| `x-goog-api-key` header, the control | 0 | 0 |
| `?key=`, and SignalR's `?access_token=` | 7 | 0 |
| An S3 presigned URL (AWSSDK.S3) | 6 | 0 |
| BigQuery and Cloud Storage `ApiKey`, `Raw` | 6 | 0 |
| BigQuery `ApiKey` against an emulator, `Detailed` | 1, the fragment | 0 |
| A SAS URL: a blob or a queue at `Raw`, the Blob account at every level | 6 | 0 |
| A resumable upload's session URL (Cloud Storage, `Raw`) | 6 | 0 |
| An interceptor's exception that quotes the URL | 6 | 0 |
| A user name and password in the URL | 4, `service.json` among them | 0 |
| `Location` answering with a SAS URL; Azure's `x-ms-copy-source` | 4 | 0 |
| The same clients where the tracker drops the query (`Detailed`, `Summarised`) | 0 | 0 |

The files are the data file in each of its three formats, `TestRunReport.html`, `Failures.jsonl`, `Failures.md`,
`History.run.json` and `service.json`. Two more hold it when an option writes them: `CiSummary.md` and `DiagnosticReport.html`.

### 2.2 Ways the issue does not name

- **A redirect the client follows** (P8). .NET rewrites the request's address, and the response half of the record is read from
  there (`src/Kronikol/Tracking/TestTrackingMessageHandler.cs:317`). A download that redirects to a signed URL stores the
  signature, though the test never sent it.
- **A browser action** (P11). An ingested Playwright step has the action as its label and its full title as its note, such as
  "Navigate to https://…". With `ingest`'s default redaction on, a credential in that URL reaches the report, `service.json`,
  the component diagram and `history.jsonl`, because history reads a user action as a call, and its label as written.
- **An address .NET cannot split** (P16). In `mongodb://user:password@one,two/db` and `jdbc:postgresql://user:password@host/db`
  the password is read as part of the path. Ingested on 5.35.2 with the default redaction on, one such record puts it in seven
  files, the service card and the ledger among them.
- **A failure's message, kept twice** (P16). `TrackingProxy`, the OTLP receiver and eight other trackers keep an exception's
  message as the call's note as well as its `Error`. A policy that cleaned `Error` alone would leave the note.
- **A span's name** (P16). Some instrumentation names a span by the URL it calls, as Next.js does (`fetch GET https://…`). Given to
  `ingest --spans`, the name is drawn in the call's popup.
- **The OTLP receiver** (P10). A span's `url.full` is stored as it was exported, in a capture file and in the process's own
  store. The docs say this tap redacts before its sink (`Exporting-to-OpenTelemetry.md:155`,
  `src/Kronikol.Extensions.Otlp/OtlpExportOptions.cs:32-35`). It has nothing that does.
- **A torn capture line** (P12). `ingest` quotes the first 80 characters of a line it cannot parse, in the report and on the
  console, before the redaction it applies on replay. A record starts with its address, so a password there shows.
- **A key in a header spelt another way** (P5). `api-key` is on the header list and matches in that one spelling. Of 189
  surveyed API providers that take a key in a header, 12 call it `apikey` and 6 `api_key`. Another 6 use Azure API
  Management's `Ocp-Apim-Subscription-Key`, which is not on the list.

### 2.3 Nobody can close it today

- **A `Custom` hook cannot.** One that strips every query still leaves the key in the fragment, because the marks older history
  rules read are internal and the hook never sees them (P2, last block).
- **`export`'s default redaction protects nothing that leaves.** An export never carries headers
  (`tests/Kronikol.Tests/Tool/ExportCommandTests.cs:381-388`), and the address, which it does carry, goes out as captured.
- **The wiki's own check does not see all of it.** `kronikol query grep … --count` reads the data file only: for row 13 it
  prints 0 while `History.run.json` holds the key (`p9-diff/wiki-check.txt`).

---

## 3. The root cause

### 3.1 The policy is a list of the members somebody remembered

`Apply` names the members it cleans. From 3.0.44 (2026-08-21) those were the headers, the content and the phase variants'
headers and content. The error was added in 4.20.5, after an audit found it. The address was there from the start and never on
the list. Nothing in the code or the tests says which members can hold a credential, so nothing failed. The capture format has
such a guard: `RequestResponseLogRoundTripTests` fails when a member is added and nobody says whether the format carries it.

A list of parameter names fixes the query, and leaves the next member to be found the same way.

### 3.2 Some of what is written never passes it

The policy runs when a record is stored. These are written another way:

- **The taps** write to a sink of their own, which may be a file the process-wide policy never sees. ProxyTap carries a second
  copy of the header list and applies it to headers only. The OTLP receiver applies nothing.
- **`ingest` reports on records before it replays them.** A torn line and a predicate that threw are described from the raw
  record (`src/Kronikol/Ingestion/IngestPipeline.cs:829`, `:1294`).
- **History quotes the ledger.** A verdict names the calls that are new and gone (`src/Kronikol/History/HistoryAnalyzer.cs:695`),
  so a line an older release wrote is copied into the new run's report.
- **Spans** are drawn from their own store, by name.

### 3.3 Two files keep more than anything reads

- **`History.run.json`** holds each call's address before any rule, so that a later rule can read it again. No rule reads a
  query's values. Nor do a user's own `HistoryShapeTemplates`: "The query string is not offered to them; its values are dropped
  whatever they hold" (`InteractionShape.cs:135`).
- **`service.json`** writes the URL's authority as a party's host, user name and password included
  (`src/Kronikol/CallGraph/MessageTable.cs:238`). Those say who called, not where.

Both do so with redaction off as well, in files that CI hands from job to job.

---

## 4. What the fix must do

1. Replace a credential in a URL wherever a stored record holds the URL, in every file a run writes.
2. Do the same for what is written about calls without the store: the taps' sinks, `ingest`'s diagnostics, what history quotes, and
   span names.
3. Move no history line for an address whose credential is outside the part history compares, and no card's `behaviourHash`.
4. Keep the parameter's name and everything around it, so the diagram still says which call it was, and draw no two different
   calls as one because of it.
5. Never throw. The policy runs inside the application's own call.
6. Leave a record that holds no credential as it is, at a cost no suite notices.
7. Fail a test when somebody adds a member or a file that can hold a URL and does not say how it is cleaned.
8. Keep out of two files what nothing reads, whatever the policy.

---

## 5. The design

### 5.1 R1: keep less

- `InteractionShape.RawCalls` writes a query's names, sorted and without repeats, in `path` and in `path7` to `path10`. That is
  all `Template` takes from a query, so every rule reads the same line from it as before.
- `MessageTable.Split` drops everything up to the last `@` of the authority, so a card's `hosts` name hosts.
- `ingest`'s message about a predicate that threw names the service that was called, and not the address.

### 5.2 R2: the policy covers every place a record holds a URL

New public members on `CaptureRedaction`:

```csharp
/// The parameters of a URL's query that carry credentials (section 5.3).
public static readonly string[] DefaultSecretQueryParameters;

/// The names whose values are replaced. Starts as the default list; add to it, remove from it, or clear it.
public HashSet<string> QueryParameters { get; }

/// The address with its user info and those values replaced, or the same instance when it holds none.
public Uri RedactUri(Uri uri);
```

`Apply` then cleans, beside what it cleans today:

| Where | What is replaced |
|---|---|
| The call's address | user name and password, and a listed parameter's value in the query or after the `#` |
| Each phase variant's address and label | the same |
| Each internal mark's address and label, which no `Custom` hook can reach | the same |
| Any header's value | the same, inside a URL it holds. The rest of the value stays |
| `Error` | the same, inside a URL it quotes |
| A text label: a browser action's, or MassTransit's `ConsumeFault … → rabbitmq://host/queue` | the same |
| The note of a user action, or of a call that carries an `Error` | the same. Most trackers keep the failure's message there. Where it is the service's answer, a URL in it is cleaned too |

Rules that hold throughout, each with a test:

- **The path is left alone.** It is what history compares, so no parameter is looked for in it, not even in an escaped URL that is
  one of its segments. A user name and password are the exception (5.7).
- **In text, a parameter counts only after a `?` or `#`** and before the first character no URL holds. So a header's
  `/cb?code=1&key=…` is read, and SQL's `flags&key=1` is not. An apostrophe closes a quoted address, and is part of one where a
  parameter follows it (`?name=O'Brien&key=…`).
- **Parameters first, user names and passwords second.** A value can hold `://` and `@`. Taken the other way round in text, the
  second pattern swallows a parameter's name and leaves the end of its value.
- **A name is matched however it is spelt.** Case, `-` and `_` make no difference, and an escaped name is read. So `api_key`
  covers `apiKey`, `api-key` and `api%5Fkey`. Header names get the same matching (5.3).
- **A value that is not secret is read too.** It can hold a URL of its own, escaped (`?from=https%3A%2F%2F…%26sig%3D…`, or a
  clone URL with its token, `?repo=https%3A%2F%2Fuser%3Atoken%40host`), or a second query joined to the first (`?a=1?sig=…`). An
  escaped value ends at an escaped quote, so a GraphQL document that quotes a URL keeps the rest of itself.
- **An address with nothing to replace stays the same instance.** A changed one is built again so that its path reads as it did,
  including the form AWS's SDK gives an S3 key with a space in it.
- **Calls that differed only in what was replaced stay apart.** `ingest` draws a run of identical calls as one loop. Without this,
  three lookups by `?key=` would be drawn as one, with the first one's answer. A record whose address was changed carries a number
  made from the address as sent, in memory only. Where a tap had redacted them into its file already, their answers tell them apart.
- **A policy with its own list of headers still gets the default parameters**, since its author had no way to speak about URLs.
  `QueryParameters.Clear()` turns them off.

### 5.3 Which names

A name is on the default list for one of four reasons:

| Reason | Names |
|---|---|
| OpenTelemetry's conventions redact it by default (`model/url/registry.yaml` at `0fcbe98e4c9e`, last changed 2026-08-10) | `sig`, `signature`, `x-amz-signature`, `x-amz-credential`, `x-amz-security-token`, `awsaccesskeyid`, `x-goog-signature` |
| At least two of 671 surveyed API providers take a credential by it, and other uses do not outnumber those (P5) | `api_key`, `key`, `password`, `access_token`, `token`, `oauth_token`, `subscription-key`, `secret`, `auth_token`, `client_secret` |
| OAuth 2.0 or OpenID Connect defines it as a token or a client's proof | `refresh_token`, `id_token`, `client_assertion` |
| An API Kronikol has a tracker for says so | `upload_id`: Cloud Storage says a resumable upload's session URL "acts as an authentication token" |

The survey read 1,000 of the 2,529 definitions in the APIs.guru directory, at most ten for a provider, and counted providers.
Credential uses against other uses, spellings folded: `apikey` 48 to 5, `key` 25 to 18, `password` 16 to 2, `accesstoken` 12
to 0, `oauth_token` 4 to 2, `subscriptionkey` 3 to 1, `secret` 3 to 3, `authtoken` 2 to 0. The script goes by a parameter's
description, which misleads for four names, so those were read by hand. `token` counts 12 to 19, but only 2 of the 19 are paging
tokens; the rest are invitations, locks, uploads and private tokens. `client_secret` counts 2 to 3, and all 5 are secrets.
`session_id` counts 3 to 1 and `session` 2 to 1, and all 7 are ids of a session object, such as a chat (`p5-names/by-hand.txt`).

**Left off, each for a reason:**

- `code`, 4 to 15. Azure Functions' `?code=` is a key, but a postcode, a product code and OAuth's one-time code are not. The
  docs name it as the one an Azure Functions user adds.
- `user_key`, 4 to 3. One of the 3 is Atlassian's `userKey`, an ordinary id in a very common API.
- `client_id`, `app_id`, `session_id`, `state` and `hash`, which are ids.

**The header list** gets the same matching, which covers `apikey` and `api_key`, and five names by the same rule:
`ocp-apim-subscription-key` (6 providers), `x-api-token`, `x-rapidapi-key` and `token` (3 each), and `x-functions-key`, the header
form of Azure Functions' key. `user_key` (2) stays off, as it does for a query.

**Two names on the list cost a reader something.** `key` is also an ordinary lookup, as in `?key=setting`, and `upload_id` catches
S3's `uploadId`, an opaque id that is no use without a signature beside it. What is lost is the value, in the report and in
`diff --body`, which can then only pair such calls in the order they were made. Keeping the value takes one line in each place that
redacts: the preset, the tap, the command. A miss is a live key in a CI artifact. This is Q1.

### 5.4 What is written

- `[REDACTED]`, as for a header: `https://maps.example/v1/x?key=[REDACTED]&page=2`. It parses back as a URL (P3), and it draws
  and links on both engines (P6).
- A `Replacement` that would end the value or open an escape is escaped, so `a&b` becomes `a%26b`.
- A user name and password become `[REDACTED]@`. The user name goes too, as OpenTelemetry's conventions ask.
- A changed address is written as .NET escapes it, so a raw backslash in its query reads `%5C`.
- An address that will not parse after a replacement is stored as `about:blank`. None of 200,000 generated ones did this. Two read
  differently in their path afterwards, both with a malformed escape in it, such as `%%31` (P7).

### 5.5 Beside the store

- **ProxyTap** gets `SecretQueryParameters`, next to its `SecretDenylist` and with the default list, and runs the whole policy
  before its sink. It forwards the request as it came. `HeaderCapturePolicy.All`, documented as recording secrets, records
  these too.
- **The OTLP receiver** gets `OtlpTapOptions.Redaction`, a `CaptureRedaction` that is on by default (Q3). Null records what
  was exported.
- **TcpTap** needs nothing. It makes its own addresses, from a database's or a key's name. A Redis key that is itself a URL is its
  `KeyRedaction`'s to clean.
- **What history quotes of the ledger** goes through the run's policy, so an old line's credential is not copied into a new report.
  Where the new line and the old one then read alike, the verdict says that what differs is redacted.
- **A span's name** goes through the policy, in process and in `ingest`, and so does the lane made from it.
- **A torn line is named and not quoted** while a policy is on, in a capture or in a span file, as `export` already names it. A policy cannot clean a record that
  does not parse. With `--no-redact` it is quoted as today.

### 5.6 The command line

`ingest` and `export` take two flags, beside `--redact-header`:

- `--redact-query <name>` adds a name.
- `--keep-query <name>` takes a default name off, for a service whose `key` is an ordinary lookup (Q4).

`export` also prints its `--otlp` destination, into a build's log. It prints it without the credentials.

### 5.7 History

**An address moves no line, with two exceptions.** Every kept rule reads the path, and a query's names. The policy changes neither.
This was checked against the lines 5.35.2 itself writes for 13 addresses under rules 6 to 12 (fact 12), among them S3's, a signed
URL inside another address's path, and a Redis key that is a URL. It was checked end to end on both builds with P1's cases: the run
line, its bridges, every shape and the card's `behaviour` are equal (`p1-lands/compare.txt`). Dropping the parameter instead of its
value would move the line under all seven rules, which is why the name stays.

The exceptions are credentials that .NET itself reads as part of the path, so the line holds them. They go, and the line moves with
them, once, and the card's `behaviourHash` too:

- a password in an address .NET cannot split (2.2);
- on Linux, an ingested address that is only a path (`/orders?key=…`), which .NET reads there as a file with its query escaped into
  its name. A relative address's `#access_token=…` moves the same way, under rules 6 and 7 alone.

**A label moves its line, once.** A browser action's label is part of its history line as written. Where one held a listed
parameter's value, its scenario reads as `behaviour-changed` on the first run after the upgrade, and is quiet after it (P11, five
ingests across the change). A label whose credential differs on every run reads as changed every time today, and stops.

Both could be spared by running the policy over the ledger's old lines as they are read. That is not proposed (5.10 j). #246,
which is being built, takes user actions out of history altogether, under a rule 13.

**An old report still compares.** `kronikol query diff` between a 5.35.2 report and a redacted one says "no change", and
`diff --body` pairs each call on its shape and says that it did (P9).

### 5.8 What it does not cover

The docs say each of these:

- **Bodies.** They stay with `ContentPatterns`, which the preset documents as opt-in (Q6). The wiki gets two patterns, one for a
  signed URL in JSON and one for a form, which already work on 5.35.2 (`p13-bodies`):

  ```csharp
  .RedactContent(@"(?<=(?:[?&]|\\u0026)(?:sig|signature|x-amz-signature|x-goog-signature)=)[^&""\\\s]+")
  .RedactContent(@"(?<=(?:^|&)(?:client_secret|client_assertion|password|refresh_token)=)[^&]+")
  ```

- **What a test says of itself:** its name, its steps, an assertion's note or failure text, an attachment's link. None is a captured
  call, and most are in the runner's own output as well. An assertion that quotes a signed URL shows it.
- **A credential in the path**, such as a webhook's token, `;jsessionid=`, or a signed URL that is a segment of another. And a password
  that holds a `/`, `?` or `#`, in an address .NET cannot split.
- **A URL written another way:** escaped twice inside another's parameter, JSON's `\/` or `\u003d` in quoted text, a `;` between
  parameters, a name in brackets (`user[password]`), a query that is a value with no name.
- **Files already written.** Kept reports, old artifacts and ledger lines stay as they are, `kronikol merge` copies what an old
  shard holds, `kronikol query history` prints the ledger's own words, and a data branch keeps its history. The changelog says to
  replace a key that was in one.
- **A run with no policy.** In-process redaction is off by default, and R1 is all such a run gets (Q7).

A SQL statement is a body too. Its first line is in the fragment, so `COPY INTO … FROM 'https://…?sig=…'` keeps its signature there
unless a content pattern takes it.

### 5.9 What does not change

- **History's rules.** The version stays 12 and no mark is added.
- **The data file's format.** `uri`, `headers`, `method` and `error` keep their form. The schema's text for `uri` and `error`
  gains "after capture-time redaction", which the text for `headers` has.
- **The request on the wire.** Nothing here touches what is sent.
- **A suite whose URLs and headers hold none of the listed names, and no user name or password.** A record with nothing to replace is
  stored as it was, so its report is the same byte for byte. Its fragment loses the query values.
- **Kronikol4J.** It has no capture-time policy, no fragment and no service card. Each release gets a "Not mirrored" line in its
  `docs/REMAINING_PARITY.md`.

### 5.10 Designs not taken

a. **The issue's list alone, for `Uri`.** It closes one place of seven, and nothing that is written beside the records.

b. **A new history rule, or a mark for the old address**, as the issue expects. There is nothing to bridge, and a mark holding
   the old address would keep the credential.

c. **Dropping the parameter.** It moves every such call under all seven rules, and the report no longer says a key was sent.

d. **Dropping every query**, as .NET's own HTTP logging does, or **allowing a short list of names**, as Azure.Core does. Both
   suit a log. A test report exists to show what was sent, and most parameters are what the reader came for.

e. **Recognising a credential by its value** (`AIza…`, or by how random it looks). It misses every provider whose keys have no
   fixed shape, and catches ids.

f. **Matching part of a name** (anything with `token` or `key` in it). It takes `pageToken`, `nextToken` and `monkey` with it.

g. **Cleaning in each tracker.** There are over thirty, plus every capturer a consumer writes. The policy is the one place they
   all pass.

h. **Cleaning when the report is written.** The store, a capture file and an export would still hold it, and the docs promise
   that a redacted value never reaches the store.

i. **Putting the policy on `NdjsonInteractionWriter`**, so that any tap's file is covered. A tap's sink can be something else,
   such as a live exporter, and ProxyTap already sets the pattern of cleaning before the sink.

j. **Running the policy over the ledger's lines as they are read**, so that a label or a password in the path would not read as a
   change after the upgrade. It means recomputing each old run's fingerprint from its cleaned lines, in code #246 is about to
   change, to spare one verdict in two rare cases.

k. **Cleaning a step's or an assertion's text.** The policy has never read what a test says of itself, and an assertion's note is
   laid out in lines before it is stored, which can split a value.

---

## 6. Releases

Neither names its number here. Each takes the next free patch or minor when it is pushed, claimed first by a message to the
other sessions.

### 6.1 R1, a patch: keep less

**Why a patch.** It fixes what two files hold and adds nothing to call.

**Files:** `src/Kronikol/History/InteractionShape.cs`, `src/Kronikol/CallGraph/MessageTable.cs`,
`src/Kronikol/Ingestion/IngestPipeline.cs` (`:1294` only).

**Facts, red on 5.35.2 unless said:**

1. `UrlCredentialTests.A_fragments_raw_call_holds_a_querys_keys_and_no_values`, on `path` and on the marks' paths.
2. `UrlCredentialFilesTests.The_fragment_and_the_card_hold_none_even_with_redaction_off`: one run with a credential in every
   place, then a search of both files. An action's label is the exception (5.7).
3. `MessageTableTests.An_authority_is_read_without_its_user_info`, with an `@` inside the password and one in the path (that
   row is a guard).
4. `RedactQueryFlagTests.A_diagnostic_about_a_record_names_its_service_and_not_its_address`.
5. The half of R2's fact 12 that needs no policy: 13 addresses, as sent, have the lines 5.35.2 wrote for them. A guard, and the one
   that matters here. The parity facts of `HistoryRawCallsTests` compare a run with its own fragment, and both sides now lose the
   values, so they could not see a line move.

**One pin moves:** `HistoryRawCallsTests.A_fragment_carries_the_runs_untemplated_calls` asserts `/menu/key-tenant7x?b=1&a=2`, and
becomes `?a&b`. #246 touches the same fact (section 8).

**Checked alone:** 5.35.2 with only these three edits passes R1's facts and the 1,341 history, call graph and ingest tests
(`mutations/r1-alone.txt`).

**Mutations:** M44 to M49 of `mutations/core.txt`.

**Docs:**

- `Cross-Run-History.md:1020-1025` says the fragment holds the "query string as the request had them". It holds the names.
- `Capture-Time-Redaction.md`, whose section on the ledger does not mention the fragment: paths with their ids, a query's names, and
  a statement's first line, up to 2,000 characters.
- `CHANGELOG.md`, with a line that fragments written before keep their values; Kronikol4J, not mirrored.

### 6.2 R2, a minor: the policy covers every place a record holds a URL

**Why a minor.** New public members, a new option on each tap and two command-line flags. The preset, `ingest`, `export` and both
taps also replace more than they did. By the letter of `CLAUDE.md`, "changing a default so that existing code behaves differently"
is a major. This plan reads it by the other clause, "a bug fix that necessarily changes observable behaviour is still a patch", as
4.20.5 did when it added `Error` to the same policy. Q3 and Q5 put that reading to the owner.

**Files:** `src/Kronikol/Tracking/CaptureRedaction.cs` and `RequestResponseLog.cs`; `src/Kronikol/Ingestion/IngestPipeline.cs`
(`:829`, and the spans it is given); `src/Kronikol/History/HistoryRunContext.cs`; `src/Kronikol/InternalFlow/FlowSpan.cs`;
`src/Kronikol/PlantUml/SequenceCollapser.cs`; `src/Kronikol/Ingestion/MalformedLine.cs`; `src/Kronikol/Reports/ReportGenerator.cs` (the schema's text, `:8256` and `:8284`);
`ProxyTap.cs`, `ProxyTapOptions.cs` and `ProxyTapServiceCollectionExtensions.cs`; `OtlpTap.cs`, `OtlpTapOptions.cs` and
`OtlpTapServiceCollectionExtensions.cs`; `src/Kronikol.Tool/IngestCommand.cs`, `ExportCommand.cs` and a new `RedactionArgs.cs`.

**Facts, red on 5.35.2 unless said** (`mutations/red-on-5.35.2.txt`). Those that call a new member fail to compile first.

`UrlCredentialTests`:

1. `The_preset_replaces_a_credential_in_a_calls_address`, 17 forms of address.
2. `An_address_with_nothing_to_replace_is_the_same_instance`, among them two with a listed name in the path. A guard.
3. `A_header_that_holds_a_url_keeps_its_url_and_loses_the_credential`, with `DropHeaders` on.
4. `A_header_that_carries_a_key_is_matched_however_it_is_spelt`.
5. `An_actions_label_and_note_lose_the_credential_of_the_url_they_quote`, and its history line with them.
6. `The_note_of_a_failed_call_loses_the_credential_its_error_does`, and a phase variant's.
7. `An_error_that_quotes_an_address_loses_its_credential_and_nothing_else`: in quotes, in markup, in JSON, a relative address, and
   SQL and prose that only look like a query.
8. `A_signed_address_a_redirect_leads_to_is_stored_without_its_signature`.
9. `A_spans_name_that_quotes_a_url_loses_its_credential`.
10. `A_body_is_left_to_the_content_patterns`. A guard.
11. **`Every_member_that_can_hold_a_url_is_redacted_or_said_to_hold_none`.** It fills every member of a record, a variant and a
    mark by reflection and looks for what is left. A new member fails it until somebody cleans it or names it as holding none, as
    `RequestResponseLogRoundTripTests` does for the capture format.
12. **`A_redacted_address_has_the_history_line_it_had`**: 13 addresses against the lines 5.35.2 wrote for them, under every kept rule
    (`p15-frozen`).
13. `A_password_that_is_part_of_the_path_goes`.
14. `Calls_that_differed_only_in_what_was_replaced_are_drawn_apart`, after a second policy and after a tap as well.
15. `A_replacement_that_would_end_the_value_is_escaped`, and one set to null does not throw.
16. `A_policy_of_its_own_headers_still_covers_addresses_until_its_names_are_cleared`.
17. `An_address_made_without_canonicalization_keeps_its_path`, and `An_address_that_is_only_a_path_loses_its_credential_on_every_system`.
18. `No_generated_address_keeps_a_credential`: 20,000 addresses made from the pieces that end, open or hide a parameter.

`UrlCredentialFilesTests`:

19. **`No_file_of_a_run_holds_a_credential_a_url_carried`**, in each data format. A run holds a different credential in every
    place, and every file it writes is unpacked and searched. A new file is searched the day it is added.
20. `The_search_finds_each_of_them_with_redaction_off`. The control, green on both: it is what makes 19 mean something. In the
    prototype it showed that the search could not see one place.
21. `What_a_run_quotes_of_an_old_ledger_holds_no_credential`.
22. `An_ingested_spans_name_loses_its_credential`, with a control.

`RedactQueryFlagTests`:

23. `An_export_sends_the_address_the_flags_leave` and `An_ingest_stores_the_address_the_flags_leave`: no flag, each new flag, and
    `--no-redact`, whose row is a guard.
24. `A_flag_without_its_name_is_refused`.
25. `A_torn_line_is_named_and_not_quoted`, torn inside the password as well, and quoted with `--no-redact`.
26. `An_export_names_its_destination_without_its_password`.

The taps:

27. `ProxyTapUrlCredentialTests`: the credential is forwarded and not recorded; the tap's own list decides; `All` records it.
28. `OtlpTapUrlCredentialTests`: replaced before the sink, in a failed span's message too; `Redaction = null` records what was
    exported.
29. The two facts that check every option is copied on registration cover the new ones. The OTLP one needs a test value for the
    new type, and says so until it has one.

Playwright, in `ArrowLinkOpensPopupTests`:

30. `An_arrow_with_a_redacted_address_reads_whole_and_opens_its_popup`. A guard, because `[` and `]` are also how PlantUML
    writes a link. Not in the prototype; P6 drew the same labels in the bundled Chromium. The suite's rules apply:
    `PollingInterval = 200`, `.First` on shared selectors, a dispatched event for the arrow, no network mock.

**Mutations:** the other 52 of `mutations/core.txt`, and the 10 of `mutations/taps.txt`.

**Docs:**

- `Capture-Time-Redaction.md`: what the preset replaces (`:33`), `QueryParameters`, what it does not cover (5.8), the taps (`:62`),
  and a check that reads every file, since the one at "Verifying" reads the data file only.
- `Filtering-and-Redacting-Diagram-Content.md`: the two patterns of 5.8.
- `Integration-ProxyTap-Extension.md:147` and the options table of `Integration-Otlp-Extension.md`: the two options.
- `Exporting-to-OpenTelemetry.md:155`, `:165` and `:173`: what each tap redacts, the two flags, and that an address is all an export
  has to protect.
- `Ingesting-External-Captures.md:271` and its section on torn lines: the two flags, and a line that is named and not quoted.
- The packages' XML docs; `CHANGELOG.md`; Kronikol4J, not mirrored. `README.md` names no list, so nothing changes there.

**What the changelog has to say, beside the fix:**

- A test that reads a credential back from `RequestResponseLogger.RequestAndResponseLogs` now reads `[REDACTED]`, and a `Custom`
  hook sees the cleaned address.
- `key` and `upload_id`, what each hides, and how to keep one: `QueryParameters.Remove`, the tap's list, `--keep-query`.
- A scenario whose browser action quoted a credential, or whose address held a password in its path, reads as changed once.
- Files written before are not cleaned. Replace any key that was in one.

---

## 7. Finding by finding

| # | Finding | Evidence | Fixed by | Facts |
|---|---|---|---|---|
| F1 | A credential in a query is stored | P1 | R2 | 1, 19 |
| F2 | A user name and password in a URL are stored | P1, row 4 | R2 | 1, 19 |
| F3 | So is a token after the `#`, one escaped inside another's parameter, and one behind a second `?` | Fact 1, red on 5.35.2 | R2 | 1, 18 |
| F4 | The phase variants' addresses | Fact 19, red on 5.35.2 | R2 | 11, 19 |
| F5 | The internal marks' addresses, which reach the fragment and which no hook sees | P1, row 13; P2 | R2, and R1 for the fragment | 11; R1's 1 |
| F6 | A URL in a header | P1, rows 6 and 8 | R2 | 3, 19 |
| F7 | A URL in an error, and in the note that repeats it | P1, row 7; P16 | R2 | 6, 7, 19 |
| F8 | A URL in a browser action's label, which also reaches the ledger, and in its note | P11 | R2 | 5, 19 |
| F9 | A password in an address .NET cannot split, which also reaches the ledger | P16 | R2 | 13 |
| F10 | A redirect's signed target | P8 | R2 | 8 |
| F11 | The fragment holds query values with redaction off | P1, P2 | R1 | R1's 1 and 2 |
| F12 | The service card's `hosts` holds a user name and password | P1, row 4 | R1 | R1's 2 and 3 |
| F13 | ProxyTap writes the address as sent | P4 | R2 | 27 |
| F14 | The OTLP receiver redacts nothing, and the docs say it does | P10 | R2 | 28 |
| F15 | `ingest` and `export` redact by default and let it through | Fact 23, red on 5.35.2 with no flag | R2 | 23 |
| F16 | A torn line's excerpt | P12 | R2 | 25 |
| F17 | A diagnostic about a predicate that threw prints the address | R1's fact 4, red on 5.35.2 | R1 | R1's 4 |
| F18 | A span named by the URL it calls | P16 | R2 | 9, 22 |
| F19 | A new run copies an old line's credential out of the ledger | Fact 21 | R2 | 21 |
| F20 | `export` prints its destination, password included | Fact 26, red on 5.35.2 | R2 | 26 |
| F21 | A header key spelt another way, and five header names, are not matched | P5 | R2 | 4 |
| F22 | The wiki's check reads one file of several | P9 | R2's docs | |

**Found and left:** a browser action's label is raw text in history, so one that quotes an id reads as changed on every run (P11,
end). #246's session has it for its rule 13. MongoDB's label at `Raw` holds the filter, a known leftover in `ROADMAP.md`'s
Appendix C. R2 cleans a URL in one, and leaves the rest.

---

## 8. Related issues and plans

- **#125, `EMULATOR_URL_SHAPES_PLAN.md`** (F17 and its Q4): where this issue came from, and the marks that keep an old URL.
- **#246, history's size**, green-lit on 2026-12-27 and being built: its first release stops writing raw calls in most runs, and a
  later one takes user actions out of history under a rule 13. The two plans can land in either order, and whichever is second
  rebases `InteractionShape.RawCalls`, `HistoryRunContext.cs` and the pin in 6.1. Once raw calls are rare, R1's first edit matters
  less, and its other two as much.
- **#230, run identity**, green-lit the same day and being built: it changes `HistoryRunContext.cs` and `ReportGenerator.cs`, which R2
  touches lightly.
- **`CALL_OPERATION_AND_ORIGIN_PLAN.md`** (#192): why the fragment holds calls before any rule.
- **`MONGODB_DETAILED_PAYLOADS_PLAN.md`** (#168): the audit that added `Error` to the policy, one member at a time.
- **`FLEET_EVIDENCE_PLAN.md`** 2.8: in-process redaction is off by default.
- **`V6_PLAN.md`**: where a changed default belongs (Q7).

---

## 9. Questions for the owner

1. **Which names are redacted by default?**
   - a. The 21 of section 5.3.
   - b. OpenTelemetry's seven, with `api_key`, `access_token` and `key`. This covers what the issue names.
   - c. As (a) without `key` and `upload_id`, the two that hide something ordinary.

   **Recommended: a.** Where `key` is a lookup, its value is gone from the report until someone keeps the name, and `diff --body` can
   no longer tell two lookups apart. Leaving it off stores Google's API keys, which is where the issue starts.

2. **One release or two?** **Recommended: two.** R1 needs no decision from a user and helps those who never turned redaction on.

3. **Does the OTLP receiver redact by default?** It redacts nothing today, so by the letter of the versioning rule this is a changed
   default, and a major. **Recommended: yes, in R2.** The wiki and the package both say it already does, which makes it a bug. An
   exporter that follows OpenTelemetry's conventions has already removed the user name, the password and seven of the 21 names.

4. **`--keep-query`?** `ingest` and `export` redact without being asked, so someone whose `key` is a lookup needs a way back that is
   not `--no-redact`. **Recommended: yes.**

5. **The header list in the same release?** Matching header names as parameter names are, and five more names. This widens a default
   too. **Recommended: yes.** Otherwise `?apikey=` is covered and an `apikey:` header is not.

6. **Bodies?** A signed URL in a JSON body, or a form's `client_secret`, could be covered by the same names. **Recommended: not
   here.** The preset documents that it leaves content alone, and a wrong match there changes what an assertion on the report reads.
   The docs get the two patterns of 5.8.

7. **Redaction on by default in process?** A changed default is a major. **Recommended: add it to `V6_PLAN.md`'s list, as its own
   decision.**

8. **Closing #221.** **Recommended: after R2**, with a comment that names both releases and says that history needed no bridge, and
   which two cases read as changed once. If R2 is declined, it stays open.

---

## 10. Assumption ledger

| # | Assumption | Basis | If wrong |
|---|---|---|---|
| A1 | No history rule reads a query's values | READ (`InteractionShape.cs:131-168`); RUN: P2, P1 end to end, and fact 12 against 5.35.2's own lines | R1 would move lines, and fact 12 would fail |
| A2 | Nothing else reads the fragment's raw paths | READ: every use of `HistoryRawCall` goes through `Template` | A reader would lose the values. None was found |
| A3 | A later rule will not want them | DESIGN: "which parameters were sent is behaviour, what they held is data" | That rule could not read fragments written after R1 |
| A4 | `[REDACTED]` is safe in a URL and in a diagram | RUN: P3, P6 | The escape in 5.4 covers any replacement that is not |
| A5 | The names mean in tests what they mean in public APIs | RUN: P5 surveyed definitions, not test suites | `key` hides more ordinary values, or fewer, than the 18 in 43 the survey found |
| A6 | The cost is not noticed | RUN: P7, both builds in Release on a machine at full load: about 2 µs more for a record with an ordinary query, and 4 to 7 for a signed URL | 10,000 records add under 0.1 s. A hand-written scanner was several times faster and missed two of the forms |
| A7 | It behaves the same on Linux | Not run: every probe and test here ran on Windows. READ: there an address that is only a path parses as a file, so the policy reads it as it was written, and its line moves once (5.7) | CI's Linux lanes run the facts before either release goes out |
| A8 | The port has nothing to mirror | READ: no policy, fragment or card in `origin/main` at `4ce0c0c`; four trackers' Javadoc says a caller may pass "a redacted form" | A line in its ledger |

---

## 11. Log

- 2026-12-27, at the owner's request to "critically analyse" the issue "and if it has any validity to it, create a detailed well
  researched plan to fix the underlying problem (which may be different from the proposed solution)":
  - Worked in a worktree of its own (`plan/221-url-credentials`, from `16559d9f`), beside other sessions. Nothing was pushed, and
    no issue was commented on.
  - P1 to P7 tested each claim of the issue, on the published packages where they could. P8 to P12 looked for ways the issue does
    not name. One, the browser action's label, corrected this plan's own claim that the ledger never holds a credential from a URL.
  - The first prototype was corrected by its own checks. Generated addresses showed that the order of the two replacements matters,
    and that a password's pattern could swallow a parameter's name. A control showed that the search could not see one place. A
    mutation showed that no fact held the order.
  - **An independent review** then read the plan against 5.35.2 and ran inputs of its own through both builds. It disproved the
    central claim as it stood, that no address moves a line: the policy looked for names in the path, and it undid the escapes in an
    S3 key. It also found the note that repeats an error, the ledger's old lines copied into new reports, the span names, the
    addresses .NET cannot split, a clone URL's token, a torn line cut before it was cleaned, and three lookups drawn as one call.
    And it found that the plan's history facts compared the new code with itself. Each was reproduced, by a probe or by a fact that
    fails without its fix. A second pass over the corrected version found a regression it had brought, a credential after an
    apostrophe in quoted text, and smaller faults. Each has a fact now, or a line in 5.7 or 5.8. A last run of the generated
    addresses caught one of those fixes ending a value too early.
  - **What the finished prototype passes.** Its own facts and the classes beside them, 241 tests, where 5.35.2's code fails 78 of the 222
    that compile there. All 68 mutations are caught. The eight extension suites nearest the change pass, 3,380 tests. The core suite
    ran 12,850 tests with one failure, `HistoryActionRecordTests.Writers_racing_on_an_existing_branch_all_land_once`: a shell job of
    the history action passed the test's limit of five minutes. Alone, it timed out again, and it fails on 5.35.2's code too on the
    same evening, with the machine at full load from several sessions. It had passed in the first version's full run. The end-to-end
    suite was not run.
  - The prototype was then taken out of `src/` and `tests/`. `prototype.patch` applies to `16559d9f` and restores it.

---

## 12. Execution

Green-lit on 2027-01-02: "find one of the Kronikol bugs … that we have a plan for that's not been implemented … and then implement the plan in full,
going with your recommendations". So Q1 to Q8 are as recommended in section 9. `main` was at `f1a38a31` (5.45.4), 58 commits past the plan's.

### 12.1 What had moved since 5.35.2

Every probe that says what the released version does was run again on the published 5.45.4.

| The plan says | At 5.45.4 |
|---|---|
| 17 of 26 cases leave the credential in a file (section 0) | 16, and 17 where the suite has `HistoryShapeTemplates` (`p1-lands/at-5.45.4`) |
| Every run's fragment holds the value in its `path` (sections 0, 1, 3.3) | Since 5.36.4 (#246 R1) a fragment carries the calls before any rule only in a suite with templates of its own, in a run that read no ledger. There it held 14 of the 27 |
| A browser action's label reaches `history.jsonl` (2.2, F8) | Since 5.45.1 (#246 R4, rule 13) a user action is no call to history, so no line written since holds one. The label is still in the report, the component diagram and the service card |
| A label moves its history line once (5.7) | For a user action, no longer. It holds for a label a tracker writes, such as MassTransit's `ConsumeFault … → rabbitmq://…` |
| An address .NET cannot split puts its password in the ledger (2.2, F9) | The same, under rule 13 too: seven files |
| A torn line is quoted (2.2, F16), and a diagnostic prints the address (F17) | The same. The second had moved to the one reader of a stored address (#233), which shows it in full |
| Rules 6 to 12 (fact 12) | 6 to 13. The thirteen lines frozen from 5.35.2 are 5.45.4's own, under 13 as well |
| Nothing else reads the fragment's raw paths (A2) | READ again: every use goes through `Template` |

### 12.2 R1, 5.45.5

Built as section 6.1 says, with five differences:

- The three paths older rules read are made by one method, `PathThen`, from `CallOperation.PathOf`, where `Untemplated` read the whole call again for each.
- A mark that differs from its call in a query's values alone is now no mark, so a run writes no bridge for it.
- The diagnostic says "a call" where the record names no service.
- A second pin moved. Since 5.35.4 (#233) `IngestAttributionTests.A_predicate_that_throws_keeps_the_record_and_says_so` held the diagnostic to the address with its end
  space shown. No address is printed now, so none is printed wrongly; the fact holds the whole line.
- The card's published schema said its hosts are the authorities "as written", and so did a comment. Both say what is left out.

**Facts:** those of section 6.1, and four more: a mark whose query differs in its values alone, a GraphQL operation that a GET's query names, a mark whose entity
stands where a host would, and the two last rows of the host theory. The second fact of 6.1 would have passed on any code, as a fragment no longer carries the
calls by default, so its run has templates, and it says first that the fragment carries them.
Red on 5.45.4's code: 10 cases. **Mutations:** 11, each caught (`mutations/r1-5.45.5.txt`); two were not at first, and have a fact each.
**End to end:** `p1-lands/at-5.45.4/compare.txt`: the run line, its bridges, every shape and the card's `behaviour` are what the published 5.45.4 writes for
the same 27 calls, with redaction on and off.

**5.46.1, the same day**, mended what this release broke. `MessageTable.Split`, where the user info was taken off, also names the destination of a message whose address has it in the host's place, so the topic of
`queue://invoices@eu-west` lost its name and the card's `behaviourHash` moved, which requirement 3 of section 4 rules out. None of the 27 calls of P1 is a message, and no fact asked. An independent
review did. The user info is taken off in `MessageTable.Authority` now, which a card's hosts alone are made from.
