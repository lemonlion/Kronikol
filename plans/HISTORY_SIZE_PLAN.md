# History size plan: #246

**Written:** 2026-12-27, at 5.35.2 (`16559d9f`). **Status: green-lit in full the same day** ("implement the plan in full (go with all
your reccommendations)"), so every question of section 8 is answered as recommended. What is built, and what building it changed, is in
section 13. Reviewed twice by fresh readers before that. What they found added R0 and changed every release.

Evidence labels: **RUN** (measured here by a probe in the harness), **READ** (in the source at `16559d9f`, as `file:line`),
**ISSUE** (taken from #246, not measured again), **COMPUTED** (arithmetic on RUN or ISSUE figures), **INFERRED** (reasoned, stated
by nothing). Every RUN line has its probe and its output in [`HISTORY_SIZE_PLAN.harness/`](HISTORY_SIZE_PLAN.harness/README.md).
The issue's consumer is private, so its own files were not seen: a stand-in ledger and fragment were made to the shape the issue
gives, and BreakfastProvider's public ledger was measured beside them. Sizes in MB are 1,000,000 bytes, except a limit given as an
option, which counts 1,048,576 as `warn-ledger-mb` does today.

#246 reports that the two files cross-run history writes grow with the suite. The fragment, `History.run.json`, is 31 MB for one
shard of a suite of 4,987 scenarios. The ledger, `history.jsonl`, is 97 MB after 181 runs in 37 days, and GitHub refuses a push
that holds a file over 100 MiB, so within 5 to 15 more runs nothing more will be recorded.

## 0. Summary

1. **The report is valid, and it is not one consumer's problem.** Every figure that could be checked against the code holds
   (section 1). BreakfastProvider's public ledger is on the same path: 32.5 MB after 104 days, about 230 days from GitHub's limit at
   that rate (RUN).
2. **The root cause is two faults that multiply** (section 3). Nothing bounds the ledger, though the history plan's own contract is
   "No unbounded retention. The window is finite" (`CROSS_RUN_HISTORY_PLAN.md:2097`): readers look back 50 runs, and the file keeps
   every run there ever was. And every line says again what the lines before it said: each roster repeats every scenario's name, and
   each run repeats the calls of every scenario.
3. **Some of what the issue says or suggests does not hold** (section 1):
   - "The last N runs of each stream" is not a bound. Every pushed branch is a stream of its own.
   - Compressing `History.run.json` under its own name breaks the record step of anyone whose action folder pins an older tool.
     Released 5.35.2 skips such a fragment, records the run with half its scenarios and exits 1 (RUN).
   - The raw calls have five readers, not one.
   - The shard order writes up to n! rosters for n shards, not two. One unchanged suite in four shards wrote 24 (RUN). It also gives
     false verdicts: with two matrix legs, a scenario nothing happened to read `broke` on one and `fixed` on the other (RUN).
   - Pruning does not make the branch larger at this size. A push sends 30 to 45 KB either way (RUN).
4. **The fix is a guard that can go in today, and four releases** (section 5):

   | | Bump | What | What it does |
   |---|---|---|---|
   | R0 | none | The action prunes with the released tool when the ledger nears GitHub's limit | A ledger at the limit records again. About twenty lines of shell, tried through `record.sh` (RUN) |
   | R1 | patch | A run writes only what somebody can use, and a run's shards fold in one order | The stand-in's fragment: 33.4 MB to 1.9 MB. One roster for one set of scenarios, however it is sharded |
   | R2 | minor | A ledger line says only what its run adds | The stand-in's ledger: 92.6 MB to 14.4 MB. BreakfastProvider's: 32.5 MB to 13.9 MB |
   | R3 | minor | The ledger is held under a size, 50 MB by default in the action | It cannot reach the limit, and what no reader looks at goes first. Replaces R0 |
   | R4 | patch | A quoted value the fingerprint cuts open is still a value, and a user action is no call | No such text in new ledger lines, and no false `behaviour-changed` from it |

5. **R2 needs no new format version, which is what makes it safe to roll out.** The released readers already take every member R2
   leaves out as absent, and already skip line kinds they do not know. 5.35.2 gave the same verdict, count and series for all
   26,053 scenario readings compared, and four older published tools, back to 3.26.0, agreed on what they were given (RUN). What an
   older reader loses is wording: the name of a scenario it knows only from the ledger, and the names of the calls that changed. A
   suite whose own Kronikol is older than R2 keeps getting today's lines.
6. **R3 drops first what costs nobody a verdict.** First it writes old lines in R2's form. Then it drops runs further back than a
   reader looks by default, then branches that have gone quiet, and only then shortens a window. Cut to exactly that window, the newest
   run reads as before, line for line (RUN). Dropped lines stay in the branch's git history, and the job summary names the commit.
7. **For the issue's consumer** (COMPUTED, `estimate.txt`): its larger fragment goes from 31 MB to 3 MB at most. The first record
   after R3, once the suite's own package is on R2, turns a 97 MB ledger into about 15 MB with all 181 runs kept. A run then adds 0.1 to
   0.2 MB in place of 0.5 to 1.6 MB, and a window of 50 runs fits in 50 MB up to about 28,000 scenarios, where today it stops fitting at
about 5,300.
8. **Two decisions change what is built:** whether a run that read no ledger still carries its raw calls (Q1, which narrows an
   answer the owner gave in #192), and whether the size limit is on by default in the action, and as which bump (Q2). The rest have a
   default this plan goes with unless told otherwise.

## 1. The report, checked

| What #246 says | Verdict | Evidence |
|---|---|---|
| The fragment grows with the suite, uncompressed, and its raw calls are most of it | **True.** On the stand-in shard they are 31.4 of 33.4 MB | READ `HistoryJson.cs:79-132`; RUN `fragment.txt` |
| The fragment carries the raw calls even when the run read its ledger | **True** | READ `HistoryRunContext.cs:66`, `:162-163` |
| "The raw calls have one reader: `history record`" | **False.** `import`, `gate`, `query history` and the history line of `query failures` read them too. The issue repeats a doc comment that was never right (`HistoryModel.cs:462`); the wiki lists the readers correctly | READ `HistoryCommand.cs:313-324`, `HistoryCommand.Maintenance.cs:88`, `:490`, `QueryCommand.History.cs:46`, `:476` |
| The ledger is unbounded; nothing calls `prune`; the action only warns | **True** | READ `record.sh:174-177` |
| `HISTORY_ACTION_PLAN.md` Q3 puts the read window first, which does not keep the file under 100 MiB | **True.** The window is a copy beside a ledger that keeps every line. That plan never mentions GitHub's limit | READ `HISTORY_ACTION_PLAN.md:1050-1060` |
| GitHub refuses a file over 100 MiB | **True.** "GitHub blocks files larger than 100 MiB", with a warning from 50 MiB. Azure Repos recommends 100 MB at most | Both hosts' docs, read 2026-12-27 |
| Each roster is written whole whenever a scenario changes | **True** | READ `HistoryLedgerWriter.cs:262-264` |
| Most call sets repeat within a run | **True there.** 1,061 of 4,987 are distinct. Less so on small suites: 64% are distinct in BreakfastProvider's lines | ISSUE; RUN `composition-breakfastprovider.txt` |
| Shards can write "each set of scenarios twice, once in each order" | **Understated.** That holds for two shards. For n it is n! orders | RUN `shards.txt` |
| Fix: order the shards by their first scenario's id | **Half a fix.** It holds while the split is the same. A suite split another way writes the same scenarios in another order | READ; section 5.1 does better |
| Fix: retention, "the last N runs of each stream" | **Not a bound.** Streams are branches, and their number has none | READ `HistoryModel.cs` `Stream`; RUN `prune-branches.txt` |
| Fix: rotate to a new file past a size | Works, but keeps for ever what no reader reads, and every reader must learn to read several files | Section 4 |
| Fix: write a roster as its changes from the one before | **Smaller, at a price.** About 1 MB for the issue's rosters against 5.5 in R2's form (COMPUTED), but no released reader can rebuild one, and each needs the ones before it | Section 4 |
| Fix: write each distinct call set once per run line | Right idea. Once per ledger is smaller, and it is what R2 does | Section 5.2 |
| Fix: compress the fragment under its own name | **Breaks an older tool,** which the action's `VERSION` file pins until somebody moves it | RUN `compressed-fragment.txt` |
| Fix: a raw head shorter than 2,000 characters | **Not needed** once the raw calls go. The long heads weigh only there; the ledger keeps 120 characters of each | READ `InteractionShape.cs:85-86` |
| "As F7 and `prune` itself say, it makes the pack larger" | **Not at this size.** Measured once on a 180 KB file, and repeated since in the tool, the wiki and the plans | RUN `git-cost.txt` |

The issue does not mention that `actions/upload-artifact` zips at level 6 by default, so the 31 MB fragment is stored and downloaded
as about 1.7 MB (its own `gzip -6` figure). What it does cost is time and memory at both ends (section 2.3).

## 2. What was measured and read

### 2.1 What the ledger is made of (ISSUE, RUN)

| | The issue's, 1 suite of 4,987 | Stand-in | BreakfastProvider, 18 suites of 180 to 214 |
|---|---|---|---|
| Size, runs, days | 96.9 MB, 181, 37 | 92.6 MB, 181 | 32.5 MB, 2,729 lines, 104 |
| Roster, run and shapes lines | 47%, 44%, 9% | 45%, 44%, 11% | 3.7%, 93%, 3.1% |
| Largest members of a run line | `callSets` 61% | `callSets` 61%, `shapeSet` 12%, `shapeOrdered` 12% | `callSets` 28%, `shapeSet` 20%, `shapeOrdered` 20%, `errors` 9% |

Both shapes waste most of what they write, in different places:

- **A roster line repeats what did not change.** 216 bytes a scenario, of which the id is 19. A median of 30 scenarios change from
  one roster to the next (ISSUE), so at the suite's present size over 99% of a new roster was in the file already.
- **`callSets` repeats what the fingerprint already identifies.** `shapeSet` is the hash of a scenario's distinct calls
  (`InteractionShape.cs:505-514`), so two positions with one `shapeSet` hold one list, in this run and in every other. All 501 call
  sets in the two real ledgers hash back to their fingerprint (RUN, `smaller-lines.txt`).
- **`shapeOrdered` is read by nobody by default.** Its one reader is the `reordered` verdict (`HistoryAnalyzer.cs:760`), which only
  a run with `HistoryReordered` on asks for. No tool verb does.
- **`errors` is a list of nulls** in every run where nothing failed, and `sources` in a roster has no reader at all (READ).

### 2.2 Nothing bounds it (READ, RUN)

A reader looks back `HistoryWindow` runs of one branch, 50 by default (`HistoryLedger.cs:123-164`). Of BreakfastProvider's 30.3 MB
of run lines, 19.9 MB lie further back than that (`streams.txt`): only somebody who asks by `--run` or a larger `--window` sees them.

`kronikol history prune` is explicit and nothing calls it. It is also wrong for a ledger with branches: it keeps the last 50 runs of
each **suite** (`HistoryLedgerWriter.cs:356-367`), while readers have looked back per **branch** since #95. On a ledger where two
runs in three are of feature branches, `prune --window 50`, the issue's own workaround, left `main` with 16 earlier runs instead of
50 (RUN, `prune-branches.txt`).

### 2.3 The fragment, and the end of a run (RUN)

A shard of 2,436 scenarios and 59,078 calls, made to the issue's figures, writes a fragment of 33,354,857 bytes in 0.7 s, allocating
631 MB, and reading it back takes 1.5 s and 294 MB. Without the raw calls it is 1,909,488 bytes, written in 35 ms with 16 MB.

**Who needs raw calls.** They let a reader fingerprint a run under the consumer's `HistoryShapeTemplates` as an earlier run had them.
A run that read its ledger has already done that itself for its window (`HistoryRunContext.cs:162-163`). The probe edits the templates
four ways (none, adopted, changed, removed) and reads the next run with and without raw calls (`bridge.txt`): when the run had read
its ledger, nothing differed in any of the four. When it had not, the last three needed them. One more case was found in review: a
gate told to read **another** branch, whose runs had other templates than the run's own window. #192's Q18 accepted the cost when it
was 18 to 147 KB a fragment. Here it is 31 MB.

**What the end of a run costs.** A run also fingerprints every call under all six earlier rules Kronikol keeps, since a fragment does
not know which ledger it will meet (`HistoryRunBuilder.cs:162-176`). In rounds taken in turn, building this shard's history took 8.0 to
10.0 s, and 1.6 to 2.1 s with the current rule alone (`build.txt`). Two things make most of the difference. Each statement's head is
templated again for each rule: doing it once takes the seven rules' lines from 5.0 to 1.2 s. And rules 8 to 11 can differ from the
current one only at a call that carries a mark for them (`InteractionShape.cs:277-324`). A run with no such call needs lines for three
rules, not seven: 0.8 s.

### 2.4 The order of a run's shards (RUN, READ)

`record` folds the shards in the order of their paths (`HistoryCommand.cs:495`), and `save` puts eight random hex digits in each
artifact's name (`save.sh:16`). Folding one unchanged suite of 240 scenarios sixty times:

| Shards | 2 | 3 | 4 | 8 | 16 |
|---|---|---|---|---|---|
| Rosters written today | 2 | 6 | 24 | 59 | 60 |
| Under 5.1's order | 1 | 1 | 1 | 1 | 1 |

**It is not only size.** The suite is the test assembly's name by default (`RunSuite.cs`), so the legs of a matrix are folded as shards
that hold the same scenarios. Each scenario then has two positions, and which leg is at the first depends on the order. In the probe, a
scenario that passed on one leg and failed on the other in both runs read `broke` at one position and `fixed` at the other, because the
artifacts had sorted the other way. That is what `query history` says of the run. Where the paths sort alike every time the reading is
right today: two target frameworks or two browsers in one job, or a `name` given to each `save`. A new order must keep those right.

### 2.5 Raw text reaches the ledger (RUN)

A statement-shaped call is keyed by its first line, cut at 2,000 characters, with every quoted value replaced by a marker
(`InteractionShape.cs:182-216`, `:493-502`). A value the cut leaves open has no closing quote, so the pattern does not match it and
its text stays, up to about 100 characters of it:

```
under the cut:    Api>Disk Write /w {"path":"{v}","text":"{v}"} -
past the cut:     Api>Disk Write /w {"path":"{v}","text":"alpha alpha alpha alpha alpha alpha ...
over two lines:   Api>Disk Write /w INSERT INTO notes (id, body) VALUES ({n}, 'alpha one, -
```

The third needs no long value: a literal that spans lines is open at the end of the first. Two things follow. Another value there reads
as another call, which is a false `behaviour-changed` and a new line in the ledger. And the text is committed to the data branch, where
the wiki says "The ledger never holds a request or response body". The issue's shard has 5,365 heads cut at 2,000 characters. Neither
real ledger measured here holds such a line: BreakfastProvider's SQL is parameterised.

A user action is a second way in, found by the #221 session and checked here. Its label (`Navigate to https://app.example/orders/4711`,
from an ingested Playwright capture) is written as the call's method, which nothing templates. So the order's number reads as a
changed call on each run, and a token in the address is written out. Diagram markers are left out of the fingerprint and user actions
are not (`InteractionShape.cs:352`), though elsewhere a user action is no call (`InternalFlowSegmentBuilder.cs:811`).

### 2.6 Reading and recording (RUN)

| | Today | Prototype |
|---|---|---|
| A test run's read of the 92.6 MB stand-in, two rounds | 3.5 and 7.0 s, 437 MB peak | 0.8 and 2.3 s, 106 to 119 MB: R2's form, by today's reader, which skips 1.4 MB of new lines R2's will take in |
| The same of BreakfastProvider's 32.5 MB | 1.5 and 4.5 s, 151 MB | 0.9 and 2.1 s, 83 MB |
| `record`, two shards, onto the 92.6 MB stand-in | 12.4 s, 1,401 MB peak | |
| `record`, one run of 18 suites, onto BreakfastProvider's | 12.8 s, 352 MB peak | 1.5 s, 65 MB, from one read, and the same 18 lines byte for byte |
| Cutting the 92.6 MB stand-in to a size | 5.6 s, 1,299 MB (`prune --window 50`) | 1.6 s, 103 MB (5.3's one pass) |

`record` reads the whole ledger once (`HistoryCommand.cs:313`) and then up to three times for each suite (`:541`, `:396`, and the
append). `HISTORY_ACTION_PLAN.md` F6 found two of those; #190 and #192 added the others.

### 2.7 A rewrite in place can lose the file (READ, RUN)

`prune`, `compact` and the retry's `Amend` empty the ledger and write it again (`HistoryLedgerWriter.cs:184-185`, `:401-402`). A
process killed between the two leaves an empty or torn file. A rename over it would have no such moment, but Windows refuses one
while the writer holds the ledger, even with delete sharing (`replace-windows.txt`), and letting go first would let another writer in.

### 2.8 What dropping lines costs the data branch (RUN)

At 45 MB, over three records that add 1.1 MB each, a push sent 30, 43 and 45 KB with nothing dropped, 30, 43 and 45 KB with the oldest
runs dropped whenever the file was over the size, and 30, 43 and 43 KB when it was cut to 80% at once (`git-cost.txt`). In R2's form a
record adds 0.14 MB and a push sends 14 to 22 KB. Cutting at every one of five records cost 1% more. Writing the whole stand-in in R2's
form, once, sends 0.2 MB. The "55% larger" in `CROSS_RUN_HISTORY_PLAN.md` 5.10 was 0.69 against 0.45 MB for 400 commits of a 180 KB
file. It says nothing about files this size.

## 3. Root cause

**The ledger is a log used as a window.** Its design chose an append-only file so that a killed run loses at most its own line, and
bounded only what is *parsed*: "bounding the window is a read-side concern, not a storage one" (`CROSS_RUN_HISTORY_PLAN.md` 3.1).
That was sized on 228 KB for fifty runs of two hundred scenarios (`HistoryFormat.cs:11-14`), where storage could not matter. Two
things grew it past that. Suites did, 25 times. And later releases put more in the files (call lists in 3.17.0, bridges in 5.13.0,
raw calls in 5.17.0), the last weighed on a consumer's suites of about two hundred scenarios.

**The design interned whole lists, so one change writes the list again.** A roster and a shapes line are keyed by the hash of
everything in them. That is right for `merge=union`, which needs keys that come from content, but it makes the unit of sharing the
whole suite. Interning what does not change on its own, a scenario by its id, a call by its hash and a call set by its fingerprint,
keeps the content keys and pays only for what is new.

So a bound alone would not do. At today's line sizes 50 runs of the issue's suite are 49.5 MB, so a 50 MB limit would start cutting
its window as soon as it grew. Smaller lines alone would not do either: they move the day, not the direction.

## 4. What was compared

| | Option | Verdict |
|---|---|---|
| A | **Hold the ledger to a size, dropping first what no reader looks at** (R3) | **Chosen.** The only option that is a bound. One file, one rule |
| B | **Write a scenario, a call and a call set once, under format version 1** (R2) | **Chosen.** 6.4 times smaller on the stand-in, and old readers keep their verdicts |
| C | The same under format version 2, with rosters split into parts | About a third smaller again on the stand-in (COMPUTED: rosters 4.5 to about 1 MB, a run line a sixth less), but every older reader refuses the file: no history in the report, and a gate that exits 1. Not worth it |
| D | Rosters as changes from the one before (the issue's) | Smaller than B by about as much as C is, and it needs C's version bump: a released reader takes a roster without all its ids for damage, and drops every run that names it. Each roster also needs the chain before it, so pruning means rebuilding, and a union merge can put a link on the other side |
| E | The last N runs of each branch | Not a bound (section 1). It is R3's second step |
| F | Rotate to a new file at a size (the issue's) | A bound on each file, not on the branch. Every reader, the read step and `record` must learn several files, to keep runs no reader looks back to. Those are in git history already |
| G | A read window beside the ledger (Q3 (d)) | Bounds what lanes fetch. The ledger still hits the limit. After R2 and R3 the whole ledger is about the size the window would have been, so it is no longer needed |
| H | Compress the ledger, whole or by line | Whole: no appends, no `merge=union`. Either way git cannot delta it, so each record adds the full compressed size, 4 to 10 MB here, in place of 45 KB |
| I | Git LFS | Lifts the limit, but stores every version whole (GitHub's own example: a 1-byte change to a 500 MB file stores another 500 MB). At 50 MB a version, the 10 GiB of the Free and Pro plans lasts about 200 records |
| J | One file a suite | Helps a repository of many suites read less. Nothing for one large suite, which is what #246 has. The read step runs before the tests and does not know the suite |
| K | **Prune from the action's script, with the tool there is** (R0) | **Chosen as the first step.** No release needed. It thins `main` on a ledger with branches (2.2), so it acts only where the alternative is a refused push |

For the fragment: compressing it under its name breaks older tools. A new name means changing the save action, `record`'s search and
every consumer's globs, and so does a file of their own for the raw calls. None of them saves transfer, since the artifact is
zipped. Not writing what nobody reads does all of it.

## 5. The design

### 5.0 R0, no bump: a guard in the action

After `history record`, `record.sh` looks at the ledger's size. Past 95 MiB it runs `history prune --window 50`, and halves the window
until the file is under. It prunes **a copy**, and takes it over only when `prune` succeeded and left something: every released `prune`
empties the file before it writes it (2.7), and a guard that ignored a dead one would push an empty ledger. After the push it says what
stays and which commit holds the rest. The warning that starts at `warn-ledger-mb` now says that GitHub refuses the file at 100 MiB,
and how many bytes are left. No input is added, because R3 replaces this. The lines are in `scripts/r0-guard.sh.txt` and
`r0-after-push.sh.txt`.

Tried through `record.sh` against an origin whose hook refuses the file past a size, as GitHub does (`refusal.txt`). Today's script says
"1 run(s) recorded", is refused and exits 1. With the guard the same run is pushed, and `verify` finds nothing wrong with the result.
With a `prune` that empties its file and dies, the branch keeps its ledger and the step fails as today. At the issue's size the prune
takes 4 to 6 s and 1.3 GB.

Until R3 it has the faults a `prune` by hand has: it shortens `main` on a ledger with branches (2.2), a dropped run recorded again comes
back as the newest, and an old report is read against later runs (5.3). Against a ledger that takes no more runs at all, that is a fair trade.

It is a change to the CI template alone, so it needs no version (`CLAUDE.md`), and goes under `[Unreleased]`. A consumer gets it from
`main`, by copying the folder, or at the next tag. Facts, beside `HistoryActionRecordTests`' own: a ledger past the limit records again
(red today at "refused the push"); one under it is left alone; the window halves when 50 runs do not fit; a dead `prune` changes nothing
on the branch; the message names the commit, and says something else on a branch's first record.

### 5.1 R1, a patch: write what can be used, and fold in one order

**a. Raw calls only where they can be needed (Q1).** `HistoryRunContext.Create` passes them to the fragment only when the run read
no ledger and has `HistoryShapeTemplates`. "Read a ledger" means the read's outcome was `Read`: a path with no file yet gives an
empty ledger that is not null (`HistoryRunContext.cs:119-125`), and such a run knows nothing of any earlier one.

So that no reader misses them, a run that read its ledger bridges **every pair of rule version and templates that any line of its suite was
made under**, on any branch and not only in its own window, a line with no templates counting as a pair too. The pairs are few, and
`shapeVersion` and `shapeRules` stand on the line to be found by a search, since a JSON string cannot hold their quotes unescaped. Pairs,
and not each set of templates under every kept version as `WithWindowRules` does now: with three earlier sets the stand-in's fragment is
20 MB and 21 s in the making that way, and 4.6 MB and 3 s this way (`templates.txt`). What is left to lose: a run that read no ledger, in
a suite that has just taken its **last** template away, reads no behaviour verdict once. So does an edit of the templates in a run that
read some other ledger than it is recorded in.

**b. Every kept rule is still bridged, for the price of the ones that differ.** Leaving out the rules the window lacks was tried on
paper and is wrong. Two shards of one run on two Kronikol versions fold under the older rule through the newer shard's bridge
(`HistoryBridges.cs:142-150`). Without it the run records no fingerprints, and `HistoryBridgeTests.cs:367` pins that a fragment always
carries it. Instead: under the run's own templates, a rule from 8 to 11 is an empty bridge, with nothing templated, when no call of the
run carries a mark for it (under other templates it is not empty, and is worked out). And each statement's head is templated once for one
build, in a cache keyed by the head and the consumer's rules.

**c. One order for a folded run.** One fragment keeps its own order, which is its report's, so a suite that moves from one process to
shards still writes one more roster, once. From two fragments up:

1. Positions sort by feature, then name, then stable id, ordinally. An id's feature and name are the least among its holders. So the
   roster depends on which scenarios ran, not on the artifacts' names or on how the suite was split.
2. The holders of one id come by fragment, and a fragment that holds an id twice keeps its own order for it. The fragments go by
   **place**, then by **host**. Those that tie on both are ordered, for that id, by what they recorded there, cell by cell: a pass, a
   failure, then no verdict; then `shapeSet`, `shapeOrdered`, calls, duration, attempt and error text. What tied fragments call the id is
   ordered by itself, so two that name it differently do not rewrite the roster each run.
3. Within one run, what the fold takes from the first fragment (the URL, the commit, a threshold) comes from the first in that same
   order. The runs themselves keep today's order among each other, so two attempts recorded together are appended first to last.
4. `HistoryFoldedRun` gets an internal `Positions`: where each position of each fragment went. #231's merge needs it.

**Place** is where the fragment was found: its whole path, as today, without the `-<attempt>-<hex>` that `save` adds. It comes first because
today's order is the path's, so every pair of legs whose paths tell them apart keeps the positions it has: two frameworks or browsers in
one job, a `name` given to each `save`, the wiki's recipe with its `strategy.job-index`, several folders given to `record`. It is not
written anywhere. **Host** is a new top-level member of the fragment, beside `partialThreshold`: the runtime's major and minor version, the
operating system and the architecture (`net10.0 linux x64`). Older readers pass over it. It tells apart the legs a matrix makes under one
job's name. The content rule is for what is left. `HistoryFold.Attempts` carries both through, or a leg with a kept retry would sort
differently in that run alone. Over 40 readings of 300 scenarios on two legs (`legs.txt`):

| Holders ordered | Said `broke` | Of the 62 that were | False |
|---|---|---|---|
| By the leg they are from | 62 | 62 | 0 |
| By content alone | 59 | 37 | 22 |
| As today in a matrix, by artifact name | 146 | 45 | 101 |

A ledger already holding runs folded in random order keeps them for up to 50 runs, and with them some false `flaky`. And an order
cannot fix how one leg's **own** report reads such a ledger, which is wrong today in a plainer way (Q9).

**d. Small things.** An internal `HistoryFragment.Read(path)` reads a fragment from its bytes, for the three places that parse one from a
string twice its size. The doc comment at `HistoryModel.cs:462` names the readers.

Tests, each red on 5.35.2 unless marked:

| Fact | What it holds |
|---|---|
| `A_run_that_read_its_ledger_writes_no_raw_calls`, `A_run_with_no_templates_writes_none` | Also with an edit of the templates in the window |
| `A_run_with_no_ledger_and_templates_still_writes_them` | Green before. Also for a ledger path with no file yet |
| `An_edit_of_the_templates_is_read_across` | Green before, and it must stay so without raw calls: the probe's four cases, and `gate --branch` against a branch outside the window whose runs had others, or none, through `record`, `gate`, `import` and `query history` |
| `A_rule_no_call_is_marked_for_costs_no_templating` | A count of heads templated; and every kept rule's lines the same with the cache, with and without consumer rules |
| `Shards_on_two_versions_still_fold_under_the_older_rule` | Green before |
| `Shards_fold_to_one_roster_whatever_order_they_come_in`, `Shards_fold_to_one_roster_whatever_the_split` | 2 to 16 shards, shuffled; whole lines compared, not only hashes |
| `A_scenario_on_two_legs_keeps_its_place` | By place, with several inputs too; by host in one place; by content with neither; a leg with a kept retry; look-alike rows within a leg. The example of 2.4 reads as unchanged |
| `The_fold_says_where_each_position_went` | `Positions`, one fragment included, look-alike rows and a second attempt too |

Mutations: drop each condition of (a); look for pairs in the window only; leave out the lines with no templates; bridge a marked rule, or
another set of templates, as empty; leave the consumer's rules out of the cache's key; remove each sort key in turn; host before place; keep
the hex in the place; sort a fragment's own rows; sort fragments across runs.

Bump: a patch. Nothing new to call, and `host` is a member readers pass over.

### 5.2 R2, a minor: a line says only what its run adds

```jsonc
{"t":"scenarios","ids":["0f3a…"],"names":["…"],"features":["…"],"sources":["…"]}
{"t":"roster","hash":"…","suite":"…","ids":["0f3a…","…"]}
{"t":"sets","calls":{"5e0c91aa":"Orders>Database Read /orders 200","…":"…"},"sets":{"a1b2c3d4":["5e0c91aa","…"]}}
{"t":"run", …,"results":"PPF…","durations":[…],"calls":[…],"shapeSet":["a1b2c3d4","…"],"deps":[…]}
```

- **`scenarios`** describes each scenario once, and again only when its name or feature changes. A **roster** is its hash, its suite and
  its ids, with `slots` only when one is not 0. The hash is computed as now.
- **`sets`** holds what the ledger did not know: each new call line under its hash, and each new set fingerprint with the hashes of its
  calls. Both keys are the first eight hex digits of SHA-256 over what they stand for, as `shapeSet` is now, so `verify` can prove
  every entry, a union merge cannot confuse two, and an entry can go without renumbering another. The first draft pointed at calls by
  their place in the line. That repeated the text in every line, 3.2 MB of the stand-in against 0.5 MB, and left no way to take one out.
- **A run line** leaves out `callSets` and `shapes`; `errors` and `errorText` when the line has no error (a pass on retry keeps the one
  it recovered from); `attempts` when none is known; and `shapeOrdered` unless the run asked for `reordered`, which its fragment then
  says. A bridge leaves out the same.
- **"Did not know" means not in a `sets` line, and for a name not in the run's own roster line either.** The calls only an older line
  says do not count, since that line can be dropped. A roster line that names its scenarios stays for as long as a run has that roster, so
  its names do. The first record after the upgrade then writes the suite's sets once: 0.35 MB for the issue's.

On the stand-in the last run line goes from 471,591 to 98,931 bytes, the last roster from 885,218 to 94,838, and a window of 50 runs
from 41.3 to 7.5 MB. The lines were written by Kronikol's own JSON writer, whose escapes a converter in another language gets wrong by
a megabyte, and read back by a script that shares no code with it (`smaller-lines.txt`). Every run of the three ledgers said the same but
for `shapeOrdered`, and 240 old ones gained calls they had never named, because a later run with the same fingerprint did.

**The format version stays 1 (Q5).** Everything left out is optional to every released reader: `slots` are numbered from the ids
(since 3.9.0), and `names`, `attempts`, `errors`, `callSets`, `shapes` and `shapeOrdered` read as absent (`HistoryJson.cs:645-747`).
Kinds they do not know are read past (since 5.17.0) or counted as damaged lines (before). What was run is in section 6.

**Which suites get them.** A suite's own library reads its lines at the end of each run, so the writer looks at the Kronikol that
recorded the run (`generator`, on every line since 5.17.0). Every shard on R2 or later: the smaller lines. Otherwise, or with none
named, today's. The rule is per suite, so one ledger can hold both. `generator` names the newest shard's, so the line of a run whose shards
were on different versions names the oldest's too (`oldestGenerator`).

**A line the smaller form cannot hold exactly is written whole:** a roster where one id has two names (two legs that name it apart),
and a run with a fingerprint, or a call, whose hash the ledger already holds for something else. The hashes are 32 bits, so that will
happen to somebody.

**Reading.** A line that names things speaks for itself: a roster keeps the names it gives, and a run line's own `callSets` come before any
look-up. A name that is blank, on a smaller line or where an older tool's rewrite left it so, is the last one a `scenarios` line gives the id.
(The first build took the last name the file gave an id anywhere, a whole roster's too. Section 13 says what the review found wrong with it.) A
run whose title changed describes the scenario and writes its roster line again behind that, so the last roster line of a hash, which is the one a
reader takes, never names it the old way. A public `HistoryLedger.CallsOf(shapeSet)` answers where a call set is
looked up by index today (`HistoryAnalyzer.cs:338`, `:377`, `QueryCommand.History.cs:792`, `HistoryLedgerWriter.cs:154`). It is public
because `HistoryRun.CallSets` and `HistoryLedger.Shapes`, which are, have nothing to say of a line in the smaller form.

**Writing an old line smaller** (`compact`, and R3's first step) drops its `shapeOrdered` only when a run of the suite recorded by R2 or
later says that nobody asked for it and none says that somebody did, on whatever branch. Before that nobody knows whether the suite reads
reorders, and dropping it would cost one verdict. (The first build asked the suite's newest run. A pull request opened before the
option was turned on then spoke for the branch it was turned on on.)

**`verify`** checks that every id has a description, every fingerprint its calls, and every entry its hash. It asks for the calls only
on a line recorded by R2 or later: lines from before 3.17.0 have fingerprints whose calls nobody recorded. Where entries are missing it
says that a `prune` or `compact` by a Kronikol older than 5.17.0 takes them out (section 6). **`prune`** takes out what no kept run
uses, entry by entry. **`compact`** does that and writes every line a suite may have in the smaller form: "rewrite in the current format"
is already what it promises. A scenario then has one title in every run of the suite, so it is the one its newest run gives it. **`doctor`** says how
many runs are still in the larger form when `compact` would shrink them.

Tests:

| Fact | What it holds |
|---|---|
| `A_run_writes_only_the_scenarios_and_calls_the_ledger_did_not_have` | The lines added by a second run with one scenario renamed and one call changed; and that a whole line's do not count as had |
| `A_suite_on_an_older_Kronikol_gets_the_lines_it_names_things_from` | Older, unnamed, and mixed shards |
| `Both_forms_give_the_same_readings` | Verdicts, evidence, names and calls, over the replay fixtures and a ledger that mixes them |
| `A_title_changed_on_a_ledger_of_whole_lines_reads_as_today_s` | The reading, not only the lines |
| `What_an_older_reader_requires_is_on_every_line` | The members 5.35.2's parser throws without |
| `A_line_that_cannot_be_said_smaller_is_written_whole_and_read_as_it_says` | Two names for one id; one hash for two sets, and for two calls; the reading of each, not only the line |
| `A_reordered_reading_keeps_what_it_needs` | `HistoryReordered` on, in process, through a fragment, and across a `compact` of old lines |
| `A_ledger_an_older_tool_pruned_still_names_its_scenarios`, `Verify_names_what_took_the_entries_out` | Blank names in the roster; the new lines gone |
| `Verify_finds_a_missing_scenario_a_missing_set_and_an_entry_that_is_not_its_hash` | One finding each, and none for a line from before 3.17.0 |
| `Prune_drops_what_only_dropped_runs_used`, `Compact_writes_the_smaller_form_and_loses_no_reading` | Sizes and readings |
| `A_retry_amends_a_line_in_the_smaller_form`, `Two_branches_that_both_added_a_set_merge` | `Amend`; the same entry twice under a union merge |

Mutations: write whole always and smaller always; skip a changed name; let a roster's name win over a later one; trust a hash without
comparing what it holds; drop the hash check in `verify`; keep an unused entry in a prune; take the newest shard's version where the
oldest decides; drop `shapeOrdered` whoever asked.

Bump: a minor. `HistoryLineKind` is public and gains two values, and `CallsOf` is new. A script of a consumer's that reads `names` off a
roster line stops finding them, so the changelog says so.

### 5.3 R3, a minor: the ledger holds a size

**The tool.** `kronikol history record … --max-size 50MB [--window N] [--keep-branch NAME]…`, and the same on `prune`. When the ledger
with the new lines is over the size, `record` does these in order and stops as soon as it fits:

1. Write the lines still in the larger form in the smaller one, for the suites that may have it (5.2).
2. Drop runs that are not among the newest 51 of their suite and branch, oldest first (`--window` sets another number). The next run
   looks back to 50 of those, and the newest one's own report, read again, to the 50 before it.
3. Drop whole branches, in every suite, the one longest without a run first. Never the branch just recorded, the one it was read
   against (a pull request's target), one named by `--keep-branch`, nor the branch any suite has most runs of (of two with as many, the
   one that ran last, since a finished release branch and a live trunk both stand at 51 once cut). So one service does not lose its
   `develop` to another's `main` in a ledger they share, nor a suite its `develop` because it ran once on `main`.
4. Drop the oldest run of whichever suite and branch **weighs** the most, again and again. The newest run of each stays, whatever its
   size.

A roster goes with the last run that names it, and an entry of a `scenarios` or `sets` line with the last run that uses it, so what a
run's going frees is counted exactly. Every other line that stays keeps its bytes and its order.

The prototype and its reviews found four ways to get this wrong, and each gets a fact. Judging step 3 by suite and branch together
dropped 11 of BreakfastProvider's 18 suites whole, because the suites of one run are recorded one after another. Keeping a suite's
busiest branch only where it had no run of the named one lost 918 runs of `develop` to one run each on `main`. Weighing `sets` lines
whole cut a `main` to 36 runs that now keeps its 51. And counting runs in step 4 instead of weighing them took 246, leaving 18 small
suites 38 each, to make the room that 23 runs of the one large suite beside them make.

| Held to | From | Runs left | Which went | Time, peak |
|---|---|---|---|---|
| 50 MB | stand-in, 92.6 MB | 69 of 181 | 112 past the window (step 1 left out) | 1.6 s, 103 MB |
| 15 MB | BreakfastProvider, 32.5 MB | 1,257 of 2,729 | 1,472 past the window | 1.6 s, 90 MB |
| 5 MB | BreakfastProvider | 386, all 18 suites, 18 to 30 each | 1,811 past the window, then 532 inside it | 1.2 s, 83 MB |
| 8 MB | 61 runs of `main` among 35 branches, R2's form, 14.4 MB | 66: 51 of `main`, 15 of the newest branches | 10 past the window, 105 of idle branches | 1.3 s, 97 MB |
| 10 MB | one large suite beside 18 small, R2's form, 28.4 MB | 946: 28 of the large, 51 of each small | 1,941 past the window, 23 inside it | 2.0 s, 130 MB |
| 12 MB | two services in one ledger, `main` and `develop`, 28.4 MB | 966: both trunks | 1,941 past the window, 3 inside it | 1.6 s, 135 MB |

**What a cut changes, said plainly.** Cut to exactly 51 runs a suite, the newest run's 3,732 lines of readings were the same, all of
them. The two runs before it, read again, had 49 and 48 runs behind them in place of 50, and said so in their counts (`limit.txt`).
`query history --run` no longer finds a dropped run, and a `--window` over 50 sees what is there. That is the price of steps 2 and 3,
and the changelog and the wiki say it. A limit that is not pressed drops nothing: `record` stops as soon as the file fits.

**A dropped run must not come back as the newest.** `record` finds a duplicate among the lines there are (`HistoryLedgerWriter.cs:252`).
A `history` job re-run for a run whose line is gone would append it again: tried with a run of 28 October, it became the suite's last run
(`recorded-again.txt`), and the next run would be read against it. The action's README calls re-running that job safe. So a cut writes down
what it dropped: one line, `{"t":"dropped","ids":[…]}`, the ids of the newest 1,000 runs that left, about 20 KB, and `record` and `import`
refuse those and say so, where the suite and branch hold a run that ended no earlier. (The first build refused them for whichever suite. But the
list is of runs, and a run's suites are recorded one by one: with its branch gone whole, a suite that had never been recorded was refused for what another
had lost.) Older tools skip the line, and those from 5.17.0 keep it. A rule without the list was tried in review and does
not hold: "older than every run kept, once the branch holds 51" fails after step 3 or 4, and a clock set ahead would refuse every later run.

**A report older than what the ledger keeps.** A run is read against the runs before its own line. With that line gone, the reader
takes every line for its past (`HistoryLedger.cs:133-135`). A run of 14 November read against a ledger that starts on 29 November
says "3531 absent (against 50 earlier runs on main)", all of them later (`older-report.txt`). Today's `prune` does this already. The
rule: where the ledger holds no line for a run, and every run of the window it would be read against ended after it did, it is read
against none, and the reading says so. It belongs in the analysis and not in `PriorRuns`, which `import` also asks when it back-fills old
reports. An id on the `dropped` line says it outright. `RUN_IDENTITY_PLAN.md` 5.4 (#230) carries it. If this plan goes first, R3 brings
it: R3 does not ship without it.

**One pass.** `record` reads the ledger once per invocation, and holds its lock from that read to the write, as `prune` holds it now. The
scan takes from each line what says whose it is and what it names, parses only what the fold needs (the last full run and its roster),
and writes once: 54 of BreakfastProvider's 2,822 lines for 18 suites (`record-prune.txt`). This closes `HISTORY_ACTION_PLAN.md` F6. A
run that only appends still only appends. `import` uses the same state from run to run.

**`prune` and `compact` keep a window per branch,** as readers do, and the note that pruning makes the repository larger goes. That comes
here and not in R1, because on a ledger with many branches it makes `prune --window` drop less (11 runs, not 131, in 2.2's case), so
`--max-size` has to be there beside it.

**A rewrite that is cut short leaves the ledger behind.** The new text goes to `history.jsonl.new` and to disk first, then over the
ledger, then the copy goes. A killed rewrite leaves a whole copy beside a torn ledger. While one is there, `prune`, `compact` and `record`
refuse to write, or `compact`, which `verify` advises for a damaged file, would replace the good copy. They and `doctor` name it and say how
to put it back. `Amend` writes from the amended line on, not from the top.

**What `record` says.** The line the action parses (`N run(s) recorded, …`) keeps its beginning. After it, for example:

```
held to 50 MB: 41 line(s) written smaller, 3 run(s) more than 50 back on their branch dropped, 47.9 MB now
```

When step 4 ran, it adds which window it shortened and to how many runs. Without `--max-size`, `record` says from 50 MB on that
GitHub refuses a file over 100 MiB and names the option (Q3).

**The action.** `record` gets `max-ledger-mb`, `'50'` by default, `0` to never drop (Q2). It passes the default branch of the
repository the workflow runs in as `--keep-branch`: from the event, or else from the remote, which `record.sh:74` already asks. The
remote's answer counts only when the ledger is in that same repository, since `repository` can name a central one. What was dropped goes
in the job summary with the commit that still holds it, and in a new output, `dropped`. R0's guard goes.

An older tool, pinned with `version`, does not know the option: the script asks its usage first, records without the limit, keeps R0's
guard for that case, and says so in a notice. `warn-ledger-mb` stays, for `max-ledger-mb: 0` and for a ledger one run cannot fit in.

**Off CI.** A test run never drops lines (Q4): nothing rewrites the ledger wholesale during a run, by design. From 50 MB it records
a diagnostic, `HistoryLedgerLarge`, with the command.

Tests, beyond one fact for each step above:

| Fact | What it holds |
|---|---|
| `The_newest_run_reads_the_same_after_a_cut_to_its_window` | Every line of its reading, on the replay fixtures, and the next run's |
| `The_suites_of_one_run_are_not_idle_branches`, `What_a_run_frees_is_counted_to_the_entry`, `A_large_suite_makes_its_own_room` | Three of the mistakes above; the size counted is the size written |
| `Every_suites_trunk_and_a_pull_requests_target_stay`, `The_newest_run_always_stays` | Two services in one ledger; a trunk whose suite ran once on `main`; one beside a finished release branch; a run that alone is over the size |
| `A_dropped_run_recorded_again_is_refused` | After each of steps 2, 3 and 4; and one never recorded is not, however old or whatever its clock said |
| `A_report_older_than_the_ledger_has_no_past_in_it` | After a cut, after a `prune`, and in a ledger started later (#230) |
| `Record_reads_the_ledger_once_however_many_suites` | The reader's counter, 18 suites; the lines added are those of a record suite by suite |
| `Two_records_at_once_lose_nothing` | The lock held from the read to the write |
| `A_rewrite_cut_short_leaves_a_whole_copy_and_doctor_says_so` | A write that throws halfway; then each command that would write over the copy |
| `Prune_keeps_the_window_of_each_branch` | `main` keeps its 50 beside busy branches |
| `A_ledger_past_the_hosts_limit_records_again`, `An_older_tool_records_with_the_guard_and_says_so`, `The_summary_names_the_commit_that_holds_what_was_dropped`, `The_branch_kept_is_the_code_repositorys` | The action, against an origin that refuses the file |

`history-action.yml` gains a leg with a `max-ledger-mb` small enough to bite on github.com itself.

Bump: a minor, if Q2 is answered as recommended. Three options, an input, an output and a diagnostic kind.

### 5.4 R4, a patch: nothing a test sent in a call's line

*(Rewritten 2026-12-29, as built. What was planned closed the value a statement's cut leaves open, and no more. An outside review ran 147
statements of every dialect through that build: 87 still wrote what was sent, rule 12 writes it in 119, and a long value still read as another
call than a short one. Rule 13 was not out yet, so it was made right instead of being followed by a 14. A second review of that found fifteen
more, among them names read as values where rule 12 had read them right; what it changed is in here too.)*

Rule 13 changes three things.

- **A statement is read whole, by its dialect** (`StatementReading.cs`). Rules 6 to 12 cut the first line at 2,000 characters and then looked for
  closed quotes with two patterns that know one dialect. One apostrophe in a name, a comment or an escape put every value behind it out of step.
  Rule 13 goes over the statement once. The call's category says what ends a value there and what is one, each value becomes a marker, and what
  stands behind it is read on. So the key is the same however long a value is and whatever line it ends on. How many values an `IN` list or an array
  holds, a number's sign and its spelling (`5E0`) are what was sent too, as in a document since rule 6: a list is each run of one kind once, and MongoDB's `{ "$oid": ".." }` is a kind. The key is
  still made from the first line, the first that has text, and still 120 characters of it once templated.
- **What is not a statement is not taken for one.** A Redis command's content is the value it wrote, so it is `{v}`, a number however it is written
  `{n}`, and a hash's is its fields. It is a document only where it is JSON to its end or to where the capture cut it: a line of a log can open like one.
  A document with a field of its own called `query` is a document. That is told by its database, by a label that says it was stored, and by the fields
  beside it. A label is the operation and what it is done to, without the filter, the id or the arguments some trackers put behind it. A fraction is a
  number like any other.
- **A user action is no call,** as elsewhere in Kronikol. Its label is free text (`Fill "john"`), and a click that changed is the test changing, not
  the service. The pair (`User>web`) stays among the dependencies.

| Category | Values | Names | Comments |
|---|---|---|---|
| SQL Server | `'a''b'` | `[a]]b]`, `"a"` | `--`, `/* */` nested |
| PostgreSQL | `'a''b'`, `E'a\'b'`, `$x$a$x$` but not the code behind `DO`, or behind `AS` in a `CREATE` | `"a"`, wherever it stands | the same |
| MySQL | `'a\'b'`, `"a\"b"` | `` `a` `` | `#`, `--` before a space, `/* */` |
| SQLite | `'a''b'` | `"a"`, `[a]`, `` `a` `` | `--`, `/* */` |
| Oracle | `'a''b'`, `q'[a'b]'` | `"a"`, wherever it stands | `--`, `/* */` |
| ClickHouse | `'a\'b'`, `$x$a$x$`, what stands behind `FORMAT x` in an `INSERT` | `` `a` ``, `"a"`, wherever it stands | `--`, `#` before a space, `/* */` nested |
| BigQuery, Spanner | `'a\'b'`, `"a\"b"`, both tripled | `` `a` `` | `#`, `--`, `/* */` |
| Cosmos DB | `'a\'b'`, `"a\"b"`, `true` | `["a"]` behind a name, and the fields of an object (`{"a": root["a"]}`) | `--`, `/* */` |
| Elasticsearch's ES\|QL and EQL | `"a\"b"`, tripled too | `` `a` ``, `FROM "a"` | `/* */` |
| Any other, `SQL` and `Database` among them | `'a''b'`, `E'a\'b'`, `$x$a$x$`, `q'[a'b]'` | `"a"`, `` `a` ``, `[a]` where the first quote in it stands behind a word | `--`, `/* */` nested |

**Where a dialect has names in double quotes** such a string is still a value where something is compared with it, as under rule 12, and also in an `IN`
or a `VALUES` list, as the argument of a procedure and behind a colon in braces. In PostgreSQL, Oracle and ClickHouse it is a name even there. `0x…` is `{bin}`.

**The statement can say more than its category.** A table in double quotes says that they hold names, as under MySQL's `ANSI_QUOTES` and in Spanner's
PostgreSQL dialect. Where the category names no dialect, as EF Core's and Dapper's does not, a name in backticks says that the statement is MySQL's, and
whether a backslash escapes a quote is asked of the statement as a whole: of the two readings the one holds in which every string ends and none
runs into a word.

**In a comment** nothing is a value but a string behind a `=`: a library that tags the calls it makes writes others into each
(`/*traceparent='00-…',tracestate='…'*/`). **A `SET`** in front of a statement needs no semicolon: `SET NOCOUNT ON` ends where a word opens a statement.

**Where rule 12 read right, nothing moves**, but for a list of more than one value and a number with a sign or a fraction. The pass knows the places where
the two can differ. Only for those are both keys made and compared, and a raw call carries `head13` where they are not the same. Where rule 12's line can
hold text the two are compared as whole lines and not as keys, since one of the consumer's patterns can shorten a line and bring in what stood behind
the cut.

`InteractionShape.Version` becomes 13 and 12 joins the kept rules, so a window that holds both is compared through a bridge and no
run goes quiet, as at every move since 5.13.0.

- **The bridge must not carry the text on.** A run bridged to rule 12 would write rule 12's own lines, text and all, for as long as the window
  holds such a run. So where naming them would tell what was sent, a bridge has fingerprints and names no calls. None at all, not all but those: a
  tool before 5.38.0 reads a position left out as a scenario that made no calls. It is asked of the key and under the patterns in use, so a value behind
  the 120th character costs no names. Where the bridge's fingerprint is the run's own, the run's calls stand
  for it, so the first run after the move still names what changed in every scenario the rules read alike.
- **Nor is a report to repeat an older run's line.** What a scenario no longer does is named by the run before it, which wrote it by its own rule. In
  the first run after the move such a line is shown where it is a path alone or a statement without a quote in it, and the others are counted. So are the
  calls of this run that an older one made, which the ledger has in the older rule's words.
- **What only a bridge names leaves with the last run of its rule.** The later runs of the window bridge to rule 12 by the fingerprint that names
  its calls, and would have kept them in the file for a window more.
- **`merge --history` bridges to 12 too.** A merge makes its run from data files, which hold what 12 read, so it no longer says "compared from
  the next run" until the packages have moved as well. The older rules recorded what no data file has.
- **A count is compared under one rule or not at all.** 13 counts a user action for none, and with runs of 11, 12 and 13 in one window that read as
  calls made fewer times. A run that does not reach the rule the most of the others share is left out of the count. What `query history` shows of the
  run before is shown in this run's terms.
- **A run of two versions names its newest Kronikol and its oldest,** whichever shard ended last. It named the last one's, and `verify` took a run whose
  older shard ended last for one that had lost its calls.

What is already committed stays until its line leaves the file, and in the branch's git history after that. A tool or a shard on an older Kronikol
writes as it always did. The changelog says so.

The key is shared with the component diagram, the call graph, the background calls table, the warm-up marks, `diff`'s pairing and the
query engine's `route` (`CallPairing.cs:105`, `ReportGenerator.cs:5219`), so two of their rows that differed in a value alone are one there too.
The Java port has no such key.

Facts: `StatementReadingTests` has a table of statements by dialect, a value of every length around the cut, pairs that are one call and pairs that are two, and
random statements and documents whose key is known from how they were made and not from the code; `SentTextTests` searches the ledger, the fragment and the evidence for what was sent,
under rule 13 and under a bridge to 12 and to 7. Every rule from 6 to 12 gives the fingerprints it gave (`ShapeGuardTests`).

## 6. Who can read what (RUN, unless marked)

| Reader | Verdicts, counts, series | Names from the ledger | Which calls changed |
|---|---|---|---|
| R2 and later | same | same | same |
| 5.35.2, on 26,053 scenario readings of three ledgers | same | blank | "a different set", not named |
| 3.26.0 and 5.14.0, the stand-in's newest run; those two, 4.20.0 and 5.28.2, two of BreakfastProvider's suites | same; before 5.17.0 with a note that lines could not be parsed | blank | not named |
| 5.35.2 `history verify`, `show`, `doctor` | no findings; reads it as format v1, with "88 lines of a kind this Kronikol does not know … read past and kept" | | |
| 5.35.2 `prune`, `compact`, `record` onto such a ledger | works, and `verify` finds nothing after; a roster it writes back has blank names, which R2 fills. No reading differed after `compact` | | |
| **5.14.0 `compact`**, and any `prune` or `compact` before 5.17.0 | **takes the new lines out: 88 of 88.** Verdicts stay. The next record writes back the names of scenarios still in the suite and the calls they make now; what only older runs had is in git history | | |

"Names from the ledger" are the ones a report does not have itself: absent scenarios, scenarios failing outside a partial run, and
every row of `query history` with no report. When each meets a ledger of the smaller form:

- **A suite's own report:** not before the suite is on R2, by the rule in 5.2, with one exception. An older branch of the suite, still on
  the older Kronikol, reads `main`'s lines when it is compared with `main`, and gets blank names until it takes the upgrade.
- **The report of another suite in the same ledger,** still older than 5.17.0: its verdicts are the same, and it says that lines of
  the ledger are damaged, once a run, until it is upgraded. From 5.17.0 on it says nothing.
- **The gate:** from the same action folder as `record`, so the same version. A gate installed apart and older says what changed
  without naming the call.
- **A person's older global tool,** reading the ledger without a report: blank names. Upgrading fixes it. The changelog warns against
  rewriting a ledger with a tool older than 5.17.0.
- **An older tool reading an R1 fragment:** it folds as now. 4.20.0, 5.14.0, 5.28.2 and 5.35.2 each wrote the same ledger, byte for
  byte, from two shards' fragments as they are today and with no raw calls and a `host` (`r1-fragments-old-tools.txt`).

## 7. Order, and when each step is done

R0 first and by itself: the issue's ledger had one to three days left when the issue was written. Then R1, R2, R3, R4. R2 comes before
R3 so that the first cut can shrink before it drops: with R3 alone the issue's ledger would lose about 128 of its 181 runs from the
tip (COMPUTED). With R0 in, nothing presses that order.

Each release: tests first, the mutations above each caught, the core suite, the projects that read the ledger, the end-to-end suite,
the Release build of `release.slnf`, and a fresh review before the tag. Beyond that:

- **R0:** `refusal.sh` with the shipped script in place of the prototype, the dead `prune` included.
- **R1:** the stand-in shard's fragment under 2.5 MB, and its history built in under half today's time on the same machine.
- **R2:** `check_smaller.py` over what the product wrote for all three ledgers, the readings compared line by line, and the released
  5.35.2 tool run against it.
- **R3:** a 97 MB stand-in recorded through the action against an origin that refuses 100 MiB: pushed, under 50 MB, all 181 runs
  there. BreakfastProvider's real ledger through `record` for 18 suites.
- **R4:** the probe's eleven cases, and a move from 12 to 13 over a replayed window with no scenario left uncompared and no raw text in
  the lines the move wrote.

**Documentation.** Wiki `Cross-Run-History`: the Size paragraph and the "does not save repository space" bullet rewritten from 2.8,
the maintenance table, "Sharded and filtered runs" (the order and the host), "The file" and "The fragment". The manual recipe there
gets R0's guard, then `--max-size`. The action's README (inputs, outputs, behaviour, Limits), the two copies of the skill's
`commands.md`, `HistoryFormat`'s summary, and `CHANGELOG.md`. A line in `HISTORY_ACTION_PLAN.md` at Q3, F6 and F7, and in
`CROSS_RUN_HISTORY_PLAN.md` at 5.10, saying what replaced each.

## 8. Questions for the owner

| | Question | Recommended |
|---|---|---|
| **Q1** | #192's Q18 answered "close the gap": a run that read no ledger carries its raw calls so an edit of its templates costs no quiet run. At 31 MB a shard, keep it for whom? (a) Every run, as now. (b) Only a run that read no ledger **and** has templates. (c) Nobody: such a run loses one run's behaviour verdicts at an edit, and the code goes | **(b).** It keeps the answer for everyone it was for but two: a suite removing its last template, and a run that read another ledger than it is recorded in |
| **Q2** | Is the size limit on by default in the action, and at what? (a) Off. (b) 50 MB. (c) 90 MB. And is that a minor? `CLAUDE.md` keeps a major for "changing a default so that existing code behaves differently without being touched". Here the default belongs to a new input, but a ledger over the size loses runs from its tip on the first record after the upgrade | **(b), as a minor.** 50 MB is where GitHub starts to warn, and every lane fetches and reads the whole file. A ledger under it changes in nothing. One over it is first made 2 to 6 times smaller, but only for suites whose own package is on R2: with the action moved first, the issue's would lose about 128 of 181 runs from its tip, all further back than a reader looks. So the changelog says to move the packages first, or together. If that is a default changed under somebody's feet, then (a) with a warning that names the input, and R0's guard kept |
| Q3 | Does `kronikol history record` by itself drop lines? | No. It says so from 50 MB on, and drops when told |
| Q4 | Does a test run ever trim a local ledger? | No. A diagnostic from 50 MB |
| Q5 | Does the ledger's format version stay 1? | Yes (section 6). Under version 2 every older reader stops reading |
| Q6 | R0 now, ahead of a decision on the rest? | Yes. It acts only in the last 5 MiB before a push would be refused |
| Q7 | May the fragment name its host? Runtime version, system and architecture | Yes. The report's data file already says more (`RunEnvironment`) |
| Q8 | Are dropped runs kept in a file of their own? | No. The branch's git history has them, and the summary names the commit |
| Q9 | A defect found on the way, and not #246's: where two legs share a suite name, each leg's **own** report reads the ledger's two positions a scenario as its past. Today it calls the other leg's 300 of 300 scenarios absent, and over 40 runs the two legs' reports said `broke` falsely 369 times between them (`legs.txt`); R1 makes it 364. The wiki asks for a suite name for each leg, which avoids it. The fix is for a run line to say which host each position is from, and for a leg to be read against its own | File it as an issue of its own, with #231's reader in mind. R1's `host` is the first half of it |

## 9. Other plans and sessions

| With | What was agreed, or handed over |
|---|---|
| #231, merges with history (session, 2026-12-27) | It builds on 5.1's order and `Positions`, and gave the content rule. It rewrites `HistoryFold.Attempts`, copying the host and the place from the newest attempt, and takes a fragment found twice once; R1 makes that copy itself only if it ships first. A merge takes a report's folder as its place, under the same rule, so a merge and a `record` of one layout agree. Either can release first; until it does, a merged report numbers two holders by its inputs' order, as today |
| #221, redaction (session, 2026-12-27) | It writes a query's keys without its values in the raw calls, and moves no rule. It found the user action's label (2.5); R4 takes that for the ledger, and #221 redacts it at capture |
| #230, run identity (session, 2026-12-27) | It changes how `PriorRuns` finds a run's own line, and pointed out what happens to a report whose line is gone (5.3). It carries that rule, in its 5.4 |
| `HISTORY_ACTION_PLAN.md` | R3 answers Q3 and closes F6. Its option (d), the read window, is not needed after R2 and R3 |
| `AZURE_DEVOPS_PARITY_PLAN.md` | Not built. Its record script is a copy of the action's, so it takes R0's guard, then `--max-size` with the same default. Azure Repos recommends files of 100 MB at most |
| `DASHBOARD_PLAN.md`, `HISTORY_DASHBOARD_STORE_PLAN.md` | Neither is built. A chart of 200 runs of 5,000 scenarios is about 33 MB in the smaller form, so it fits. A view meant to outlive the ledger must be built as runs are recorded, not from the ledger later |

## 10. What this plan does not do

- **Error text stays on each run line.** It is 44% of Kronikol's own ledger, whose example suites fail on purpose with the same
  messages every run. Interning it would take every older reader's messages away, for a kind of suite few have.
- **No removed-suite rule.** A renamed or deleted suite's last 51 runs stay on its trunk until step 4 reaches them. In the smaller form
  that is about 9 MB at 5,000 scenarios.
- **Plain text in a head.** The body of a call that says it is a database's and is neither a document, a Redis value nor a statement with its values
  quoted is keyed by its first 120 characters as they are. That is the rule since 3.9.0, and R4 does not claim otherwise. Nor are a document's keys
  values, or a URL's path.
- **Two cases in which nobody can say what is a value.** MySQL's strings in double quotes in a function's call, or behind `BETWEEN`, where the call says only `SQL` and the
  statement has no name in backticks: other databases have a column there. And a value of a Redis hash with `, word=` in it, which reads as a field
  more: the trackers write a hash as `a=1, b=2`. Of the first the text stays in the key, of the second the word.
- **The fragment's indentation**, 0.75 MB of the stand-in's 1.9 MB. It is zipped in transit, and a person reads the file.
- **The action does not expose `--window`.** A consumer with `HistoryWindow` above 50 loses its extra runs first when the file is over
  the size. If somebody asks, it is one input.

## 11. What is not known

- **The consumer's own files.** The stand-in follows the issue's figures: line kinds within two points, distinct call sets 1,628
  against 1,061, the last run line 471,591 bytes against 461,210. How often its real call lists change is not known.
- **Time on a hosted runner.** Every time here is from one desktop machine, busy or less so. Sizes and counts do not depend on it.
- **Whether GitHub's refusal is at exactly 104,857,600 bytes.** R0 stops 5 MiB short of it and R3 at half.
- **Whether the consumer's runs read their ledger.** The issue says they use the read phase, so R1 should drop their raw calls. If a
  shard's read fails, that shard carries them only if the suite has templates.
- **How often two legs share a place, a host and a suite.** Only those fall to the content rule.

## 12. From finding to fact

| Finding | Where it is fixed | A fact that holds it |
|---|---|---|
| No bound on the ledger (2.2) | R0, then R3's steps | A ledger past the limit records again |
| The warning does not name the limit (1) | R0 | The message's fact |
| Raw calls nobody reads (2.3) | R1 a | `A_run_that_read_its_ledger_writes_no_raw_calls` |
| Seconds of fingerprinting under rules that change nothing (2.3) | R1 b | `A_rule_no_call_is_marked_for_costs_no_templating` |
| Shard order: rosters, and false verdicts (2.4) | R1 c | `Shards_fold_to_one_roster_whatever_the_split`, `A_scenario_on_two_legs_keeps_its_place` |
| A stale doc comment (1) | R1 d | none; READ |
| Lines repeat the suite (2.1); every roster parsed | R2 | `A_run_writes_only_the_scenarios_and_calls_the_ledger_did_not_have` |
| `prune` thins `main` (2.2) | R3 | `Prune_keeps_the_window_of_each_branch` |
| `record` reads the ledger per suite (2.6) | R3 | `Record_reads_the_ledger_once_however_many_suites` |
| A rewrite can lose the file (2.7) | R3 | `A_rewrite_cut_short_leaves_a_whole_copy_and_doctor_says_so` |
| A dropped run comes back as the newest (5.3) | R3 | `A_dropped_run_recorded_again_is_refused` |
| A report older than the ledger is read against its future (5.3) | R3, or #230 | `A_report_older_than_the_ledger_has_no_past_in_it` |
| "Pruning makes the repository larger" (2.8) | R3, docs | The message's fact |
| Raw text in the ledger, and a label read as a call (2.5) | R4 | `What_a_test_sent_is_in_no_line_of_the_ledger_nor_in_the_fragment`, `A_user_action_is_no_call_and_stays_a_dependency` |
| A leg's own report reads the other leg (Q9) | An issue of its own | |

## 13. Execution

### R0, no bump (2026-12-27)

As designed in 5.0. The limit stands in `lib.sh`, the one script that knows its host, and the guard in `record.sh` works from it.
Three things differ from the prototype. It acts only when a run was recorded, so recording the same run again still changes nothing. It
claims a shortening only when the file came out shorter, since a ledger of one run has nothing to drop. And the warning at
`warn-ledger-mb` gives way to the guard's own when both would be said.

- **Facts:** eleven cases in `HistoryActionRecordTests`, against an origin that refuses a file past a size in GitHub's words. On the
  scripts as they were, seven of the first nine fail, those about the limit at "refused the push". The two that pass hold what must
  not change: a ledger under the limit, and the same run recorded again.
- **Mutants of the guard:** prune in place, an exit status or an empty file taken as success, no halving, guarding only at the limit
  itself, pruning when nothing was recorded, claiming a shortening whatever happened. Each is caught. The last one survived at first, and
  the fact about a ledger no prune can shorten was written for it.
- **Acceptance** (`refusal.txt`): Kronikol's own ledger against an origin that refuses it, with the shipped `record.sh` and 5.35.2's tool
  from nuget.org. The run that passes the limit is refused without the guard and pushed at 470,362 bytes with it. A prune that empties
  the file and dies changes nothing on the branch.
- **The wiki's hand-written recipe** has the same loop, and its step was run from the page's own text (`wiki-recipe.txt`).

### R1, 5.36.4, a patch (2026-12-28)

As designed in 5.1, with what building it and its review changed:

- **How far back the rules of a suite are looked for.** 5.1 a said every line of its suite. A set of templates long gone would then be
  bridged at the end of every run for as long as the ledger lives, about a second and 0.9 MB a set on the stand-in. A run now bridges the
  rules of the last 50 runs of each branch, or as many as it reads when that is more. No reader looks back further by default.
- **What counts as having read its ledger.** A ledger that holds no line of the suite says nothing of its templates, so a run that read
  one still carries its raw calls.
- **Place keeps the attempt, written as the first.** Cutting `-<attempt>-<hex>` whole would have swapped legs whose names extend one
  another (`test` and `test-windows`), as `-` sorts before `/`, and with them the positions every ledger holds.
- **A merged report finds its run's line again.** The line is in the fold's order and the report in its shards'. `HistoryFold.InTheOrderOf`
  puts the one in the other's.
- **A line of the wrong types** is damage now, and a fragment saved again as UTF-16 is still read.
- **Legs that share a suite name** (Q9): the order being steady, the leg that fails alone reads `broke` in its own gate on every run,
  where chance made it `flaky`. Said in the changelog and on the wiki's matrix paragraph.

Acceptance (`r1-acceptance.txt`): the stand-in shard's fragment is 1.9 MB, from 33.4. Its history is read and written in 1.2 to 1.4 s
where 5.36.3 takes 3.3 to 5.3 s, and after an edit of the templates in 1.6 to 1.7 s for 7.9 to 10.5 s. Five released tools write the same
ledger from both versions' fragments. Tests: 83 cases in two new classes and what the older ones gained. 38 mutants, each caught. Five
survived the first round, and each got the fact it was missing. The core suite (13,229 passed, 2 skipped)
and the browser suite (2,201) were run in Release on the released tree.

### R2, 5.38.0, a minor (2026-12-28)

As designed in 5.2, but for how a scenario gets its name. What building it settled:

- **What says that a suite may have its old lines written smaller** is its newest run line, asked everything the smaller form would have
  left out: its Kronikol, its calls, its attempts and its errors. The roster's line says nothing, as a run may name one an older run wrote.
- **A position whose calls nobody recorded is null in `CallSets`,** and an empty list says the scenario made none. The two were one before.
- **`prune` and `compact` became one pass over the lines with counted uses** (`HistoryLedgerCut`), which R3 needs. Lines that stay keep their
  bytes.
- **`Amend` writes from the amended line on** and no longer the whole file. A run in the larger form stays in it on a retry, since a shard on an older
  Kronikol may be what it is in that form for.

**The review found seven faults in the first build, and one cause.** The writers judged a line by rules of their own, by its bytes and by a few
members, where a reader judges the text and the whole parse. So a rewrite lost what a reader read: every run of a ledger saved as UTF-16, a name
that only an older tool's roster still needed, a newer Kronikol's line. Now `HistoryLines` hands a writer the bytes of the text a reader reads and
`HistoryJson.Parse` is the one judge of damage. The names rule went with it. By "the last name the file gives", one branch's titles renamed another's
runs, and the first run after the upgrade said every name again. The next build was compared with the published releases over random ledgers, step
by step, and over damaged ones, which is how the remaining differences were found. #230 landed in between and settled what the review had left open, that
of two lines of one run the first that reads is the run.

**A second review, of that build on 5.37.0, found nine more, none of which lost a run in ordinary use.** Two lost something a person would see:
`compact` took away a branch's ordered fingerprints on the word of another branch, and `history import` said that a scenario was in no line when its
title had changed since. One was older than the release: the reader gave up on a line that names its suite before its kind, which `jq -S` leaves,
while `prune` took it for a run. The rest are corners: a run of two versions that records no calls, whose line could be in either form;
`verify` blaming an old tool for a line that was only torn; a scenario with no name; a line that says two kinds; a scenario that made no calls, which
needed a line to say so. A run copied from one ledger to another through the public API had lost its calls and their order, and takes them along now.
The same reviewer then read the fixes and found four smaller things, fixed as well.

Two things stay as they are. A scenario that ran on two legs from two places is written at one of them, since nothing reads the place. And a run of
two versions that records no calls, folded by a tool older than R2, has a line that cannot be told from one in the smaller form: a later `compact`
writes its roster without names, which the older shard shows as blank until its package moves.

Acceptance (`r2-acceptance.txt`): the product wrote the stand-in ledger in 14.4 MB for 92.6, BreakfastProvider's in 14.0 for 32.5 and
Kronikol's own in 3.3 for 4.0, both by appending every run again and by `compact`. A checker that shares no code with it read every run the
same from both. 26,126 lines of readings were the same in both forms and before and after `compact`. 5.37.0 made the same verdicts from
both, with blank names, and seven released tools the same rows. A run's read of the stand-in went from 2.0 s and 438 MB to 0.5 s and 120 MB.
140 mutants, each caught.

### R3, 5.42.0, a minor (2026-12-29)

As designed in 5.3. What building it settled:

- **A size with `--window 0` is refused.** By itself that window keeps every run; with a size every run would be past it, the newest of a
  branch with them.
- **A ledger in the smaller form is not parsed again at its limit.** It comes to its limit with every record, so the conversion runs only
  when a run line still names its calls itself in a suite whose newest does not.
- **One set of rules for what a run is read against.** The first build had `record` answer that from an index of its own, beside the reader's. #230
  then changed the reader's rules, and #194 will again. Now the ledger a writer holds open is a `HistoryLedger` like any other, one that reads a line when
  a question comes to it and takes the lines added, and `record` and `import` ask it what a reader asks.
- **A run that left the ledger is known to be older than all it holds of its branch,** so its report has no past there whatever the clocks say, and on
  another branch the runs that had ended by then. #230's rule covers a report the ledger never held.
- **The line `record` prints gives the number of runs dropped before it says which,** so the action can read it with `sed`. The action's
  scripts gained no `awk` (#185: an Azure Linux image has none), and the tool's usage goes to a file before it is searched, since a `grep`
  that has found its line closes the pipe on a tool still writing.
- **`max-ledger-mb` past 95 is an error,** as a size GitHub refuses holds nothing.

**An outside review found ten faults, each fixed.** The one that mattered: step 1 was skipped for suites whose lines name no calls, and for
scenario lists from before the upgrade, so runs went that the smaller form would have kept. Of the rest, the thousand ids remembered were the last
to leave and not the newest; a run made again kept one run fewer behind it than its report reads; a suite recorded late was refused, and
read as one that had left, for what another suite of its run had lost; and a command gave up after a few seconds on a ledger whose rewrite takes
ten. The others are leftovers of a failed rewrite, of a session that adds nothing and of `prune --max-size 0`. Against an oracle written from
5.3 alone, 7,500 random ledgers were cut to the same runs and the same bytes, and 6,600 ledgers held open by a writer answered every question as
a fresh read did.

Acceptance (`r3-acceptance.txt`): the 92.6 MB stand-in recorded through the action against an origin that refuses 100 MiB is pushed at
16.5 MB with all its runs when the suite's packages are upgraded, and at 49.5 MB with 66 of 182 when they are not. 18 suites on
BreakfastProvider's ledger are recorded in 0.8 s of processor time where 5.38.0 took 11.5, with the same bytes. 93 mutants, each caught: seven of the first 86 were noticed by nothing
and have a fact each now.

**Brought onto 5.41.0,** where a merged report of several projects is a run a project (#152). A run leaves a ledger held to a size a project at a
time, so `import` asks a project's own lines whether a run of the merge has left, and no longer whether any project has one under its id. And
`verify` asks who names the calls of a run's own fingerprints, not of a bridge's nor of a run whose shards ran on two versions: R4 leaves calls
unnamed there (5.4), and a tool from here on finds nothing wrong with that.

### R4, 5.45.1, a patch (2026-12-29)

As in 5.4, which was rewritten twice on the way, each time by a review.

**The first build did what was planned and no more:** it closed the value that a statement's cut leaves open. An outside review gave it 147 statements of
every dialect and found what was sent in 87 of the lines, so the rule was made again as one pass over a statement by the dialect of its database.
That pass knows where rule 12 can have read otherwise and compares only there.

**The second review read that build and found fifteen things.** Some were its own faults, and worse than what they replaced: the fields of an object a
Cosmos DB query makes, the columns of a subquery behind `IN (` and a list in brackets were read as values or as names where rule 12 had been
right, and what a library writes into a comment for each call stood in the key. Some were older: Elasticsearch's label held the document's id, the view
of one scenario compared the figures of two rules, and `verify` found a fault in a sound run of two versions if the older shard ended last. One
was a choice nobody had made: how many values a list holds, a sign and a boolean told two calls apart in a statement, though not in a document
since rule 6. All but one are fixed, with a fact each. The one left is in section 10.

**The third review read the rewritten build and found nine,** two of them worse than rule 12. A minus behind a name in brackets was taken for a number's sign
(`[Qty] = [Qty]-1`), and two columns behind `BETWEEN` for values. An older run's raw line came back into the report where a scenario did again what that run
did: the ledger has the calls for the fingerprint a bridge gives, in the older rule's words. And how many ids a MongoDB `$in` holds still counted. All nine are
fixed, but for an `IN` list of rows. It also asked for a decision about labels, as the rule cannot change later: how many documents a call wrote is no part of
its label now, and an index named by the day is one index. It found 596 random histories of four versions quiet, and what common libraries send read right.

What building it settled:

- **Brackets are a stack.** What a string is depends on what the innermost bracket opened: a list, a row of values, an array, an index or an object. Two
  counters for a list and its depth could not say that, and most of the second review's wrong names came from there.
- **Whether a backslash escapes is asked of the whole statement,** where the call names no database. A guess for each quote needed a list of the words that
  can follow a string and was still wrong once in a hundred awkward statements. Read both ways, one reading leaves a string open or has it run into a word.
- **What tells is judged by the key.** A call was held to tell what was sent for a value behind the 120th character, which no rule writes, and every such run
  lost the names of all its calls under a bridge. In the same random histories 4 changes of 41 go unnamed now, where 147 of 398 did.
- **The released 5.42.0 folds such runs too,** and names the shard that ended last. `verify` cannot tell those lines from ones that lost their calls, so of a run of
  several shards under a rule before 13 it no longer asks.

Acceptance (`r4-acceptance.txt`): the plan's eleven cases; the stand-in shard on a ledger of 5.42.0's, compared from its first run with none of its 2,436
scenarios changed, no word of what it sent in the lines it wrote, and the old text gone with the last run under rule 12; its fragment 2.42 MB, under the
2.5 the plan allows. 150,000 statements of nine databases grown from a grammar that shares no code with it read as made, and no text in one. With the
database not named, 1 in 780 of them holds some. 298 mutants, each caught: 45 of the first 273 were noticed by nothing and have a fact each now.

Read after the release over the 2,010 reports real suites had left on the machine, BreakfastProvider's among them (`sweep.txt`): of 36,316 statements 149 have
another key than under rule 12. They are numbers with a fraction, the booleans that LINQ writes into Cosmos DB's statements, and one broken body of a test.
