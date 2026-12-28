# HYBRIDCACHE_IDENTITY_PLAN harness (#214)

The probes behind `plans/HYBRIDCACHE_IDENTITY_PLAN.md`, run on 2026-12-27 on Windows 11 with the .NET 10 SDK, against Kronikol
5.35.2 from nuget.org unless a file says "prototype". Each probe is a small console project with its results beside it. None
opens a port outside the process, and none writes into the repository.

"Cut" means a fetch whose token can be cancelled, which the default cache runs without its caller's execution context.

| Folder | What it shows | Results |
|---|---|---|
| `p1-repro/` | The issue on a TestServer host: EF Core and a second host inside the factory, the wiki's tracked L2 around it. Every call recorded, with its scenario and source, for each token, with `CaptureBackground` on and off | `r-<cache version>.txt`; `on-prototype/` |
| `p1-track-only/` | The same with `TrackDependenciesForDiagrams` as the only setup call. With the argument `ended` the L2 write is recorded once the request has ended, which is what happens by chance otherwise | `r-published.txt`, `r-prototype.txt` |
| `p3-suggested/` | The issue's suggestion, built as written, and what it does to callers with and without a scenario, a mock, Hybrid 11's overloads and a call after the test's end | `r-<cache version>.txt` |
| `p4-prototype/` | One script on a bare cache and on a carried one, comparing all an application can see, with a bare-against-bare control (A). The traps (B), whose each call is (C), and the cost of a hit and of a fetch (D) | `r-<cache version>.txt` |
| `p5-survey/` | Which assemblies cut a flow: the newest version of each package in one NuGet cache, and ASP.NET Core. Reads IL, loads nothing | `r-survey.txt` |
| `p6-xunit3/` | A real xUnit v3 run with `Kronikol.xUnit3`: the service called by the test itself, and through its endpoint | `r-published.txt`, `r-prototype.txt` |
| `p7-as-uncut/` | Every field five trackers record in a cut fetch, for nine kinds of caller, against the same fetch uncut. `-v` prints every line | `r-prototype-<cache version>.txt` |
| `p8-around-it/` | Around the prototype: an application's own wrapper (Scrutor 4 to 7 and by hand), the issue's own kind of wrapper beside it, the cache's reads for tags, and what a fetch leaves alive | `r-scrutor-<version>.txt` |
| `p9-frameworks/` | A test that calls its service itself, on NUnit 4, MSTest and TUnit | `r-published.txt`, `r-prototype.txt` |
| `r1/` | What the first release was built on: its facts failing on 5.35.2 and on skeletons, the outside review's findings and the hosted services' failing before their fixes, and which fact caught each of the 58 deliberate breaks | `*.txt`, `breaks.tsv` |
| `r1/no-cdn.js` | Not about the cache: why a browser job of the first release's CI failed. Two pages the browser suite wrote, opened with and without the CDN the drawing engine comes from | `r1/no-cdn.txt` |
| `r2/` | What the second release was built on: its facts failing on the first release's code, and those of the review before their fixes; which fact caught each deliberate break; what a hit and a fetch cost | `*.txt`, `breaks.tsv` |
| `prototype/` | `prototype.patch`, on `16559d9f`: research, written before any fact, so a reference and not the code to ship. `make-mutants.py` and `run-mutants.sh` break it in 26 ways and run P4 and P7 on each. A P4 line that changed is counted twice, as it was and as it is | `mutations.txt` |

To run them again, from this folder (each project was built and run from here on 2026-12-27):

```bash
# on the published 5.35.2
dotnet run --project p1-repro/p1.csproj -p:HybridVersion=11.1.0 -- on          # off, or nothing: CaptureBackground off
dotnet run --project p3-suggested/app.csproj -p:HybridVersion=11.1.0
dotnet run --project p5-survey/p5.csproj -- <NuGet packages folder> <a shared framework's folder>
dotnet run --project p6-xunit3/p6.csproj -p:Which=published
P9_OUT=<a file> dotnet test p9-frameworks/nunit/p9nunit.csproj -p:Which=published   # mstest alike; tunit with dotnet run

# on the prototype: a worktree of 16559d9f with prototype/prototype.patch applied, and src/Kronikol,
# src/Kronikol.Extensions.Grpc and src/Kronikol.Extensions.Kafka built (Debug). Point the HintPath of p4, p6 and p9 at its
# Kronikol.dll
dotnet run --project p1-track-only/p1.csproj -p:KronikolDll=<worktree>/src/Kronikol/bin/Debug/net10.0/Kronikol.dll -- on ended
dotnet run --project p4-prototype/p4.csproj -p:HybridVersion=11.1.0            # -- cost: part D alone
dotnet run --project p6-xunit3/p6.csproj -p:Which=prototype
dotnet run --project p7-as-uncut/p7.csproj -p:HybridVersion=11.1.0 -p:Core=<worktree>/src -- -v
dotnet run --project p8-around-it/p8.csproj -p:ScrutorVersion=4.2.2 -p:Core=<worktree>/src
prototype/run-mutants.sh <scratch dir> <worktree>
```

p7 and p8 are named `formatter-probe`, a name the core lets read its internals.

Keep `bin/**;obj/**` out of each project's default items, as the project files do. MSBuild takes a reference from a `.dll` among
a project's own items before it looks at the hint path, so an old `Kronikol.dll` in another version's output folder is used
without a word. P4 and P7 print the build they loaded.

The costs in P4 are the best of sixty short rounds, taken in turn while other sessions were busy on the same machine.
