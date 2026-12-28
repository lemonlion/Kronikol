# Harness: BODY_ADDRESS_PLAN.md (#239)

Run on the owner's Windows 11 machine (.NET SDK 10.0.405, Python 3.14.4) on 2026-12-27, against `16559d9f`, whose `src/` is 5.35.2's, and
at the end of the day against the sources released as 5.35.5. The prototype the plan speaks of is not kept: the release was built from it.
The generated reports are not committed: the scripts make them again, and always find the same collisions. The machine was in use, by
other test runs among them, so a cost is the ratio of two builds taking turns in one process, never a wall time.

| File | What it is | Plan section |
|---|---|---|
| `probes/make_fixtures.py <out>` | Finds real 32-bit collisions between ordinary bodies (20 to 25 s on a busy machine) and writes the small reports the other probes read: two lengths, one length, two SQL statements, a pair of one length past the compression threshold, one text stored three ways, two runs that need two lengths of address, wrappers Kronikol does not write, damaged payloads. `pairs.txt` lists the pairs with their whole hashes | 2, 8 |
| `probes/run_verbs.py <Kronikol.Tool.dll> <fixtures> <out file>` | 51 commands, every verb that reaches a body, each with what a right answer says. Writes nothing if a command does not start | 2, 6.8 |
| `results/verbs-5.35.2.txt`, `results/verbs-release.txt` | Its output on 5.35.2 and on 5.35.5; the prototype's was the same as the second | 2, 6.8 |
| `probes/beside.py <Kronikol.Tool.dll> <query.py> <fixtures> <out file>`, `results/beside-5.35.2.txt` | What the plan says beside the main table: B1, B2 and B4, `services`' columns, and `query.py`'s `grep` | 1, 2, 7 |
| `probes/spanner-observers/spanner-observers.cs`, `results/spanner-observers.txt` | B5: how often the Spanner server observers give a failure to the wrong call (`dotnet run spanner-observers.cs`) | 7 |
| `probes/identity.py <base dll> <new dll> <report>...` | On reports without a shared address, asks both builds the same commands and compares the answers byte for byte. `WORKERS=2` keeps it quiet on a busy machine | 6.8 |
| `results/identity.txt` | Checked-in reports and real ones | 6.8 |
| `probes/birthday.py`, `results/birthday.txt` | Counts how many runs of 23,650 and 77,000 templated bodies hold a shared address (about 15 s) | 1, 4 |
| `probes/population.py <query.py> <report>...`, `results/population.txt` | Real reports' distinct bodies, how often two of them have one length, and whether two share an address: each report alone, then all as one merged report would hold them | 4, 5 |
| `probes/make_large.py <out> [calls]` | Reports with large bodies, as text, compressed one by one, and as a `.krkl` (3,000 calls: 32, 8 and 5 MB) | 6.7 |
| `probes/scan-cost/scan-cost.cs`, `results/scan-cost.txt` | What a scan costs with two builds, loaded into one process and run in turn: `dotnet run -c Release scan-cost.cs -- <Kronikol.dll> <other Kronikol.dll> <report>...` (Windows) | 5, 6.7 |
| `results/facts-5.35.2.txt` | The 67 facts of `BodyAddressTests` run against the published 5.35.2, with why each fails | 8 |
| `mutate.py`, `run-mutants.sh`, `results/mutations.txt` | `mutate.py` adds a switch for each of the 32 mutations to a copy of the sources, so one build runs them all, and `run-mutants.sh` runs the facts once per mutant and says which facts caught it | 8 |
| `results/suite.txt` | The test suites on the release | 13 |

Set `KRONIKOL_HISTORY=off` for any command run by hand, so nothing is added to a ledger. The probes set it themselves.

**The real reports** are BreakfastProvider's, from its public CI: run 52089274371 of 2026-12-27, whose 18 artifacts named `<lane>-report`
each hold a `TestRunReport.krkl` written by 5.14.0. They are kept for a short time, and every later daily run has the same lanes:

```bash
gh run list --repo lemonlion/BreakfastProvider --status success --limit 1
gh api "repos/lemonlion/BreakfastProvider/actions/runs/<run>/artifacts?per_page=100" --jq '.artifacts[] | select(.name|test("-report$"))'
```

**Running the facts against another build** needs no second compile: copy `tests/Kronikol.Tests/bin/Debug/net10.0` to a folder of the same
depth below a root of its own, put the other build's `Kronikol.dll` in it and its `query.py` under that root's `templates/skills/`, where T21
looks for it, and run `Kronikol.Tests.exe -class Kronikol.Tests.Tool.BodyAddressTests`. T19 then fails because the type it tests is new.
