# Harness: MARKERS_IN_THE_LOG_PLAN.md (#137)

The plan's measurements were made on 2026-12-27 against `895980fe` (5.35.2), the release's on 2027-01-02 against `f1a38a31` (5.45.4) and the
release itself, on the owner's Windows 11 machine, both times with other sessions keeping it at 100%. The counts do not depend on that; no
wall-clock time is quoted from here.

`prototype.patch` is what the plan was proved on, its S1 to S5 on `895980fe`. The release differs from it as section 12 says. The scripts read the
checkout they are in.

| What | How | Its output | Plan |
|---|---|---|---|
| A real suite's page | `DiagnosticMode = true` in `Example.Api.Tests.Component.ReqNRoll.xUnit3`'s `Hooks/TestSetupHooks.cs` and a free port in its `appsettings.componenttests.json`, then `python read-page.py <its Reports/DiagnosticReport.html> 60` | `results/reqnroll-example-page.txt` on 5.35.2, and `-after.txt` on the release | 3.1, 12.3 |
| What each surface says of one log | `dotnet run --project probe -- <empty folder> surfaces` | `results/probe-surfaces.txt`, `-after.txt` on the prototype | 3.3, 3.4 |
| A suite with its steps tracked and no client | the same, `untracked` | `results/probe-untracked.txt`, `-after.txt` on the prototype | 3.2 |
| A run written with its markers and without | the same, `pair` | `results/probe-pair.txt`, `-after.txt` on the prototype | 3.6 |
| What walking the log again for each scenario costs | the same, `cost` | `results/probe-cost.txt` | 10 |
| What `kronikol ingest` says of the wiki's Jest recipe | `INGEST_FIDELITY_PLAN.harness/otel-jest/recipe` run under Jest, its capture given to the published 5.45.4 and to the release | `results/jest-recipe.txt` | 12.3 |
| The classes that already test the code the change touches | `BUILD_ARGS=-p:Neighbours=true facts/run.sh <output> "<first line>"` | `results/neighbours-on-the-prototype.txt` | 7.2 |
| The facts, quickly | `facts/run.sh <output> "<first line>"`: the plan's facts with the classes round them, a fraction of the whole test project | `results/facts-green-on-the-prototype.txt` | 7.2 |
| The facts on an older release's source | `python mutate.py <empty folder> <output> --as <commit>` | `results/facts-red-on-5.35.2.txt`, `facts-red-on-5.45.4.txt` | 7.2, 12.3 |
| One fault at a time | `python mutate.py <empty folder> <output>` | `results/mutations.txt` on the release | 7.2, 12.3 |

`mutate.py` works in a copy, and `facts/run.sh` runs nothing when its build fails: the first red run recorded here was an older build's, and was thrown away.
