# A comparison reads what a value says, whatever it is written in (#168)

**Date:** 2026-12-27 · **Repo version:** 5.35.2 (`main` at `895980fe`; line numbers are for that commit) · **Status:**
**Green-lit in full 2026-12-28** ("Go with your recommendations and implement the plan in full"), every question of §9 at its
recommendation. **Complete: R1 is 5.39.1, R2 is 5.40.0, and #168 is closed.** Written at the owner's ask of 2026-12-27 to analyse #168 critically and, if it still holds, plan a fix for the
underlying problem. §12 says what the implementation does otherwise than the prototype this plan was tested on, and why.

Evidence labels: **RUN** (measured on 2026-12-27 with the published 5.35.2 packages and tool, scripts and output in
[`TYPED_VALUES_PLAN.harness/`](TYPED_VALUES_PLAN.harness/README.md)), **READ** (in the source, tests, wiki or an earlier
plan at that commit), **SPEC** (the format's own documentation, §2.4), **INFERRED** (reasoned, not checked).

## 0. Summary

**The issue as filed is fixed, and its title is no longer true.** On 5.35.2, with MongoDB.Driver 2.30.0 and 3.12.0 against
a real `mongo:7.0`, every row of its table has a payload on both sides, as JSON, the same bytes on both drivers (RUN, §1).

**It is still open for what its thread calls Q8, "a separate feature": reading `{ "$numberDecimal" : … }` as a number in
`--where`. That understates it.** The query tool does not only lack an answer there. It gives a wrong one, mostly without
saying so:

- On BreakfastProvider's CI report of the same morning, "which MongoDB calls returned something created after 2099?"
  (`--where '$[*].CreatedAt > 2099-01-01'`) answers **5, every call whose reply holds that date**. "Before 2099?"
  answers **0**. Neither prints a caveat (RUN).
- Of 66 clauses over the ways real services write a number, a date, an id or a flag, **46 are answered wrongly and 39 of
  those say nothing** (RUN, §2.2).

**The underlying problem.** `kronikol query` knows JSON's own types and one fallback, comparing text. The bodies it reads
are written in the types of the systems Kronikol watched. When a value is not a JSON number, the tool compares its text,
and for an object the text of the whole object, `{` included. MongoDB's wrapper is one case of that. An amount written as
a string, a date written with an offset and a 19-digit id go wrong in the same function.

So **Q8 as written, reading the wrappers "as numbers and dates", would put right 23 of the 46**, and 33 if it took the wrapped ids, strings
and flags too. It names two formats; the fault is in how a comparison reads any value.

**The plan** is two releases:

- **R1, a patch: a value is read as what it says, and the literal decides how.** A bare number compares numbers, a bare
  date compares moments, anything else compares text. One reader serves `--where`, `values --stats` and `--keys`. A value
  the tool cannot compare is counted and said, for every operator, with the path to use instead.
- **R2, a minor: `$..CurrentAmount` finds a field at any depth.** Since #168's own fix, one MongoDB field sits at a different path
  in each command. In the real report 12 of 25 MongoDB fields are at more than one path, and `RecipeName` is at four.

The prototype answers 66 of 66, and its facts are written (`prototype/`).

**Where this departs from what #168's thread and the last plan recommended** (each is a question in §9): strings that write
numbers are read too, and the clause says so (Q1); dates compare as moments, not as text (Q2); R1 is a patch, not a minor
(Q3); and `..` goes into the existing path engine, not into a `select` verb over a library (Q4).

## 1. What is left of the issue

| The issue says | On 5.35.2 | |
|---|---|---|
| `Insert (×3) → Funding`: request none, response `n=3` | Request `{ "documents" : [ … ] }`, response `{ "n" : 3 }` | Fixed, RUN |
| `Update → Funding`: request none, not even the filter | `{ "updates" : [{ "q" : { "_id" : 1 }, "u" : { "$set" : … } }] }`, response `{ "n" : 1, "nModified" : 0 }` | Fixed, RUN |
| `FindAndModify ↔ LeadDetails`: none, none | `query` and `update`; `lastErrorObject` and `value` | Fixed, RUN |
| `Find ← LoanDetails`: the filter, up to 10 documents | The command, and the batch as a JSON array | Holds, RUN |
| Bodies are in shell syntax on driver 2.x | Relaxed extended JSON, the same bytes on 2.30.0 and 3.12.0 | Fixed, RUN |
| The YAML view and `values`/`--where` can't read them | They parse. `--where` and `--stats` cannot use the numbers, dates and ids in them | **Half fixed** |
| `values … --path '$..CurrentAmount'` | Refused with a pointer to `$[*].CurrentAmount`, which misses an insert's, an update's and a request's | **Half fixed** |
| Suggestion: move the counts out of the body | Not done, by the owner's decision (Q4 of the last plan) | Settled |

The issue's thread also leaves Kronikol4J's golden to that repository. That is not part of this plan.

**Verdict: valid, for a different reason than its title.** Its last two rows are the part a reader meets every day.

## 2. The underlying problem

### 2.1 The code (READ)

- `WhereClause.Compare` ([WhereClause.cs:137](../src/Kronikol/Query/WhereClause.cs#L137)) takes a string's text, or else
  `GetRawText()`, objects included. It compares numbers only when `PathValue.TryNumber` holds, which is only for a JSON
  number ([PathEngine.cs:457](../src/Kronikol/Query/PathEngine.cs#L457)). Everything else is `string.Compare`.
- 4.20.1 put one guard there (#168 F7): `<`, `>`, `<=` and `>=` against a bare number refuse a value that is not one, and
  count it. The guard does not cover `=` or `!=`, a date, or any other literal.
- Numbers are compared as `double` (:145-157).
- `values` files each value under its first 60 characters
  ([QueryCommand.Values.cs:152](../src/Kronikol/Query/QueryCommand.Values.cs#L152), `Row()`), and prints statistics through a
  `double` rounded to four decimals (:195).

### 2.2 Measured: 66 clauses (RUN, `matrix/`)

| Values | Clauses | Wrong on 5.35.2 | Of those, silent | Prototype |
|---|---|---|---|---|
| In a wrapper (`$numberDecimal`, `$numberLong`, `$date`, `$oid`, `$uuid`; DynamoDB's `N`, `S`, `BOOL`, `NULL`) | 39 | 33 | 28 | 0 |
| A string that writes a number or a date | 7 | 7 | 5 | 0 |
| A number past what a `double` holds | 4 | 3 | 3 | 0 |
| An object or array against a scalar | 3 | 3 | 3 | 0 |
| What works today and must keep working | 13 | 0 | | 0 |
| **All** | **66** | **46** | **39** | **0** |

By operator, all 17 wrong `=` and all 12 wrong `!=` are silent: `=` is never true for a wrapped value, and `!=` always is.

### 2.3 In a real report (RUN, `real-reports/`)

BreakfastProvider's CI run 405 of 2026-12-27, the `nunit` lane in Docker and in memory:

- **Every date in a MongoDB body is a wrapper**, 15 of 15 in one lane and 13 of 13 in the other.
- **Numbers written as strings** come from BigQuery (`"v":"0.5"`), from the in-memory SQL database (`"Quantity":"50.5"`,
  where the Docker lane's SQL Server gives the number `50.5`) and from gRPC. One path is a number in one lane and a string
  in the other.
- **One moment is written in several ways**: 66 of 515 moments (13%) have more than one text, such as
  `2026-12-27T09:41:41.4215013` and `…4215013Z`. Of all pairs of different moments, 0.6% in one lane and 6.6% in the other sort
  one way as text and the other way as time. So unwrapping `$date` and still comparing text would not be enough.
- **One field sits at several paths**: 48% of MongoDB's fields, 36% of Cosmos DB's.

### 2.4 It is not MongoDB's habit (SPEC)

| Format | What its documentation says |
|---|---|
| [MongoDB Extended JSON v2](https://github.com/mongodb/specifications/blob/master/source/extended-json/extended-json.md) | A decimal is `{"$numberDecimal": "<string>"}` in both forms. A type wrapper "must contain exactly the keys of the type wrapper", and an unknown `$` key is left as it is |
| [DynamoDB](https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_AttributeValue.html) | "Numbers are sent across the network to DynamoDB as strings, to maximize compatibility across languages and libraries" |
| [Protocol Buffers JSON](https://protobuf.dev/programming-guides/json/), so gRPC | `int64`, `fixed64` and `uint64`: "JSON value will be a decimal string" |
| [Spanner](https://docs.cloud.google.com/spanner/docs/reference/rest/v1/Type) | `INT64` and `NUMERIC` are "encoded as `string`" |
| [Firestore](https://docs.cloud.google.com/firestore/docs/reference/rest/v1/Value) | `integerValue` is a string |

JSON's number is a poor carrier for money and for 64-bit ids, so the formats that care write text. Those are the values a
debugging question is most often about.

## 3. Findings

Each is RUN on 5.35.2 unless marked.

- **F1. `=` and `!=` on a wrapped value are wrong and silent.** `$.v = 1000.50` is false and `!= 1000.50` is true for
  `{ "$numberDecimal" : "1000.50" }`. The same holds for an ObjectId, a GUID and a DynamoDB string.
- **F2. A date in a wrapper is after every date.** The text starts with `{`, which sorts after every digit.
- **F3. The tool hands out a path it cannot use.** `--keys` and `grep --number` both print
  `$[0].CurrentAmount.$numberDecimal`. `values --stats` on that path answers `count 0 · non-numeric 4`, because what is there is a string.
- **F4. Dates in strings compare as text.** `"…09:41:43.138Z" > …09:41:43Z` is false, and one moment written with `Z` and with
  `+02:00` is two values.
- **F5. Ids past 2^53 match other ids.** `$.id = 1234567890123456780` finds a call whose id is `1234567890123456789`. `diff`
  was given exact comparison in 4.20.5; `--where` was not.
- **F6. `--stats` prints numbers no body holds.** Rates of 0.00001234 and 0.00005678 read `min 0 · mean 0`. Two different
  19-digit ids read `distinct 1 · min 1234567890123460000`.
- **F7. `values` counts two values alike in their first 60 characters as one.** Two duplicate-key messages that name different
  keys come out as one row, `×2`.
- **F8. An object or array passes any ordering that is not against a number.** `$.items > abc` is true for every array.
- **F9. `--keys` hides a wrapped value at its depth limit.** An inserted document's `CreatedAt` reads `object (1 keys)`.
- **F10. "Which finds had no filter?" cannot be asked as people type it.** `req:$.filter = {}` is false for `{ "filter" : { } }`,
  because Kronikol's writer puts a space in an empty document. `= { }` works.
- **F11. An unknown wrapper is silent as well.** Firestore's `{"integerValue":"5"}` behaves as F1. No list of wrappers is
  ever complete, so the tool has to say when it met an object it could not compare.

## 4. The design

### 4.1 R1: what a value says

A new internal type, `ScalarValue`, reads one JSON value as one scalar: a kind, its own text, and the type a wrapper named.

- **MongoDB's wrappers**, in any body: `$numberDecimal`, `$numberDouble`, `$numberLong`, `$numberInt`, `$date` (an ISO string,
  milliseconds in a `$numberLong`, or the older plain number), `$oid`, `$uuid`, `$symbol`. The object must have exactly that one
  key, over a value of the right kind. That is the specification's own rule, and it keeps `{ "$gt" : … }`, `{ "$set" : … }` and
  `{ "$ref" : … }` ordinary objects.
- **DynamoDB's `N`, `S`, `B`, `BOOL` and `NULL`**, only in a call whose `DependencyCategory` is DynamoDB. Those are ordinary
  names: `{"N":"1000"}` in a Cosmos DB body is an object with a member `N`.

Nothing recorded changes. `--path`, `--body` and the rows of `values` print a value as it was written, type included: that a
decimal was stored as a string is often the bug being looked for.

### 4.2 R1: the literal decides

| The literal | is compared with | Any other scalar |
|---|---|---|
| a bare number | numbers, by their digits: a JSON number, a wrapper's, or a string that writes one | `=` and `!=` by text; an ordering fails and is counted |
| a bare date or date and time | moments: a `$date`, or an ISO 8601 string | the same |
| `null` | the scalar's text; an object is `!= null`, with nothing said | |
| `{…}` or `[…]` | JSON, compared as JSON, so spacing does not matter (F10) | |
| quoted, `true`, `false`, or anything else | the scalar's text, ignoring case, as today | |

- **A string writes a number** when it is digits with no leading zero, an optional minus and an optional fraction. So
  `"1000.50"` does, and a phone number (`"07700900000"`, in the real report), a hash (`"1234e567"`) and `"1,000"` do not.
- **Numbers compare by their digits**, at any size (F5). A `decimal` would round past 28 digits.
- **Moments** keep every fraction digit (the report holds some with nine). A time with no zone is read as UTC. In the
  real report that makes the zoneless times equal their `Z` twins, though its CI machine runs in UTC, so it proves nothing for a
  suite that writes local times (Q2).
- `~` and `!~` look in the scalar's text. Today they look in a wrapper's raw text, so `~ oid` matches every ObjectId.

### 4.3 R1: what is said

The rule 4.20.1 set for one case becomes the rule for all: **a comparison that could not be made is never silent.**

- An object or array that is no wrapper fails every comparison with a scalar and passes `!=`, and is counted, with the first
  one's own way in: `1 value was not a number for --where "$.v > 500", and failed it ($.v is an object: name a member, such as
  $.v.integerValue)`. For an array it names `$.v[*]`. This is what covers the wrappers nobody listed (F11).
- `$.error != null` and `$.items != []` are questions an object can answer. They stay as they are, with nothing said.
- **When a string was read as a number and its text would have answered otherwise, the clause says so**: `1 string was read as the
  number it writes for --where "$.dataVersion = 1.1"; quote the literal to compare text`. An amount `"1000.50"` and a
  version `"1.10"` are written alike, and only the reader knows which it is.

### 4.4 R1: the other readers

- `values --stats` counts the numbers `--where` reads and adds a line when some were text. Minimum, median and maximum are printed
  with every significant digit the body has. The sum is exact while a `decimal` holds it, and a mean under 1 keeps four significant digits (F6).
- `values` groups by the whole value and cuts only what it prints (F7).
- `--keys` shows a wrapper as one line, `$.documents[0].CreatedAt  date = 2026-12-27T09:41:43.138Z`, not as a level (F9).
- `query.py`, the skill's fallback, does the same in `--keys`. It has no `--where` and no `--stats`.

### 4.5 R2: `..`

`$..name`, `$..['a.b']`, `$..[0]` and `$..[*]`, with [RFC 9535](https://www.rfc-editor.org/rfc/rfc9535.html#section-2.5.2)'s meaning
and order: the element and everything under it, each before what it holds. It works wherever a path does: `--path`, `values`,
`--where`.

- Every row carries the concrete path, so it can be typed back.
- `$..a..b` reaches one `b` through each `a` above it. The RFC keeps duplicates; a count must not, so each is given once.
- `$..`, `$...x` and `$..length()` are refused. A name that is nowhere in the body names the nearest one that is.
- The suggestion 4.20.1 made in place of `..` goes, with `WithoutRecursiveDescent`.

### 4.6 What it costs (RUN, `cost/`)

Memory allocated over 30,000 documents (8.9 MB of report), the published engine against the prototype, both Release builds:

| Query | 5.35.2 | Prototype |
|---|---|---|
| `--where '$[*].n > 999990'`, a plain number | 40 MB | 41 MB |
| `--path '$[*].n' --stats` | 49 MB | 55 MB |
| `--path '$[*].Name'`, whole keys | 40 MB | 43 MB |
| `--where '$[*].CurrentAmount > 99999'`, a wrapper | 41 MB | 45 MB |
| `--where '$..CurrentAmount > 99999'` | refused | 56 MB |

**Time was not measurable**: the machine was full of other sessions' builds, and one query took 210 ms and then 1,698 ms on the same
code. R1 measures it on an idle machine before it ships. The descent has its own branch
outside the path iterator, so a path without `..` does not carry it.

### 4.7 What was considered and not chosen

- **Write plain JSON in the MongoDB notes** (a decimal as a number, a date as a string). It fixes MongoDB alone, and
  no report already written. It loses the type, moves every MongoDB call's history shape, and changes the text users'
  redaction patterns match, for the second time.
- **Q8 as written: read the two formats' wrappers and leave the comparison alone.** 23 to 33 of 46. The path the tool itself prints would still
  not work (F3), and dates would still compare as text (F4).
- **Read any one-member object as its member.** It would cover every wrapper, and it would read `{"error":{"message":null}}` as
  no error.
- **A cast in the grammar** (`number($.x) > 500`). A reader learns it only after a wrong answer, and those are silent.
- **`select`, full JSONPath through a library**, which `QUERY_V2_PLAN` §3.7 named as the way to `..` if it was ever wanted
  (dropped 2026-08-26). Two things have changed. The query engine moved from the tool into the `Kronikol` package, so every
  suite would take the dependency. And JsonPath.Net's source is still MIT, but its published package now carries an agreement that
  must be accepted, with a fee for users who earn US$10,000 a year or more (`OSMFEULA.txt` in 3.2.1, RUN). A test library should
  not hand that to everyone who installs it. One segment in the path engine keeps the near-miss messages as well.

### 4.8 Not in this plan

- Paths that skip DynamoDB's `M` and `L` (`$.Item.address.city`).
- Comparing one field with another, `or`, and dates in `--stats`.
- Anything Kronikol records. Kronikol4J has no query engine, so there is nothing to port; its reports are read by this one.

## 5. Tests, red first

`TypedValueQueryTests` is written (`prototype/TypedValueQueryTests.cs`): the matrix as theories, the shapes that must not be read
as a wrapper, what must stay as it is, 20,000 random pairs ordered as `decimal` orders them, dates that are not dates, and
each finding above, 87 cases in all. **Red** (RUN, `prototype/red-5.35.2.txt`): against the published 5.35.2 engine 58 of the 80 that
compile there fail. The other 22 are what must stay, and the last 7 are over the two new types.

Pins that change because the rule does: eight facts of `QueryCommandTests`, all edited in the prototype's patch.

- R1: `Where_orders_a_quoted_literal_as_text_as_it_did` pins `"600" > 500` as false for a bare literal (its quoted half stays), and
  `Where_does_not_order_an_extended_json_decimal_against_a_number_as_text` a decimal as not a number. Two more,
  `Where_says_what_it_left_out_…`, used a decimal as their example of what is not a number; the example becomes a word.
- R2: the four `Path_recursive_descent_…` facts hold `..` refused, and go.

Guards to add: a mutation run over `ScalarValue`, `ExactNumber`, `Instant` and `WhereClause` (exactly one key; the DynamoDB
category; the leading zero; trailing zeros; the exponent; the offset's sign; a fraction against none; `!=` on an object; each of the
two notes; the whole value as the key), and for R2 the order of `..`, its duplicates and its nearest name. `SkillDriftTests` already
holds the two copies of the skill to each other.

**What works today keeps working** (RUN, `real-reports/differential.py`): 1,496 questions made from the scalar paths of the Docker
lane's report were put to both engines. No count and no row changed. Four answers gained the new note, each on a `!=` that had passed
calls whose value was an object, such as `$.toppings[*] != Topping_0`, where some bodies hold a topping as `{ "name" : … }`.
**Corrected 2026-12-28:** this paragraph said each path was asked four ways, `values`, `=`, `!=` and `=` quoted. The list was thinned by
taking every second question, which left `values` and `!=` alone, so it could not see what the prototype did to a quoted number (§12).
§12 has the comparison that asks everything.

**The whole core suite passes on the prototype** (RUN, 2026-12-28): 12,834 tests, none failed, 2 skipped. That is 5.35.2's 12,753, the 87 new
cases, and less the 6 cases that held `..` refused. The end-to-end suite was not run: nothing in a page changes.

## 6. Releases and records

- **R1**, a patch (the next free 5.35.x): bug fixes, nothing new to call. The changelog says first that answers change, and how: a
  bare number now reads a string that writes one, a bare date compares moments, and `--stats` prints more digits.
- **R2**, a minor: a path takes `..`. #168 closes with it.
- **Text that changes:** `WhereClause.Grammar` and the two `Grammar:` lines; `VerbTable`'s `--path`, `--where` and `--stats` and
  `body`'s grammar line; both copies of the skill (`SKILL.md`'s recipes gain "which calls held more than X?";
  `references/commands.md` under `values`, `--where` and the path grammar); the wiki's Querying-Reports, and Integration-MongoDB-Extension's
  paragraph on what `--where` can compare, which says today that neither form of a decimal can be; and one line in
  Kronikol4J's ledger, "nothing to port".
- **Records:** the `PLANS_STATUS.md` row; `ROADMAP.md`'s row 1.29 and Appendix C line for "Q8's R4", which this plan replaces.

## 7. Beside other open plans

Every other worktree was checked on 2026-12-27. None edits `WhereClause.cs`, `PathEngine.cs`, `QueryCommand.Values.cs` or
`QueryCommand.Shared.cs`. Two edit `QueryCommand.Payloads.cs` and `VerbTable.cs` (#206, #239), and four the skill's text (#218, #233,
#239, #240). Those are small text merges for whichever lands second. #203 is about recording Spanner's request values. If they
are written as Spanner writes them, `INT64` and `NUMERIC` as strings, R1 is what makes them comparable.

## 8. Found on the way, not in this plan

- **`--keys` stops at three levels, which is above everything a MongoDB update changes**: `$.updates[0].u  object (1 keys)`.
- **`grep --number` allows a relative 1e-9**, so a 19-digit id matches ids within about a billion of it. It marks them `≈`.
- **`query.py --path '$.$type'` drops the key's own `$`** (`path.lstrip("$.")`, READ).

## 9. Questions, with recommendations

- **Q1. A string that writes a number: read it, or keep refusing it?** 4.20.1 decided that a string never satisfies `> 500`, and a test
  pins it. **Recommended: read it, and say so** (§4.3). It is how BigQuery, gRPC, Spanner, SQLite and driver 2.x write
  amounts, and it is what is at the end of the path the tool prints (F3). The cost is the version number: `"1.10"` equals a bare
  `1.1`, with the line that says so. Refusing leaves 4 of the 46 wrong, 2 of them silent.
- **Q2. Dates: moments or text?** **Recommended: moments, with a time that has no zone read as UTC.** Text is wrong for up to
  6.6% of pairs in a real report. A suite whose services write local times without a zone would compare them as if they
  were UTC, which is right among themselves and wrong against a literal with `Z`.
- **Q3. R1 as a patch or a minor?** **Recommended: a patch.** The last plan called this a feature because it knew of the counted
  `>`; 39 of the 46 wrong answers are silent, and nothing new can be called. A minor is defensible, since documented
  behaviour changes, and then R1 and R2 can ship as one.
- **Q4. `..` in the path engine?** It reverses a recorded decision, for the two reasons in §4.7. **Recommended: yes.**
- **Q5. DynamoDB's attributes?** No report at hand holds any; the shapes are from its documentation. **Recommended: read them, in
  DynamoDB calls only.** Every scalar in such a body is wrapped, so without it every clause needs `.N` or `.S`. Leaving it out saves
  about 20 lines, and §4.3's note would still name the member.
- **Q6. #168's title.** It describes a bug fixed on 2026-10-13. **Recommended: rename it now** ("`kronikol query` compares typed values as
  text: a decimal, a date or an id in a body gives a wrong answer, mostly silently") **and close it with R2.**

## 10. What this rests on

| Assumption | Status |
|---|---|
| The issue's table is fixed on both drivers | RUN on 2.30.0 and 3.12.0, `mongo:7.0`. Servers 8.0 and sharded were RUN by the last plan and not repeated |
| A response entry carries its call's `DependencyCategory` | RUN on the real reports, both halves |
| DynamoDB bodies have the documented shape | SPEC and READ (the handler records the service's own body); no live capture |
| A wrapper nobody listed falls to the note | RUN on Firestore's `{"integerValue":"5"}`: 0 calls and silent on 5.35.2, 0 calls and the member's path on the prototype |
| Reading strings surprises nobody who relied on the refusal | No count moved in 1,496 questions of one real report (§5). Beyond it INFERRED; Q1 |

## 11. Log

- 2026-12-27 and 28: written, with the harness and a prototype of both releases, taken out of `src/` again.
- 2026-12-28: green-lit in full; implemented on 5.37.0 (§12), and reviewed by a reader who had not written it (§12.2).
- 2026-12-28: R1 released as 5.39.1, a patch (Q3).
- 2026-12-28: R2 released as 5.40.0, a minor (§12.3), and #168 closed (Q6).

## 12. What the implementation does otherwise

### 12.1 Before the review

The prototype was read again as a stranger's code before any of it went in, and its rules were put to two checks it had not had
(`differential/`, all RUN on 5.37.0): the published and the new engine on a **grid** of 56 literals, 8 operators and 48 values, 21,504
answers, every kind of difference read; and the two comparisons themselves over **every scalar path of three real lanes**, each with
up to three of its own values, eight operators, bare and quoted: 144,912 clauses, 49.8 million comparisons, 288 clauses answered
otherwise at that point, each of a kind that §4 means. Two of the prototype's faults were regressions that nothing said:

- **A quoted number stopped comparing with a JSON number.** `$.total > "500"` compares numbers today when the value is one, and the
  prototype made it text, where `"1000"` comes before `"500"`. The rule is now the value's: a value with a type of its own (a JSON number,
  a wrapper's number or date) keeps it whatever the quotes, and only a string is read as the literal says.
- **A wrapper pasted as the literal stopped matching.** `$.v = { "$numberDecimal" : "1000.50" }`, as `values` prints it, was the one
  clause over a wrapper that worked. A literal that is JSON is compared as JSON with whatever the value is.

Beside those:

- **DynamoDB's `S` is text**, so a bare date reads it: a DynamoDB item has nothing else to hold a date in. The prototype refused it.
- **An ordering against an object or an array literal is refused** (`$.v > {}`), as it ordered punctuation. `=` and `!=` stay.
- **A time with no zone says so where its zone could decide**: only one side has one and the two are within 14 hours. Q2's cost,
  a suite that writes local times, is no longer silent.
- **A literal is all that follows the operator.** `$.error ~ already exists` was read as `$.error ~ already` with the operator `exists`,
  and answered 0. A quoted empty text (`$.name = ""`) can be asked for, and a key may hold an operator or a quote (`$['a = b']`).
- **The two bugs of §8 that are wrong answers are fixed here**: `grep --number` compares two whole numbers exactly, and gives only a fraction
  one part in a billion; `query.py --path '$.$type'` reads the key, and a path the script cannot read (`[*]`) is refused, where it said
  there was nothing there. `--keys` prints an object that holds nothing, which it left out: `{ "filter" : { } }` read as an empty body.
  `--keys` still stops at three levels.
- **Half an emoji in a body is read**, which no earlier version did and which §8 did not name: found while the release was being checked, as
  the prototype's `values` crashed where 5.37.0's answered. JavaScript's `slice` leaves one, `JSON.stringify` writes it as `"abc\ud83d"`, and
  `JsonElement` parses it and throws from every reader of the string. `JsonText` reads one for the query tool, as the escape the body holds
  (U+FFFD would say the text could not be decoded, which is another bug), and for the five readers that feed a report, as U+FFFD, which is
  what the same span gives in the protobuf encoding. Each was red first: the OTLP reader, the ingest lines, the Cucumber messages, the
  GraphQL note, and three trackers' classifiers, whose exception reached the application under test.
- **A path the tool prints reads back its value**, held by a property over random keys, in `--path` and in a clause: a key with a quote, a
  space at its end or a `()` did not, nor one that holds an operator (`a = b`), which the path of a clause ends at. The refusal of what
  follows an `exists` (§12.2) had made one of `file exists`, which 5.37.0 read: the property had asked `--path` alone. A key that holds `']`
  or `','` still has no path.

### 12.2 What an independent review found

A reader who had not written it was given the change, §4 and the last release, and asked for wrong answers. Two were regressions that
neither the grid nor the real lanes had asked about, since neither held such a value:

- **A fraction in JSON is the double it was written from.** Compared by digits, `19.989999999999998` is not 19.99, and MongoDB.Driver 3.x and
  others write 17 digits of a double: 81% of the amounts of two decimals under 1,000 read otherwise so (RUN). A JSON number with a point or an
  exponent, and a `$numberDouble`, now equals a literal that names the same double. Whole numbers and decimals stay their digits.
- **A day has no zone either.** `$.createdAt >= 2026-12-27` was true of `2026-12-27T01:00:00+02:00` as text and is false of it as a moment, with
  nothing said, in the clause the skill recommends. It is said now, where UTC and the time's own clock put it on two sides of that midnight.

And beside those:

- **An ordering compares two of a kind.** §4.3's rule, never silent, was kept for a number literal and not for a word: `$.total > 1,000`
  held for 200, whose text comes after it. A number, a date, a flag and null are not ordered against text now, and are counted.
- **`= 2026-12-27` is asked of the day as often as of its midnight**, and answered 0 for everything made on it. Where the whole day would
  answer otherwise the clause says that it took the midnight, and that `~` finds the day. `>` says so as well, as it takes the day in.
- **A clause that holds a second comparison is refused** (`$.a = 1 AND $.b = 2`): all of it was the first one's literal, which nothing equals.
  A path needs no `$`, and without one the rest may be text, SQL for one: that is compared, and said where no value was that text.
- A `$date` in a year ISO 8601 cannot write (JavaScript's last is in 275760) was read, printed as a count of seconds, and then not read back.
- A space before an offset, a zone's name after it (`+0200 SAST`, `[Europe/Paris]`) and a comma for the point are read past, as text that 5.37.0
  ordered rightly was refused. What still cannot be read says to quote the literal.
- `JsonElement.DeepEquals` throws at an exponent past an `int`; `query.py` needed Python 3.9 for one call, and showed a date in milliseconds
  as a level; four caps of the taps and the exporter could cut an emoji in two, and the scenario of such a call had no diagram.
- Four sentences said what the code does not do, in the help, the skill and the changelog draft.

The same reader then checked the fixes, and found four of them short: `grep --number` had lost a long id that a service wrote as a double
(`1.2345678901234568E18`), the line about a day went by UTC's calendar where `~` and a reader go by the one the time was written in, `= 1,000`
was as silent as `> 1,000` had been, and an ordering against `null` or `true` answered at all, where it is refused now. A third look at those
four found three of them short again, and two more: a literal written as a double no longer found the id it rounds (`= 1.2345678901234568E18`, as
5.37.0 did), `--stats` counted a long whole number twice, `NOT(` and `AND(` passed the refusal, and the line about `1,000` was wrong for `€1.000`,
which only its writer can read, and absent for `-$1,234.50`, `1.234,50 €`, `1.000.000`, a quoted `"1,000"` and an amount in 17 digits. `NumberLiteral`
holds both rules now, and where a number written so was not compared with one that is not, the general line stands.

A second reader, who had seen none of this, then put 160 clauses of their own to it, many mistyped as people mistype them, and found the same thing
again in other spellings: a pattern had been added for each mistake somebody had shown, and the next mistake was the one beside it (`AND w == 1`,
`AND w <> 6`, `= 5, $.w = 6`, `['v'] exists AND w = 6`, `> USD1,000` against a word). Two plainer rules took their place. A literal with an `AND` or an
`OR` in it, whatever follows, is said where no value was that text. And an ordering against a number written as `1,000` is refused, as one against
`null` is, where it had been compared as text, with a line for some values and none for others. The breaks were then written again, each as one part
of a pattern dropped, and showed that `~ 1,000` said nothing of a string that writes a number, though `=` did.

The random worlds had twice copied a fault: their oracle compared a number's text with a word's, as the code did, and worked out the lines about
days with the code's own formula. It works from what the value is now, and for a day from the date and the clock the text shows. The worlds hold
17-digit doubles, days in other zones and the words above, and since the third look ids past 2^53, their neighbours and their doubles, and numbers as
a page or a spreadsheet writes them. Once those were in, all eight failed on the code the third look had read, and 400 more agree with this one.

Left as it is: a title, an assertion's value and a Spanner cell cut at their limits can end in half an emoji, which a page shows as U+FFFD.
Changing a title would change the name history knows the scenario by.

**Checked again** (RUN, `differential/`, `mutants/`): the grid grew by the shapes the review named and more of their kind, to 744 clauses
over 85 values, and it says of every changed answer whether the engine said anything with it. 984 of its 5,410 changed answers are silent,
and each is a value now read as what it holds, or a `NaN` that 5.37.0 took for a number. Over the
three real lanes, 144,912 clauses and 48.9 million comparisons, 3,896 clauses are answered otherwise, none of them silently: 2,204 order
something against a flag, `null` or an object and are refused, and of the rest 5.37.0 had `null` later than every date, and a numeric status
before every word. The facts of the query are 445 cases in three classes, among them 320 clauses over random values written in every form,
each answer and each line said worked out from the `decimal` or the `DateTimeOffset`; 233 deliberate breaks, each caught.

**Time** (RUN, `cost/results-r1.txt`): 5.37.0 and this release as Release builds in one process, turn and turn about on nine queries over 30,000
documents, as this machine is never idle. A query takes 0.92 to 1.27 times what it took (the middle of eleven rounds' own ratios), and
allocates at most 1.21 times as much (`values --path '$[*]'`, which keeps whole values).

### 12.3 The second release

`..` as §4.5 has it, in `PathEngine` (Q4). What it does beside that:

- **`.*` is `[*]`**, as RFC 9535 writes it: `$..*` is what someone who knows the RFC types first. A key named `*` is written `['*']`.
- **A path is written only for what a segment selects from.** The prototype wrote one for every value under the element, which cost more than
  parsing the body.
- **A name is found as it is printed**, half an emoji in it included (§12.1).
- The skill's `query.py` refuses `..` and `.*` and names the tool, as it does for `[*]`.
- **The nearest name is the nearest of the whole body**, and both values of a key written twice in one object are given: told apart by their
  path alone, the second was lost where two `..` reached it. An independent review found both, and that the example the texts gave,
  `values --path '$..CurrentAmount'`, read the replies alone, where an insert and an update have the field in the request (`--both`).

RUN: 26 facts in `DescendantPathTests`, among them 8,000 random paths over random bodies against a second reading of the RFC, written to
the letter with a list of nodes for each segment; 23 deliberate breaks, each caught (`mutants/results-r2.txt`); and the 66 clauses of §2.2 and
every fact of R1 on the same build. The second reader (§12.2) asked 90,000 random questions, from a generator and a reading of the RFC of their own:
none was answered wrongly, and one message named a missing key without the quotes it is typed with. `..` takes 0.94 to 1.14 times what the path it
stands for takes over 30,000 documents, and allocates up to 1.28 times as much (`cost/results-r2.txt`). It has its own branch, so a path without it
does not carry the cost.

## Appendix A. Edit sites at `895980fe`

| File | Change | Release |
|---|---|---|
| `Query/ScalarValue.cs` (new) | `ScalarValue`, `ExactNumber`, `Instant` | R1 |
| `Query/WhereClause.cs` | The literal's kind at parse; `Compare`; the notes | R1 |
| `Query/PathEngine.cs` :252, :457 | A wrapper is one leaf of `--keys`; `TryScalar` in place of `TryNumber` | R1 |
| `Query/PathEngine.cs` :22-47, :122-181, :188, :324-354 | `Segment.Descend`, the walk, the miss; the suggestion goes | R2 |
| `Query/QueryCommand.Values.cs` :47, :97-108, :123, :152, :163-195 | Whole keys, exact statistics | R1 |
| `Query/QueryCommand.Shared.cs` :168, :178 | The category passed on; the notes | R1 |
| `Query/QueryCommand.Payloads.cs` :556 | `..` fans out | R2 |
| `Query/VerbTable.cs` :75, :77, :89, :232 | Help text | R1, R2 |
| `templates/` and `.claude/skills/…/query.py`, `SKILL.md`, `references/commands.md` | §6 | R1, R2 |
