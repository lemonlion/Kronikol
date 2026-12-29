# Harness of the suite of a run plan (#194)

Everything `SUITE_OF_A_RUN_PLAN.md` marks RUN. The probes write nothing into the repository: each takes a folder of its own, which must
have no `.git` or `.kronikol` above it, since a run looks upwards for a ledger. Windows 11, .NET SDK 10.0.405, 2026-12-27, on the packages
published as 5.35.2 unless a file's name says prototype. The machine was shared with other sessions' suites, so no time in here is a
measurement but the ones in `results/bridge-cost-prototype.txt`, each the best of four.

| Folder or file | What it does | Result |
|---|---|---|
| `hosts/setup.py <templates> <out> <version> [noref]` | Scaffolds the twelve shipped templates, each with one reference to an API that references a library, or with none | |
| `hosts/HostFacts.cs` | Copied into each: writes what the process hosting the tests knows of itself, before any test runs | `results/host-facts.json`, 42 shapes |
| `hosts/matrix.py <out> <json> <runner> [project ...]` | Runs them under `dotnet test`, `dotnet vstest`, Visual Studio's `vstest.console` or their own program, and prints the suite each report recorded | `results/hosts-*.txt` |
| `hosts/linux/run.sh <built program>` | The .NET runtime alone on Linux, `dotnet exec` with a `--depsfile` beside two others, and what the program is told | `results/linux-host.txt` |
| `two-projects/src` | Two services and two xUnit v2 projects with one test name in common (from the session planning #152). `PROBE_BREAK=1` breaks Orders' test, `PROBE_SUITE_NAME=assembly` sets `SuiteName` by hand | |
| `two-projects/sequence.py <work> <local\|ci> <default\|assembly> [src]` | Five runs of both, in turn, each run writing the ledger itself. What each said of its history, and the ledger at the end | `results/sequence-*.txt` |
| `two-projects/upgrade.py <work> <kronikol.exe>` | Four runs with no suite, a failing test quarantined, then run 5 with no suite and with one: verdicts, the gate, the diff | `results/upgrade-unbridged-5.35.2.txt` |
| `two-projects/bridged.py <work> <src> <kronikol.exe>` | The ledger `upgrade.py` left, read by a run and a tool of the prototype | `results/upgrade-bridged-prototype.txt` |
| `two-projects/mixed.py <work> <local\|ci> <src>` | Both projects upgraded to the prototype in the folders `sequence.py` left, on the ledger 5.35.2 mixed | `results/mixed-*-prototype.txt` |
| | The published tool on those ledgers, on a break and a fix, and on a quarantined scenario that is renamed | `results/ledgers-read-by-5.35.2.txt`, `stable-says-passed.txt`, `quarantine-lost-by-rename.txt` |
| `prototype.diff` | The prototype, `src/` alone, on `895980fe`. `git apply` it to try it. The facts are `prototype-tests/*.cs.txt`, copied to where their first line says | |
| `prototype-tests/` | A small project that runs the prototype's facts with the core suite's history facts, and the bridge's cost | `results/facts-*.txt`, `results/bridge-cost-prototype.txt` |
| `own-projects/*.cs.txt` | T3's check in Kronikol's own four VSTest-hosted test projects | `results/own-projects.txt` |
| `review/` | The review's cases: ledgers and reports made to break the bridge, each read by a prototype tool and by one built from 5.35.2's source. They name that session's folders at the top of `craft.py` | `review/results-second-version.txt`, before the last change, which `t14` and `t10` led to |
| `wiki-now.diff` | The paragraph of Q1, against the wiki's `master` at `3786d74`. Not published | |

What checked the code that was released, on the packages of its own tree and on random repositories:

| File in `checks/` | What it does | Result, in `checks/results/` |
|---|---|---|
| `Kronikol.Tests.Small.csproj` | The core suite's history, suite and tool facts as a project of their own, over this checkout, or another with `-p:Tree=<checkout>/` | |
| `breaks.py <throwaway checkout>`, then `run_breaks.py <workers> [numbers]` | Puts the deliberate breaks into the source, each behind a number in one build, and runs the facts against each | `breaks.txt` |
| `worlds.sh FROM COUNT PARTS` | Random repositories, each recorded twice, as it was and with a name all along (`HistorySuiteFoundWorldTests`), in parts side by side | `worlds.txt` |
| `reader/worlds.sh [parts]` | Twelve kinds of random repositories by the third reader, who had no part in the rules: shards, re-runs, branches, renames, tests that come and go, quarantines, prunes. Each is played as it was and with a name all along, and what the two say is compared by kind (`Compare.cs`): `GATE` is another exit code, `WRONG` another project's result, `GATE?` a gate over a test two projects have by one name (plan 5.6). Its program also says how long after an upgrade a reading differs (`When`), and shows one repository (`Look`) or one test (`Series`) | `worlds.txt` |
| `pack.sh <checkout> <version> <work>` | The twelve adapters and the tool, built and packed into a feed of their own | |
| `hosts.sh <checkout> <version> <work> [noref]` | The twelve templates on those packages, each referencing an API: the suite each report names under `dotnet test`, its own program, `dotnet vstest` and Visual Studio's `vstest.console` | `hosts.txt` |
| `upgrade.sh <checkout> <version> <before> <work>` | The two projects of `two-projects/`, before the upgrade on the published `<before>` and after it on those packages, by the scripts there | `upgrade-from-5.35.2.txt`, `upgrade-from-5.38.1.txt`, `upgrade-from-5.43.0.txt`: one story, but for the times; `accepted-5.43.1.txt`: the same on the published packages |

Not in the matrix's files, but in `host-facts.json`: a path typed in lower case, `dotnet exec testhost.dll` forced with
`-- RunConfiguration.DotNetHostPath=<dotnet>` (the launch VSTest uses on Linux), two projects built into one folder with `-o`, and two
programs published with `PublishSingleFile`.
