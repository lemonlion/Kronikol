# Body address plan: #239

**Written:** 2026-12-27, at 5.35.2 (`v5.35.2`, `ba664232`; main at `16559d9f`, whose `src/` is 5.35.2's), and checked a second time
the same day against a complete prototype (Appendix B says what that changed). **Status: executed 2026-12-28 as 5.35.5**, on the
owner's word of 2026-12-27 ("implement the plan in full (go with all your reccommendations)"), every question of §12 as recommended.
Section 13 is the record, and says where the release differs from the design below.

Evidence labels: **RUN** (measured here by a probe in the harness), **READ** (in the source, `file:line` at `16559d9f`),
**INFERRED** (reasoned from facts, stated by none), **ISSUE** (taken from #239, not re-measured). Every RUN line has its probe and
its output in [`BODY_ADDRESS_PLAN.harness/`](BODY_ADDRESS_PLAN.harness/README.md). Wiki lines are at `4f39b4c`.

#239 reports that a body's `b:` address is 32 bits, so two different bodies can share one, and `query diff` then calls them
byte-identical. It suggests comparing the bodies in `diff`, a finer key or a `~2` suffix, or a 16-digit address.

## 0. Summary

1. **The issue is valid, and it understates the harm (RUN).** With real collisions between ordinary bodies, 5.35.2 gives the wrong
   answer in every verb that reads bodies in bulk, not only in `diff`. `grep DECLINED` says the text "is not in bodies" when two
   bodies hold it. `values` counts `"APPROVED" ×2` and cites a call whose body says `DECLINED`. `--where` keeps and drops the wrong
   calls. `body s1/i1` prints another call's payload. None of them gives a sign that anything is wrong (§2).
2. **The underlying problem is not the width of the address. It is that a display abbreviation is used as the body's identity
   (READ).** The scan computes each body's whole SHA-1, keeps 8 of its 40 digits, and files the body under those. A second body with
   the same 8 digits is recorded as one more occurrence of the first, and from then on every reader is handed the first body's text
   (§3). `diff` is only where that shows most plainly.
3. **It is rare for any one question, common for a large report (RUN).** At the issue's 23,650 distinct bodies, 6.3% of runs hold a
   shared address, and half of them do at 77,000. A given body shares its address in about 1 run in 180,000. So this deserves a
   proper fix, but it is not an emergency (§4).
4. **None of the issue's suggestions is right as it stands (RUN, §5).** Fixing `diff` alone leaves the others wrong. A key of address
   and length still merges bodies of one length, as 0.9% to 1.5% of the distinct pairs in 18 real reports are. A `~2` suffix depends
   on file order, so it names different bodies in two runs. A 16-digit address for every body lengthens every row of every listing
   for something 94% of such runs do not contain, and makes the scan inflate every body stored compressed.
5. **The fix: a body is its whole hash, and its address is as many digits of it as the report needs.** 8 as today, and 16 only
   for bodies that share their first 8, much as git abbreviates commits. One address then names one body in a report by
   construction, so the readers that treat it as an identity become right without being edited. An 8-digit address two
   bodies share is refused, naming both. `diff` compares the texts, since two reports can still give two bodies one address (§6).
6. **It costs next to nothing (RUN).** The whole hash is computed today and thrown away. No difference could be measured for a `.krkl`
   or a plain JSON report. Where large bodies are stored compressed one by one, the scan takes about 10% longer: 2 to 3 ms for 3,000 of
   them (§6.7).
7. **A complete prototype was run, not only reasoned about (RUN).** It gave the right answer to all 51 probe commands. §8's tests existed
   as 45 facts, of which 36 fail on 5.35.2, and each of 21 mutations was caught by at least one (64, 48 and 32 in the release). The whole core suite passes on it,
   12,796 facts, with no existing one changed. On 14 reports with no shared address, six of them BreakfastProvider's, 366 commands
   answered as 5.35.2 does, byte for byte (§6.8).
8. **One release, a patch.** No data file or page changes, no address changes in a report without a shared one, and there is nothing new
   to call (§10). The owner took all six recommendations (§12).

## 1. The issue, claim by claim

| #239 says | Verdict | Evidence |
|---|---|---|
| A `b:` address is the first four bytes of the SHA-1, so two bodies can share one | Right | READ `ReportPayloads.cs:97-102`, unchanged since 5.29.3 |
| `diff <report> <a> <b>` says `byte-identical` from the address alone | Right, and so do `--count` (`0`), `--json` (`"byteIdentical":true`) and `diff old new --body` across two runs | RUN; READ `QueryCommand.Diff.cs:296` |
| `body b:…` lists both calls as carrying one body | Right. `http b:…` does too, and adds "every one of them carries the same 37 B" | RUN; READ `QueryCommand.Payloads.cs:291-305` |
| The distinct-body counts of `summary`, `services`, `interactions --group-by` and `values` are short | Right for three. `services` prints no such count, at 5.29.3 or now. `sizes` and `compare` do, and are short too | RUN |
| "`query http <call> --body` still reads each call's own body" | Right, but `query body <call>` does not: it prints the other call's | RUN; READ `QueryCommand.Payloads.cs:433-454` |
| "Nothing is lost: the answers that go through the address are wrong" | Right about the file. The list of such answers is much longer than the issue's | §2 |
| 6% of runs at 23,650 bodies, half at 77,000, 69% at 100,000 | Right. Counted: 112 of 1,600 runs of 23,650 (7.0%, expected 6.3% ± 0.6%), 204 of 400 of 77,000 (51.0%, expected 49.9%) | RUN `results/birthday.txt` |
| Two of three runs held one | More than 6.3% suggests (1.1% by chance), but the count began with a run already known to hold one, which makes it 12%. No sign that the hash is uneven | RUN |
| Shared addresses were found as "one address with two body lengths" | That test misses two bodies of one length, so the counts are lower bounds | RUN §5 |
| The debugging skill says "The same hash means byte-identical: read it once" | Right, and so do the instructions each run writes beside its report, the command reference and the wiki | READ §9 |

## 2. What goes wrong at 5.35.2 (RUN)

The fixture (`probes/make_fixtures.py`) holds real collisions, found by hashing two families of numbered bodies until one of each
matched. The one used most is a pair of one length from one endpoint, `{"id":"00276302","status":"APPROVED"}` in `s0/i3` and
`{"id":"00011820","status":"DECLINED"}` in `s1/i3`, both `b:e57c72a2`. Whole answers: `results/verbs-5.35.2.txt`.

| Command | 5.35.2 answers | The truth |
|---|---|---|
| `grep DECLINED` | `"DECLINED" is not in bodies, uris, steps, …` | In two bodies |
| `grep "insufficient funds"`, `grep 12.5 --number` | Not in the report | Each in one body |
| `values --path $.status --service bank` | `"APPROVED" ×2  s0/i3, s1/i3` | One of each; `s1/i3` is `DECLINED` |
| `interactions --service bank --where "$.status = DECLINED"` | `nothing matched` | `s1/i2` |
| `interactions --service bank --where "$.status = APPROVED"` | `s0/i2` and `s1/i2` | `s0/i2` alone |
| `interactions --group-by route` on two SQL calls | One route, `SELECT * FROM orders …`, 2 calls | A `SELECT` and a `DELETE` |
| `body s1/i1` | The request of `s0/i0` | Its own response |
| `http s0/i3` | `37 B · b:e57c72a2 (×2 in this report)` | It is there once |
| `diff s0/i3 s1/i3` | `byte-identical` | Two values differ |
| `diff old new --body` where the statements pair two SQL calls | Exit 2: `s0 makes no db QUERY call to that URI …` | It makes it |
| `compare` of two scenarios whose one response differs | `1 byte-identical`, and no "first differing body" line | 0, and that line is the answer |
| `interactions --group` on two requests in a row | One row, `×2` | Two different requests |
| `summary` | 6 distinct bodies | 9 |

The false negatives are the worst of these. `grep`'s own comment calls "a false negative on the one question grep exists to answer"
the worst failure the command has (READ `QueryCommand.Search.cs:15-18`).

`scripts/query.py`, the skill's fallback, has the same fault in one place: its `grep` skips a body whose address it has printed, so
a needle in both bodies gives one hit (RUN; READ `query.py:461-464`). Its other commands read each call's own text.

## 3. Root cause

`ReportScanner.HashBody` states the assumption (READ `ReportScanner.cs:191-198`):

> A body's identity is its content. Eight hex characters of SHA-1 name it in five tokens and collide at a rate no report reaches

The first sentence is right. The second is true of any two bodies and false of a report full of them: with `n` bodies there are
`n²/2` pairs. `ReportIndex.cs:485` says it again: "The hash is the identity." It has been so since `kronikol query` first shipped
(`05b4e605`, 3.0.47, 2026-08-23), from `REPORT_QUERY_PLAN.md:395`, "the hash *is* the dedup key and the `b:` address". Those are two
jobs, and only the second may be short.

The one place it goes wrong is `RecordBody` (READ `ReportScanner.cs:650-662`): `index.Bodies` is keyed by the address, so the second
body finds the first one's entry and is added to its `Occurrences`. Its own text stays reachable only through its own call's slice,
which `http <call>` and `diff` read. Every other reader of a text looks the address up and is given the first body's: `grep`,
`grep --number`, `values`, `--where`, `route` and the statement keys of `CallPairing` through `BodyCache` (READ `BodyCache.cs:34-37`),
`body` and `diff b:…` directly, and `http b:…` by showing the first call. `diff`, `compare`, `--group` and the counts take equal
addresses for equal bodies.

No other shortened hash in the repo has the fault (READ, every hash in `src/` looked at). Those that key a large set are 64 bits or
more: stable ids, history's roster and shape keys, the service card's operations, flow keys, engine cache names. The 32-bit ones key small
sets or compare two values. The ledger's `Hash8` compares a scenario's calls with that scenario's own earlier runs, keys one run's
distinct failure messages (1,000 of them collide in 0.01% of runs), and ends a long run id's folder name and a local run's id, beside
the rest of the name. A participant's alias holds one when its name is long or not ASCII, and a diagram has tens of participants.

## 4. How much it matters

| Distinct bodies | Runs that hold a shared address | A given body shares its address |
|---|---|---|
| 1,343 (BreakfastProvider's largest lane, RUN) | 0.02% | 1 in 3,200,000 |
| 14,793 (its 18 lanes merged, RUN) | 2.5% | 1 in 290,000 |
| 23,650 (#239's suite) | 6.3% | 1 in 180,000 |
| 77,000 | 50% | 1 in 56,000 |
| 250,000 | 99.9% | 1 in 17,000 |

- **For:** a wrong answer looks exactly like a right one, the tool is written for agents that act on what it says, and the skill tells
  them to trust it. Merged reports are the largest, and grow into the lower rows.
- **Against:** a question about one body almost never meets it. Nothing in the report file is wrong, and
  a rerun usually moves the collision, since most bodies carry ids or times. A suite whose bodies never change keeps its pair.
- **Seen before, probably (INFERRED).** This repo's own performance plan measured a report of 24,000 bodies, "all unique", in whose
  index it counted 23,999 (`QUERY_PERF_PLAN.md:19-20`, deleted in `f3f7318d`; `tools/query-bench/README.md:47` keeps the number). A run
  of that size holds a shared address 6.5% of the time, and the odd count was not remarked on. That report no longer exists.
- **So:** fix it at the root and in the next ordinary release, not as an emergency one.

## 5. Options

| | Option | Verdict |
|---|---|---|
| A | Compare the bodies in `diff` (the issue's 1) | Needed, not enough: twelve of the thirteen rows of §2 stay wrong |
| B | Key the index by address and length (its 2) | Still merges bodies of one length: 0.9% to 1.5% of the distinct pairs in 18 real reports (RUN `results/population.txt`), and bodies made from one template with fixed-length ids are the likeliest to have one |
| C | A suffix, `b:c118fc63~2` (its 2) | Which body is `~2` depends on which came first in the file. A run that makes its calls in another order swaps them, and `b:c118fc63` goes on naming one of the two with nothing said |
| D | 16 digits for every body (its 3) | Works. It adds 8 characters to each address, two a row in `interactions`, in listings held to a byte budget. A file gives only 8 digits of a body stored compressed, so every scan would have to inflate each one: 219 ms instead of 17 for an 8 MB file, and 131 MB allocated instead of 4 (RUN). Old 8-digit addresses then need the prefix rule and the refusal that E needs anyway |
| **E** | **The whole hash as identity, and 8 digits lengthened only where two bodies share them** | **Recommended.** Right in every row of §2; no address changes in a report without a shared one; the address stays a function of the content |
| F | The whole hash in the stored wrapper's `$h` | Not needed (§6.2), and it breaks the schema's `^b:[0-9a-f]{8}$` and the addresses an older tool prints |
| G | SHA-256 | Changes every address and fixes nothing: 160 bits are enough, 32 are not |

Why 16 digits and not the fewest that tell the two apart, as git does: two lengths are easier to describe, to parse and to recognise
than any from 9 to 40, and the bodies that need the second are few. Two of 250,000 bodies share 16 in 1 report of 600 million, and stable
ids have as many.

## 6. The design (R1)

### 6.1 The identity

`BodyDigest`, an internal 20-byte value in `Kronikol.Reports`, beside the writer that puts the address on a compressed body: `Of(utf8)`,
`Hex`, `Address(digits)`, which shortens it, and `DigitsFor(bodies)`, the rule of §6.3 as a function of its own, so
that it can be tested with hashes no one can produce. `ReportPayloads.Address` and `ReportScanner.HashBody` go, the latter with its
comment; `$h` is written as before.

The scan files each body under its whole hash. `InteractionEntry.BodyHash` stops being a settable string and is read from the body
the call carried, so there is no second place where a shortened hash can be stored. Calls of the root `background` block get no
entry, as `index.Bodies` never held them and nothing reads their address (READ: `QueryCommand.Overview.cs:518, 593`,
`ServiceCard.cs:57`). Each call of a scenario begins with no body, so none inherits the last one read before it, whether that was a
background call's or one of no scenario. Whoever builds #201, which would list those calls, has to file them; a comment says so.

Everything here is internal, so no public member changes.

### 6.2 Bodies stored compressed

A file of 4.x, or the JSON file 5.x writes where it is asked for one in place of the `.krkl`, can hold a large body as
`{"$h","$n","$z"}`, whose `$h` is the 8 digits. The scan does not inflate them, and must not start to. It does not need to: **a gzip
stream ends with the CRC-32 and the length of the text it holds** (RFC 1952, 2.3.1), and those are in the last 16 characters of `$z`.
The key is `$h`, `$n` and those 8 bytes. Two different texts would have to agree on 64 bits of two unrelated hashes, as rare as two equal
stable ids, and one text has one key at whatever level it was compressed, in a stream of one
member, which is what Kronikol writes.

The 16 characters are looked for from the end of `$z`, past any white space and through any escapes a program that wrote the file over
has put in, so no payload is read through for them. `$z` too short or not base64: the body is keyed by where it lies, so it is a body of its
own until §6.3 finds it to be another's text. A copy damaged before its end is taken for the whole one, as it was before. `$h` or `$n`
missing: inflated during the scan, as 5.35.2 already does, and keyed by its whole hash. The same where `$h` is not `b:` and 8 digits, which
5.35.2 believes.

### 6.3 The address

Settled once, in `Walker.Finish`, when every body is known and the snapshot can be read:

1. Group the bodies by their first 8 digits. A group of one keeps its 8. In a report without a shared address that is all of it.
2. In a larger group, inflate the compressed bodies to learn their whole hashes, all over one open handle.
3. Two entries with one whole hash are one text stored in two forms: join them, give the first the calls of both, and put its occurrences
   back in file order. Kronikol never writes such a file (READ: one `ReportPayloads` writes a whole file, and a merge writes every body
   again), so this only keeps the next step from giving two entries one address.
4. If more than one is left, each takes 16 digits, or all 40 if two still share 16.
5. A payload that is damaged does not hash to its `$h`. It keeps those 8 digits, and takes the other 32 of the hash of what could be read
   of it. So it is found by the address it is printed under, is not taken for the body whose digits they are, and two of them cannot meet
   on one address.

`index.Bodies` is then built in file order, keyed by the settled address. **One address is one body, by construction**: that is what
`BodyCache`, `values`, `--where`, `--group`, `--group-by`, `compare`, `CallPairing` and `grep` already assume, and none of them is edited.

If settling throws, the snapshot must still be disposed: `Finish` runs outside the scan's `try` today (READ `ReportScanner.cs:153-170`).
A run scans its own report to write `service.json`, and a merge does (READ `ReportGenerator.cs:740`, `MergedRunOutputs.cs:127`), both
inside a guard that keeps an exception from the run.

### 6.4 Looking an address up

One lookup for `diff`, `http` and `body`, by prefix, as `trace` takes a trace id:

- 8 to 40 hex digits. Fewer, more, or anything else is `No body … in this report.`, as now.
- One match: that body, printed under the address this report gives it. So the 16 digits one run printed find the same body in a run that
  needed only 8, and the reverse unless it is shared there. A form between the two works as well, once it tells the bodies apart. A
  compressed body is inflated only to check digits past those its address has.
- Several: refused with exit 2 and `error.kind` `ambiguous`, as `sid:` and `id:` are (`diff` is the one of the three with `--json`):

```text
b:e57c72a2 is 2 different bodies in this report; name one by its longer address:
  b:e57c72a2c76be980  37 B  s0/i3  (the response to s0/i2)
  b:e57c72a28d90d178  37 B  s1/i3  (the response to s1/i2)
```

### 6.5 `diff`

- **The texts decide, never the addresses.** Two reports are settled apart, so each can print `b:e57c72a2` for a different body. Both
  texts are already in memory at that point (READ `QueryCommand.Diff.cs:67, 87, 224-225`), so this costs one string comparison.
- **Across two runs, the two printed addresses are equal exactly when the bodies are**, in the text and in the JSON's `left.bodyHash` and
  `right.bodyHash`. Three cases need it, not one: two bodies under one address; one body that is 8 digits in one run and 16 in the
  other, which would read as two bodies above the word `byte-identical`; and two bodies of which one's 8 digits are the start of the
  other's 16, which would read as one. So both sides are printed at the longer of the two lengths, and at 16 or 40 where that leaves
  two bodies looking alike. A damaged side keeps the one address its report knows it by.

### 6.6 `sizes` and `query.py`

`sizes` makes its own pass and inflates every payload already, so it counts by the whole hash. `query.py` skips a body by its text
and prints addresses by the rule of §6.3, so a listing from the script and one from the tool agree.

### 6.7 Cost (RUN)

Both builds in one process, scanning in turn, so that the machine's other work falls on both alike (`probes/scan-cost/`):

| Scan of | 5.35.2 | This design | Ratio | Allocated |
|---|---|---|---|---|
| Control: 5.35.2 against itself | | | 1.00 and 1.01 | |
| A 5.2 MB `.krkl` holding 32 MB of JSON, large bodies | 231 ms | 233 ms | 0.99 | 37.6 → 37.4 MB |
| The same as plain JSON | 233 ms | 234 ms | 1.01 | 4.6 → 4.4 MB |
| BreakfastProvider's largest lane, a 0.3 MB `.krkl` | 47 ms | 47 ms | 1.00 | 11.2 → 11.1 MB |
| 8 MB of JSON, 3,000 large bodies stored compressed | 17.8 ms | 19.4 ms | 1.08 | 4.3 → 4.8 MB |

Times are medians, the ratio the median over neighbouring scans. The 1.6 ms of the last row go to 3,000 gzip trailers and a larger key
(INFERRED). Hashing the stored `$z` whole, as the first prototype did, made that scan two to three times as long as 5.35.2's.

The table is the prototype's. The release, measured on a busier machine: 0.98 to 1.04 for the middle three rows, 1.11 and 1.14 for the last,
1.01 and 1.02 for the control, and 1.05 for the last with the plus signs of its base64 escaped (`results/scan-cost.txt`).

### 6.8 What the prototype proved, and what is left

The prototype held all of §6, §7's fixes, the tests of §8, and the texts of §9 that live in this repo. The release was built from it.

RUN on it:

- **The probes:** 51 of 51 answers right (`results/verbs-release.txt` has the same answers from the release).
- **The facts of §8:** its 45 passed, 36 of them fail on 5.35.2, and each of 21 mutations was caught. The release has more of each (§13).
- **The whole core suite:** 12,796 passed, 2 skipped, which is 5.35.2's 12,751 and these 45. No existing fact had to change, the ones that
  read the instructions, the skill, the script and the schema among them. B2's message was corrected afterwards, and the 1,477 facts on
  the tool were run again (`results/suite.txt`). That none failed also shows that none of them holds a shared address.
- **Reports without a shared address:** 366 commands on 14 reports, 6 of them real, answered byte for byte as by 5.35.2, but for B1's
  footer (`results/identity.txt`).

It leaves for the release: the wiki, the version in every package, the changelog, CI on Linux, and a review of its own. The end-to-end
suite was not run on it: no page, script or stylesheet changes.

## 7. Found beside it

| | Finding | Proposal |
|---|---|---|
| B1 | `body … --keys` ends with `--body for all 37 B`, and `body` refuses `--body` with exit 2 (RUN; READ `QueryCommand.Payloads.cs:496`). The line is right under `http`, which shares it, but for a body past the output budget, where the way it names is refused | Fix here: under `body` it says `without --keys for all 37 B`, and past the budget both say `--out F for all 8.8 KB` |
| B2 | `diff` of two bodies that hold the same values written differently (spacing, key order, `1` against `1.0`, line ends) prints `paths differ: nothing at --offset 0 · 0 paths differ in total`, and `--count` prints `0`, as for identical ones (RUN) | Fix here: `the bytes differ, but no value does: the two are only written differently`, and `"byteIdentical": false` in the JSON. `--count` and `total` stay `0`, since they count differing paths. The line must not send the reader to `--out`, which writes both bodies pretty-printed and so alike |
| B3 | The command reference and the wiki say identical hashes answer "from the index without reading anything". Both bodies are read first (READ) | Fix here, in the documentation |
| B4 | Sizes in listings are labelled `B` but count UTF-16 units: a body of 211 bytes is listed as `111 B`, and `--keys` on the same body says `211 B` (RUN) | Not here: `bodyLength` in the JSON and `$n` in the file are defined that way (Q5) |
| B5 | `SpannerTracker.CreateServerObservers` gives a response to whichever pending call of the same method it meets first. With two in flight, a failure is drawn on the wrong call in 478 of 1,000 runs; with five, in 786 (RUN `probes/spanner-observers/`; READ `SpannerTracker.cs:213-227`). The observer is handed the request itself, so the right one can be known | Not here: nothing to do with addresses. Filed as #252 (Q6) |
| B6 | `interactions --group` promises to fold "identical calls" and compares only their requests: one request answered `200` and then `500` is one row, `×2`, with no status in it (RUN; READ `QueryCommand.Payloads.cs:247-250`) | Not here: comparing the answers too would change what ordinary reports print. Filed as #253 (Q6) |
| B7 | `diff` looked a key up by its name, which finds the last value of one an object repeats: `{"id":7,"status":"FAILED"}` against `{"id":7,"status":"OK","status":"FAILED"}` read `0 paths differ` (RUN, found by the review) | Fixed here: all values of a name are compared, or B2's sentence would be false of them |
| B8 | A report holding half of a surrogate pair, or a number where a text belongs, stops every command with an unhandled exception (RUN, found by the review). No Kronikol writes one | Fixed here: refused with the reason, as a file that is not JSON is |

## 8. Tests

New `BodyAddressTests` in `tests/Kronikol.Tests/Tool/`, with the harness's pairs as constants, so nothing is searched for at test time.
**Red** means the fact was run against 5.35.2, its `Kronikol.dll` or for T21 its `query.py`, and failed with the wrong answer
(`results/facts-5.35.2.txt`).

| | Fact | 5.35.2 |
|---|---|---|
| T1 | The premise: each of the four pairs is two texts with one 8-digit address and two whole hashes | passes |
| T2 | `diff` in one report, for the four pairs: the paths that differ; `--count` above 0; no `byteIdentical` | red |
| T3 | `diff old new --body`: the same, with two different `bodyHash` in the JSON | red |
| T3b | One body, 8 digits in one run and 16 in the other: identical, under one address | red, for the address |
| T3c | One body's 8 digits are the start of the other's 16: they differ, at 16 digits each | red |
| T3d | A damaged side of `diff old new --body` keeps the address its report knows it by (review) | red |
| T4 | `body <call>` prints that call's payload, for both calls; `http <call>` claims no second place | red |
| T5 | `body b:`, `http b:` and `diff b:` on a shared address: exit 2, `ambiguous`, both longer addresses, each of which then works | red |
| T6 | Any longer form finds a body whose 8 digits are enough; 7 digits, 41 digits, non-hex and another body's 16 are not found | first part red |
| T7 | `grep`, with the needle in the first body, the second, or both; and `grep --number` | red |
| T8 | `values`: each value, its count, its address, and the distinct count | red |
| T9 | `--where` for each of the two values | red |
| T10 | `--group-by route` on the two statements, and the `bodies` column | red |
| T11 | `--group` on two calls in a row with the two bodies: two rows | red |
| T12 | `compare`: 0 byte-identical, and the first differing body named | red |
| T13 | `diff --body` pairs each statement with itself when the two runs make them in opposite order | red |
| T14 | `summary` and `sizes` count the distinct texts, stored as text and compressed | red |
| T15 | Compressed: T2, T4 and T5 on two bodies past 8,192 characters **of one length**, so that `$n` does not tell them apart, in a JSON file and in a `.krkl`, whose bodies are read back from what the scan decoded | red |
| T16 | One text stored at two gzip levels with its plain form **between** them is one body at three addresses, in file order, and each of the three calls leads to it | passes, guards §6.3 |
| T17 | The scan of a report with no shared address opens nothing and **allocates** a fraction of what its bodies decode to | passes, guards the cost |
| T18 | Two damaged payloads on two shared addresses: neither is read as the other body, which still reads; each keeps its `$h`; nothing throws | red |
| T18b | A wrapper with no `$h`, no `$n`, or a `$h` that is no address is the body its text is | red |
| T18c | A `$z` with white space after or inside it, or with its characters escaped: the same body, found without inflating it (review) | red where an address is shared |
| T18d | Two payloads under one wrong `$h` whose texts share their first 8 digits: two bodies, each found by its address (review) | red |
| T19 | The digit rule on made-up hashes: 8, 16 where 8 are shared, 40 where 16 are (a real pair is out of reach) | new code |
| T20 | The checked-in reports keep 8-digit addresses | passes, guards every address in use |
| T21 | `query.py grep` prints both bodies, each with the address the tool prints | red |
| T21b | `query.py grep` goes past a body UTF-8 cannot hold, now that it hashes every one (review) | passes, guards §6.6 |
| T22 | B1: no footer of `body` names a flag `body` refuses. B2: the message, without the words `byte-identical`, and `byteIdentical: false`, for each way of writing | red |
| T22c, T22d | B7: a key one body repeats is a difference, and one both repeat alike is none (review) | red |
| T22e | B1: past the budget the footer of `--keys` names `--out`, under `body` and `http` (review) | red |
| T23 | A body of the `background` block is filed for no call, whether the block comes before the scenarios or after | passes, guards §6.1 |
| T23b | A body of a call outside every scenario reaches no other call (review) | passes, guards §6.1 |

`UnreadableValueTests`, 3 facts, hold B8: half of a pair in a body or a name, and a number for a name, under `query`, `card` and `ctrf`.

**Mutations (RUN `results/mutations.txt`, which says what each breaks and which facts caught it).** Each of 32 is caught. They
are `mutate.py`'s: the length of an address, its identity, what the scan inflates, how a joined, a damaged and an oddly spelled payload are
filed, what a lookup accepts, what `diff` compares and says, and the footers. The words in
bold in T15 to T17 are what three of them need: with bodies of two lengths, a text already in file order, or a count of opened files,
"ignore the trailer", "unsorted" and "inflate every wrapper" survive.

## 9. Edit sites

| File | Change |
|---|---|
| `src/Kronikol/Reports/BodyDigest.cs` | New, internal (§6.1) |
| `src/Kronikol/Reports/ReportPayloads.cs:25-28, 85, 91-102` | `$h` through `BodyDigest`; `Address` goes; the comment says when the tool prints a longer one |
| `src/Kronikol/Query/ReportScanner.cs:165-170, 190-199, 293, 538-540, 603-662, 911-933` | The key, the gzip trailer, the settling and its guard; `HashBody` and its claim removed |
| `src/Kronikol/Query/ReportIndex.cs:107, 382, 485-492` | `BodyEntry.Digest`, `BodyHash` read from the entry, the lookup |
| `src/Kronikol/Query/QueryCommand.Payloads.cs:285-291, 390, 402-404, 454, 471, 496` | One lookup with the refusal; B1 |
| `src/Kronikol/Query/QueryCommand.Diff.cs:61-68, 212-213, 224-225, 230-240, 293-323, 348` | The texts decide; one length for both sides; B2 |
| `src/Kronikol/Query/ReportSizes.cs:34, 167, 387, 412-435` | Distinct by the whole hash |
| `src/Kronikol/Query/Address.cs:6-9`, `VerbTable.cs:330, 344` | What a `b:` address is, and that `ambiguous` covers one |
| `src/Kronikol/ReportConfigurationOptions.cs:312` | The doc comment's `$h`: an address "in eight digits" |
| `src/Kronikol/Reports/ReportGenerator.cs:8082` | The schema's text for `$h`: kronikol query prints it "unless two bodies of the report share" it. The pattern stays |
| `templates/skills/…/scripts/query.py:212-213, 441-476, 573` and its copy under `.claude/` | §6.6 |

No existing test has to change (RUN), though one is renamed, as it said the index answers for two identical bodies. #233's fix, being
worked on now, edits neighbouring lines of `QueryCommand.Diff.cs`, `QueryCommand.Payloads.cs`, `ReportIndex.cs` and `query.py`, for
URIs: the second of the two to ship merges by hand, and nothing in the two designs meets.

**Documentation.** The sentence "the same hash means byte-identical" becomes true within a report, and has to say so: *One address is
one body in a report: read it once. An address is 8 digits, or 16 where two bodies share the first 8. Across two runs, `diff` compares
the bytes.* It goes in `agent-instructions.md:87`, `SKILL.md:164-165` and `references/commands.md:22, 409-413, 542` (both copies), and the
wiki's `Querying-Reports.md:169, 231, 1291`. The refusal goes beside `http` and `body` (`Querying-Reports.md:1067, 1110-1118`), and
`Generated-Reports.md:263-264`, which says `$h` is the address `kronikol query` prints, gets the same "unless". Found while writing them:
the `--json` table's `byteIdentical` (`Querying-Reports.md:432`), `Report-Configuration.md:198` and `Migrating-to-v4.md:35`.

## 10. Release

One **patch** (5.35.3 if nothing ships first): a bug fix with nothing new to call. The changelog calls out what a user can notice: a
shared address is now refused instead of answered with the first body, and prints 16 digits, so a script that expects exactly 8 after
`b:` meets a longer one in those reports.

Nothing Kronikol writes into a report changes except one sentence of the agent instructions beside it and one description in the
optional schema. No test pins either text (RUN). Kronikol4J has none of this (READ: no `query`, no instructions beside a run, no
compressed payload), so its ledger needs at most the line that says so.

Order: §8's facts first, the red ones seen red on 5.35.2; then §6.1 to 6.3 together, 6.4, 6.5 and 6.6; then §7's fixes; then the
documentation. Done when the probes answer as in `results/verbs-release.txt`, `identity.py` finds no difference, every mutation is
caught, the full suite and the Release build pass, and #239 is closed at the owner's word.

## 11. Risks

- **A consumer that joins runs on `bodyHash`** sees one body as 8 digits in one run and 16 in another, in the few runs that hold a
  shared address. One is always the start of the other. Before, that join matched the wrong body instead, silently.
- **An older tool does not know a 16-digit address** and answers `No body … in this report`. That takes a report with a shared address and
  two versions of the tool, such as a new one and the `query.cs` an older run left beside its report.
- **CRC-32 and the first digits of a SHA-1 are independent for ordinary text** (INFERRED). A body crafted to defeat both can still
  mislead, in compressed files only. Reports are written by the suite's own run, so nobody gains by it.
- **Settling reads the file again**, but only for a compressed body that shares an address, and through the same check that the file has
  not changed since the scan (`PayloadReader.Open`).
- **A port of the tool has to port this rule.** `QUERY_PORTABILITY_PLAN.md:205` (not green-lit) promises that "a `b:` hash means
  byte-identical in every implementation": its vectors would need a report with a shared address.

## 12. Questions for the owner

Answered 2026-12-27: each as recommended.

- **Q1. The address where two bodies share 8 digits: 16 digits for those two (E), 16 for every body (D), or a suffix (C)?**
  Recommended: E.
- **Q2. A shared 8-digit address: refuse and name both, or print both bodies?** Recommended: refuse, as `sid:` and `id:` do.
- **Q3. A patch or a minor?** Longer addresses are now accepted, which could be read as new surface. Recommended: a patch, since the
  form exists only to repair the bug.
- **Q4. B1, B2 and B3 in this release?** Recommended: yes. They are in the functions being changed and concern the same promise.
- **Q5. B4, sizes that count characters and say `B`.** Recommended: not here. Correct bytes for a compressed body are cheap now (the gzip
  trailer holds them), but `bodyLength` would change meaning for every script that reads it. An issue of its own, if wanted.
- **Q6. File B5 and B6 as issues?** Recommended: yes, both. They are reproduced, and each hides or misplaces a failure.

## 13. Execution

### 13.1 5.35.5 (2026-12-28)

Built from the prototype, and released on top of 5.35.4. The design is §6's. The prototype was first read again as release code, by its
author and by a reviewer who was given the code and not the reasons for it, and that changed these things:

- **Its author found:** a `$z` that ends in white space stopped the scan with an exception; a call of no scenario handed its body to the
  next call that had none; the calls of a joined body went on leading to the entry it had; and `query.py`, which hashes every body now,
  stopped at one that UTF-8 cannot hold.
- **The reviewer** ran 507 random reports and 563 pairs of runs against a model of its own, and 4,518 commands against 5.35.2, and found
  no wrong answer about a report Kronikol writes. It found ten other things, all put right here:
  1. Two payloads under one wrong `$h`, whose texts share 8 digits, stopped every command with an exception. A damaged payload's address
     now takes the whole of the rest (§6.3).
  2. "No value differs" was said of two objects of which one repeats a key (B7).
  3. That line held the words `byte-identical`, so a script that looks for the verdict would have read it as one.
  4. The skill's worked example showed the footer B1 removed.
  5. Past the output budget, the new footer named a way that is refused, as the old one under `http` did (B1).
  6. A comment said a damaged payload is never taken for a body it is not. One damaged before its end is, by its copies, as in 5.35.2.
  7. Across two runs a damaged side printed an address its report does not know (§6.5).
  8. A comment said a gzip stream ends with its text's CRC whatever compressed it. One of several members ends with the last one's.
  9. A `$z` with its plus signs escaped, as System.Text.Json does unless told not to, or broken into lines, made the scan twice and seven
     times as long. Its end is now read from the end (§6.2).
  10. Three comments said the scan inflates nothing, and the command reference that fractions are compared as doubles.
- It also named a crash that is older than all this (B8).

**Checks, on the released sources:**

- `BodyAddressTests` and `UnreadableValueTests`: 67 facts pass. On 5.35.2, 51 of them fail (`results/facts-5.35.2.txt`).
- Mutations: 32 of 32 caught (`results/mutations.txt`; `mutate.py` and `run-mutants.sh` run them again).
- The 51 commands of §2: `results/verbs-release.txt` has the answers. They are the prototype's, which were read one by one, but for a
  damaged payload's longer address and the footer of `--keys` past the budget.
- Reports without a shared address: 366 commands on 14 reports, six of them BreakfastProvider's, and no answer differs but for the footer of `--keys` (`results/identity.txt`).
- The core suite on Windows, on the sources as released: 13,012 passed, 2 skipped, none failed (`results/suite.txt`).
- CI on a draft pull request (#251, run 52191641060), before the change was put on top of 5.35.4: 33 of 33 jobs, among them the core
  suite on Linux (12,814 passed, 6 skipped) and as root, the end-to-end suite and the Release build of `release.slnf`. The tag waited
  for the same run on the merged sources (52196497418).

**Records:** the changelog, the wiki (`Querying-Reports`, `Generated-Reports`, `Report-Configuration` and `Migrating-to-v4`), a line in
Kronikol4J's ledger that says there is nothing to mirror, and Appendix C of the roadmap. #239 closed.

**Filed:** B5 as #252 and B6 as #253 (Q6). B4 stays as it is (Q5) and is in Appendix C.

## Appendix A. Harness

[`BODY_ADDRESS_PLAN.harness/README.md`](BODY_ADDRESS_PLAN.harness/README.md) lists every probe, how to run it, and which section it
supports.

## Appendix B. What the second check changed

- **`diff` across two runs (§6.5).** The first version handled two bodies under one address. It missed one body under two lengths of
  address, and one address that is the start of another body's.
- **A damaged payload (§6.3).** The first prototype named it by the hash of what could be read, often nothing, so two of them met on one
  address and one was lost.
- **Two mutations and a guard (§8).** With the first fixtures, two of the planned mutations would have survived every planned test, and
  T17 counted opened files, which inflating during the scan does not touch.
- **Option D (§5)** costs an inflation of every compressed body on every scan, which was not said.
- **B5** named the interceptor; it is the server observers. It is reproduced now, where it was only read. **B6** is new.
- **Cost (§6.7).** "Nothing that could be measured" was wrong for bodies stored compressed one by one. Taking turns in one process, the two
  builds can be told apart there, by 8%.
- **Evidence.** The population comes from 18 reports that every daily CI run publishes again, not from one that is gone; the whole core
  suite was run; and every citation was checked again: one pointed at the wrong lines, one command in §2 was missing its `--service bank`,
  §3 left out two shortened hashes, and §9 one wiki page.
