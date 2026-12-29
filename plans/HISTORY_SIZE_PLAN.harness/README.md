# Harness: HISTORY_SIZE_PLAN.md (#246)

Everything here was run on the owner's Windows 11 machine on 2026-12-27, against `16559d9f` (5.35.2). The machine was shared with
other work, so times move by a factor of two between runs; sizes and counts do not. The ledgers and fragments (hundreds of megabytes) are
not committed: the commands below make or fetch them again. Nothing of the issue's consumer is here, only a stand-in made to the
figures the issue gives.

## Inputs

```bash
# BreakfastProvider's ledger, public (640c190's run was the last in it when measured), and Kronikol's own
git -C ../BreakfastProvider fetch origin kronikol-history && git -C ../BreakfastProvider show FETCH_HEAD:history.jsonl > bp.jsonl
git fetch origin kronikol-history && git show FETCH_HEAD:history.jsonl > kronikol.jsonl

# The probe. Its assembly name is one Kronikol.csproj shares its internals with, so it runs the product's own code.
dotnet build -c Release probe
P="dotnet probe/bin/Release/net10.0/Kronikol.Tests.PlantUml.Ikvm.dll"
$P ledger standin.jsonl            # the stand-in ledger: 181 runs growing to 4,987 scenarios, 107 rosters asked for
$P write a 0 2551 55000 gh:19000000001:1       # two shards' fragments of one run, as runs that read no ledger write them
$P write b 2551 2436 59078 gh:19000000001:1
```

## What is here

| File | What it is | Plan section |
|---|---|---|
| `probe/Program.cs` | One program, a verb for each measurement; its header lists them. The prototypes are in it: the smaller lines (`smaller`), the fold order (`order`, by content; the leg is measured in `legs`), the size limit (`bound`), `record` from one read (`recordonce`) and rule 13 (`rule13`) | all |
| `scripts/composition.py`, `results/composition-*.txt` | What a ledger's bytes are, by kind of line and by member | 2.1 |
| `scripts/streams.py`, `results/streams.txt` | How a ledger's runs spread over branches, and what lies past the last 50 of each | 2.2 |
| `scripts/branchy.py`, `results/prune-branches.txt` | The stand-in with two runs in three on short-lived branches, and what today's `prune` leaves of `main` | 2.2 |
| `results/ledger-standin.txt` | The stand-in ledger as made, against the issue's figures | 2.1, 11 |
| `results/fragment.txt` | The stand-in shard's fragment: sizes by member, with and without raw calls, time and allocation | 2.3 |
| `results/bridge.txt` | An edit of the consumer's templates read with and without raw calls, by a run that read its ledger and by one that did not | 2.3 |
| `results/templates.txt` | What bridging one or three earlier sets of templates adds to a fragment, at every kept rule and at the one rule their lines were made under | 5.1 |
| `results/build.txt` | The time a run spends on its history at the end, in rounds; with each head templated once; and for the three rules that can read this run otherwise | 2.3 |
| `results/compressed-fragment.txt` | A fragment compressed under its own name, given to 5.35.2's `record` | 0, 1 |
| `results/r1-fragments-old-tools.txt` | Four released tools' `record` of fragments as R1 would write them, against today's | 6 |
| `results/shards.txt`, `results/order.txt` | Rosters written by one unchanged suite as its shards sort differently, today and under 5.1's order; the position map checked | 2.4, 5.1 |
| `results/legs.txt` | Two legs of one suite over 60 runs: `broke` said, true and false, under three orders, for the folded run and for each leg's own report | 5.1, 8 |
| `results/cut.txt`, `results/rule13.txt` | What a value left open by the head's cut does to a call line; rule 13 over eleven small cases and the stand-in shard's 46,583 statements | 2.5, 5.4 |
| `results/smaller-lines.txt`, `scripts/check_smaller.py` | The smaller lines of R2, written with Kronikol's own JSON writer, then read by a script that shares no code with it: sizes, every key checked, every run read out of both files and compared | 0, 2.1, 5.2 |
| `scripts/verdict_diff.py`, `scripts/oldtools.py`, `results/smaller-lines-old-readers.txt` | 5.35.2's readings of both forms field by field; four older published tools; 5.35.2's verbs on the smaller form; 5.14.0's `compact` of it | 0, 5.2, 6 |
| `scripts/estimate.py`, `results/estimate.txt` | What the plan's lines would make of the issue's own ledger, from the figures it gives | 0, 5.2, 9 |
| `results/read.txt` | A test run's read of each ledger in both forms: time, memory, rosters parsed and needed | 2.6 |
| `scripts/measure.py`, `scripts/eighteen.py`, `results/record-prune.txt` | `record` and `prune` of 5.35.2: time and peak memory, for two shards and for 18 suites; and `record` from one read, its lines compared | 2.6, 5.3 |
| `results/replace-windows.txt` | Whether a held ledger can be replaced whole on Windows | 2.7 |
| `scripts/git_cost.py`, `results/git-cost.txt` | The pack a record's push sends, for each way of holding the size, in both forms; and the one push that rewrites the stand-in | 2.8 |
| `results/limit.txt` | The size limit over seven cases, the size counted beside the size written; the readings compared before and after, and after a cut to exactly the window; which branches stay; the forms of the rule that were wrong | 0, 5.3 |
| `results/recorded-again.txt`, `results/older-report.txt` | What today's code does with a dropped run recorded again, and with a report older than the runs a ledger keeps | 5.3 |
| `scripts/refusal.sh`, `scripts/r0-guard.sh.txt`, `scripts/r0-after-push.sh.txt`, `results/refusal.txt` | The action's own `record.sh` against an origin that refuses a file past a size, as GitHub does: today, with the prototype limit after `record`, with R0's guard and the released tool, and with a `prune` that empties its file and dies | 5.0, 5.3 |
| `acceptance/`, `results/r1-acceptance.txt`, `results/r2-acceptance.txt`, `scripts/action-size.sh`, `results/r3-acceptance.txt`, `results/r4-acceptance.txt` | What a release is held to, by the product's own code, against another checkout with `-p:Kronikol=<folder>`. R1: the end of a run and its fragment on the stand-in shard, and two shards' fragments given to released tools. R2: the three ledgers appended again run by run and compacted, checked by `check_smaller.py`, read by both versions and by six released tools. R3: 18 suites recorded in one read and held to two sizes, and the 92.6 MB stand-in through the action against an origin that refuses 100 MiB. R4: the plan's cases (`cases`), the stand-in shard's statements by both rules (`statements`), a ledger of 5.42.0's that moves to rule 13 and what is left of the text in it (`move`), and the end of a run beside 5.42.0's (`shard`) | 7, 13 |
| `sweep/`, `results/sweep.txt` | Every database call in the reports real suites left on a machine, keyed by rule 12 and by rule 13, and each pair of keys that differs. Seconds to run: for the next change of a reading rule, before its release | 13 |
| `random/` | Random ledgers written by the code under test in both forms, read after every step against one of whole lines that a published release keeps; and marred ledgers given to both writers. `prepare.py CHECKOUT OUT`, `dotnet build OUT/tests -c Release`, then `run.sh OUT RESULTS 60 1 1001 2001 3001` with `KRONIKOL_RELEASED` naming the folder of the published tool's `Kronikol.dll` | 13 |
| `scripts/wiki-recipe.sh`, `results/wiki-recipe.txt` | The record step of the wiki's hand-written recipe, taken from the page byte for byte: a first run, a later one, the same again, and a ledger the origin refuses, before and after R0's loop was in it | 13 |

The ledger of one large suite beside 18 small ones, and that of two services, are the runs of `smaller` BreakfastProvider and stand-in
files interleaved, and one after the other with the first's branch renamed `develop`.

`oldtools.py` reads tools installed with `dotnet tool install Kronikol.Tool --version <v> --tool-path tools/<v>` for 3.26.0, 4.20.0,
5.14.0, 5.28.2, 5.35.2, 5.36.3 and 5.37.0.
