# CI_DELIVERY_PLAN harness

The scripts behind the numbers in [`../CI_DELIVERY_PLAN.md`](../CI_DELIVERY_PLAN.md), with the output they printed. Run on
2026-12-27 and 28 on Windows 11, from Git Bash, at Kronikol 5.35.2 (`895980fe`), and on Linux where a file says so.

Two things to know before running any of them:

- **Use a work folder outside the system's temp folder.** Windows' disk cleanup removes files there by their date, which takes the
  package DLLs a build copied. It emptied two of these builds halfway through.
- **A work folder inside a repository needs an empty `Directory.Build.props` and `.targets`** above it. `make.sh` writes the first.

| Folder or file | What it answers | Output |
|---|---|---|
| `matrix/` | Which lines written at the end of a run reach `dotnet test`'s output, for eight runners, green and red, with and without a logger (plan §2.1, §2.4) | `results/matrix-sdk10.txt`, `results/matrix-sdk11.txt` |
| `matrix/through-msbuild.sh` | The same for a testing-platform program that MSBuild starts (§2.1) | `results/through-msbuild.txt` |
| `consumers/` | What the released Kronikol, and then the prototype, get to the output of a real run, for Azure DevOps and GitHub (§2.2, §2.5) | `results/released.txt`, `results/prototype.txt`, `results/templates.txt`, `results/linux.txt` |
| `agentcheck/` | What the Azure Pipelines agent does with a captured output, asked of its own published code (§2.3) | `results/agentcheck.txt` |
| `agentcheck/tool.sh`, `tool-container.sh` | The same for what R1's `kronikol merge` and `kronikol ingest` print, on Windows and in a Linux container job (§5.4) | `results/agentcheck-r1.txt` |
| `agentcheck/frameworks.sh` | The same for what `dotnet test` prints with R2's logger, for each framework under VSTest, green and red (§5.3) | `results/agentcheck-r2.txt` |
| `package-flow/run.sh` | Whether a package's targets reach a test project through another package (§2.4) | `results/package-flow.txt` |
| `package-flow/packed-edges.sh` | R2's own packed package in a consumer's solution, where a run is started in an awkward way: the logger named twice, by the assembly, in the settings, switched off, two projects at once, `dotnet publish` of both (§5.2, §5.3) | `results/packed-edges.txt` |
| `package-flow/consoles.sh` | R2's logger in the consoles of the SDK and of Visual Studio 2022 and 18, and in the ways of starting a run that the lane does not try: a listing, chosen tests, blame, coverage, an adapter path, design mode (§2.7, §5.7) | `results/consoles.txt`, `results/consoles-sdk11.txt` |
| `prototype/prototype.patch` | The design's core as a patch on `895980fe` (§2.5; §5.8 lists where it falls short) | |
| `matrix/edges.sh` | The logger under the awkward ways a run is started, and the two ways it stops one (§2.4, §2.7) | `results/edges.txt` |
| `torn/` | Whether commands from projects that finish together are cut into each other (§2.4) | `results/torn.txt` |
| `fallback-step.sh` | The pipeline step for the runs no logger can speak for (§5.7) | `results/fallback.txt` |
| (a one-off probe) | How xUnit v3's program is started under VSTest, and what names the test project inside a test host (§2.4, §5.1) | `results/process-facts.txt` |

## `matrix/`

```bash
bash matrix/make.sh /c/work/mx10 10.0.405 old            # writes and builds the eight projects and the logger
bash matrix/run.sh /c/work/mx10 sdk10                    # one line per run
ProbeLogger=true bash matrix/run.sh /c/work/mx10 sdk10+logger
DOTNET_ROLL_FORWARD=Major bash matrix/make.sh /c/work/mx11 11.0.101 latest /c/sdk11/dotnet.exe
```

`x2` is xUnit v2, `x3` xUnit v3, `nu` NUnit 4 and `ms` MSTest, all under VSTest. `x3m`, `num` and `msm` are the last three on
Microsoft.Testing.Platform, and `tu` is TUnit. "old" is what Kronikol's templates pin, "latest" each framework's newest release on
2026-12-27. A line reads `x3 sdk10 fail=1 exit=1 hook-ran=1 reached: …`: `console-out` and `console-err` went through `Console`,
`raw-out` and `raw-err` past it, `delivered` through the logger, and `>out` or `>err` is the stream it arrived on. `hook-ran=0`
would mean the end of the run was never reached, so "nothing" beside it would prove nothing.

`Directory.Build.targets` is what a package's targets file would hold, and `logger/` is the first logger prototype.

## `consumers/`

Six projects that use Kronikol the way its templates do, one scenario that passes and one that fails when `PROBE_FAIL=1`.
`kx3m` and `ktu` need a `global.json` beside them with
`"test": { "runner": "Microsoft.Testing.Platform" }`. `measure.sh` runs one with the variables an Azure DevOps or a GitHub job sets and counts the commands in the output. For the
prototype, the same projects take `Kronikol` 5.35.3-p177.2 from a local feed. `linux-run.sh` is what ran in the
`mcr.microsoft.com/dotnet/sdk:10.0` container, with the feed and the projects mounted at `/src`.

`results/templates.txt` is Kronikol's own templates for the frameworks that end a run in other ways (LightBDD, Reqnroll, BDDfy), on
the prototype's core.

## `agentcheck/`

A console program over the agent's own libraries. It loads `Agent.Worker.dll`, `Agent.Sdk.dll` and
`Microsoft.VisualStudio.Services.Agent.dll`, asks the agent's host context for its `IWorkerCommandManager`, and hands it a file line
by line, as `NodeHandler.OnDataReceived` hands it a step's output. The job around it is a stand-in that records. An upload gets as
far as starting: it would connect to `127.0.0.1:9`, and nothing listens there.

The agent is Microsoft's `pipelines-agent-win-x64-5.283.1.zip` from the
[release page](https://github.com/microsoft/azure-pipelines-agent/releases/tag/v5.283.1), SHA-256
`7a01d4ae72e175122256a84f31afc91b43e98e76b98a603a59be9ffb3fe44d04`. Take the files of its `bin` folder, and copy
`bin/en-US/strings.json` to `agentcheck/en-US/`. Neither is in this repository.

```bash
dotnet build agentcheck -c Release -p:AgentBin=C:/work/agentbin
dotnet agentcheck/bin/Release/net10.0/agentcheck.dll C:/work/agentbin <captured output> ...
bash agentcheck/cases.sh <agentcheck.dll> C:/work/agentbin C:/work/cases
```

`--container <host work>=<container work>` plays a container job, `--release` a classic release pipeline and `--restricted` a step
with `target: commands: restricted`.

What it cannot show is what the service does: how the Extensions tab titles a section, and what several uploads to one artifact add
up to. Those are A1 and A2 in the plan's §10.

## `prototype/prototype.patch`

```bash
git apply plans/CI_DELIVERY_PLAN.harness/prototype/prototype.patch      # on 895980fe
dotnet build src/Kronikol.TestLogger -c Release
dotnet build src/Kronikol.xUnit3 -c Release -p:Version=5.35.3-p177.2 -p:PackageOutputPath=C:/work/feed
dotnet pack src/Kronikol -c Release --no-build -p:Version=5.35.3-p177.2 -o C:/work/feed
```
