# What Kronikol tells the CI reaches the CI under `dotnet test` (#177)

**Written:** 2026-12-28, at 5.35.2 (`895980fe`). **Status: green-lit the same day** ("Go with your recommendations and implement
the plan in full"), so every question of §9 is answered as recommended. **Executed:** R1 is 5.38.1 and R2 is 5.39.0, both 2026-12-28; §12
says how they differ from what is planned here.

Evidence labels: **RUN** (measured here by a script in the harness), **READ** (in Kronikol's source, `file:line` at `895980fe`),
**SOURCED** (another project's source or documentation, listed with its revision in Appendix B), **INFERRED** (reasoned from
facts, stated by none), **ISSUE** (taken from #177). Everything RUN is on Windows 11 unless it says Linux. Nothing here ran on
Azure DevOps itself: no organisation is reachable from this machine. In its place, captured output was handed to the Azure
Pipelines agent's own published code (5.283.1, §2.3). Scripts and outputs are in
[`CI_DELIVERY_PLAN.harness/`](CI_DELIVERY_PLAN.harness/README.md).

#177 reports that under `dotnet test` on Azure DevOps the job summary and the reports upload never reach the pipeline, because
Kronikol prints them from inside the test host, whose output `dotnet test` keeps. It offers two fixes: a `kronikol` command that a
pipeline step runs after the tests, or a fixed file and a documented step that uploads it.

The symptom is real. The cause is described too broadly, and both fixes accept something that is not so: that nothing in the
packages can speak from the right process. One small part can.

## 0. Summary

1. **The issue is valid (RUN).** At default verbosity the released 5.35.2 gets no line to the step from a red or a green run of
   xUnit v2, xUnit v3 or NUnit 4. The real agent, given that output, acts on none of it (§2.2, §2.3).
2. **"The test host swallows it" is not the whole rule (RUN).** Whether a line arrives depends on the runner, the stream, the
   verbosity and whether the run failed. A red MSTest run delivers today, and so do red xUnit v3 and TUnit runs on
   Microsoft.Testing.Platform; green ones do not. The issue measured five settings on xUnit v3 alone, the one framework whose tests
   run in a further process under VSTest (§2.1).
3. **It was known (READ).** `AZURE_DEVOPS_PARITY_PLAN.md` measured the same thing as its F1 on 2026-09-27, across every
   framework, and planned a pipeline template for it (roadmap 1.14 and 2.4, waiting on D27). #177 was filed without it.
4. **The underlying problem: Kronikol speaks from a process whose stdout belongs to someone else (§3).** `vstest.console` owns the
   step's stdout, and it loads extensions. Kronikol has never had one there.
5. **A VSTest logger in the package fixes it with no pipeline change (RUN).** The test host leaves its lines for the logger, and
   the logger prints them. The package's own MSBuild targets register it on CI. A prototype built from this source delivered the
   summary and the upload on red and green runs of all four VSTest frameworks, on Windows and Linux, and the real agent took both
   commands from every run (§2.5). The logger alone did the same on SDK 11 with each framework's newest release (§2.4). GitHub's
   `::notice` arrives the same way. JetBrains' TeamCity adapter has registered a logger like this since 2017 (SOURCED).
6. **Delivering what is printed today would do harm (RUN).** Nobody has heard these lines, so nobody has found what is wrong with
   them. The agent fails a step over a command it cannot carry out. Today's summary command does that in a container job, and the
   upload command does it in a classic release. `kronikol merge` prints both where they are heard, and `kronikol ingest` the first,
   so for them these are live defects. And the default artifact name is the one Kronikol's own wiki tells people to publish under,
   so the two would collide (§2.6). So the content is fixed first (R1, a patch) and the delivery second (R2, a minor).
7. **What is left needs a pipeline step (RUN).** A green run on Microsoft.Testing.Platform under SDK 10, a test assembly run
   without its project, and a step in restricted mode. §5.7 has a tested step for them. A new `kronikol` command is not needed.

An independent review of the first draft found eighteen faults, among them the name collision, commands cut in two when projects
finish together, and a runsettings option that would have made the logger stop a run. §12 says what it changed.

## 1. The report, claim by claim

| # | #177 says | Verdict | Evidence |
|---|---|---|---|
| 1 | The summary and the uploads are logging commands on stdout, written at the end of the run | **Holds** | READ `CiSummaryWriter.cs:28-33`, `CiArtifactPublisher.cs:73-89` |
| 2 | With default options that is a failing run's "Debug this run"; with `WriteCiSummary`, the whole summary | **Holds** | READ `ReportGenerator.cs:807-831`, `:873-881` |
| 3 | The agent acts on a command only when it reaches the step's own stdout | **Half.** It reads stderr too, and finds `##vso[` anywhere in a line | SOURCED (agent `NodeHandler.cs:189-190`, `Command.cs:43`) |
| 4 | Under `dotnet test` the test host swallows what a library writes at the end of a run | **Too broad.** True for xUnit v3 and NUnit 4 under VSTest, for xUnit v2 below `--verbosity normal`, and for green runs of MSTest and of the testing platform. Not true for a red MSTest run, or a red xUnit v3 or TUnit run on the platform | RUN §2.1, §2.2 |
| 5 | None of five settings lets a line through, `VSTEST_DISABLE_STANDARD_OUTPUT_CAPTURING=1` among them | **True of xUnit v3, and of what Kronikol prints under NUnit 4.** With that variable, or at `normal`, xUnit v2's and MSTest's arrive | RUN §2.1, §2.2 |
| 6 | Nothing says why | **Holds.** The docs have said so since 4.19.7; the run itself says nothing | READ |
| 7 | The commands do arrive from `kronikol merge`, `kronikol ingest` and a directly run MTP host | **Arriving is not working.** From the first two the summary fails the step in a container job (§2.6). `kronikol ingest` has no option to upload. A green TUnit run under `dotnet run` prints none | RUN §2.2, §2.3 |
| 8 | What works today: a publish task, and a step that echoes `task.uploadsummary` for `CiSummary.md` | **Only when the file is there.** When the tests did not build, or `WriteCiSummary` is off, the echo fails the step itself | RUN §2.3, case 01 |
| 9 | Option 1: a `kronikol` command run by a step | **Would work, at a price per pipeline.** Most of it exists: `kronikol merge --ci-summary --publish-artifacts` prints both from its own stdout. It refuses a default report, which lacks `GenerateMergeableData` | RUN |
| 10 | Option 2: a fixed file and a documented step | **Would work, at the same price** | §4 |
| 11 | Option 1 could carry GitHub's `::notice`, which "never arrives there under `dotnet test`" | **The `::notice` can arrive without a command** (§2.5), and does already from a red testing-platform run | RUN §2.2 |

The 4.20.6 audit went further than the issue: "Nothing in the code can carry it there" (`CI_SUMMARY_AUDIENCE_PLAN.md` G16). §2.4
shows something can.

## 2. What was measured

### 2.1 Which lines reach the step (RUN)

Eight small projects, one per runner, each with a hook at the end of the run that writes a line four ways: through `Console.Out`,
through `Console.Error`, and past both to the raw streams (`matrix/`). SDK 10.0.405, the versions Kronikol's templates pin.

| Runner | Green, default | Red, default | `--verbosity normal` | Capturing off |
|---|---|---|---|---|
| xUnit v2, VSTest | nothing | nothing | all four | stdout |
| xUnit v3, VSTest | nothing | nothing | stderr only | nothing |
| NUnit 4, VSTest | `Console.Error` | `Console.Error` | all but `Console.Out` | `Console.Error`, raw stdout |
| MSTest, VSTest | nothing | `Console.Out`, `Console.Error` | red: all; green: raw only | both, and raw stdout |

| Runner on Microsoft.Testing.Platform | `dotnet test`, green | `dotnet test`, red | `dotnet run`, green | `dotnet run`, red |
|---|---|---|---|---|
| xUnit v3 | nothing | all four | all four | all four |
| NUnit 4 | nothing | all but `Console.Out` | all but `Console.Out` | all but `Console.Out` |
| MSTest | nothing | all four | raw only | all four |
| TUnit | nothing | all four | raw only | all four |

- **Why VSTest differs.** `vstest.console` redirects the test host's stdout and keeps it. It passes it on as an informational
  message, which the console logger prints at `normal` and above (SOURCED, `TestHostManagerCallbacks.cs:42-50`). An xUnit v3 test
  project is a "stand-alone executable" (SOURCED, xUnit's migration guide), so its tests run in a process below the test host, and
  neither switch reaches that one's stdout.
- **Why red differs from green on the testing platform.** SDK 10's `dotnet test` prints an app's output only when its exit code is
  not 0 (SOURCED, `TerminalTestReporter.AssemblyRunCompleted`). `AZURE_DEVOPS_PARITY_PLAN.md` counted 0 of 6 there because it ran
  green suites.
- **SDK 11 streams a testing-platform app's output as it runs,** green or red, when the app speaks protocol 1.1: from platform 2.3
  (RUN at 2.5.3, all four runners). With an older platform (1.9.1, 2.2.2) SDK 11 behaves as SDK 10 (RUN).
- **NUnit's stderr is not a way out.** It arrives on SDK 10 with adapter 6.2.0, and does not on SDK 11 with 6.4.0 (RUN).
- **The raw stream is the better one for a test program that is its own process.** NUnit, MSTest and TUnit redirect `Console.Out`.
- **Started through MSBuild a testing-platform program is not heard at all.** `TestingPlatformDotnetTestSupport` has the platform's
  MSBuild task start it, with `--internal-msbuild-node`, and what it prints goes to a log file, red or green, unless the project sets
  `TestingPlatformCaptureOutput` to `false` (TUnit's package does). On the .NET 10 SDK a platform from 2.0 on refuses this, and one
  before it does not: xUnit v3 3.2.2 on platform 1.9.1 ran, and nothing arrived (RUN, `results/through-msbuild.txt`, with the .NET 8
  and 9 SDKs beside it).
- **xunit.v3 4.x is a testing-platform app by default,** and `dotnet test` refuses one in VSTest mode (RUN on SDK 11; the check in
  the platform's targets reads "10 and later"). Its users move to the second table, so both modes matter.

### 2.2 The released package (RUN)

Kronikol 5.35.2 from nuget.org, one passing and one failing scenario, `WriteCiSummary` and `PublishCiArtifacts` on, the variables
an agent sets. "Commands" counts lines that reached `dotnet test`'s output.

| Project | Red, default | Green, default | Red, `--verbosity normal` |
|---|---|---|---|
| xUnit v2 | 0 | 0 | 1 summary, 39 uploads |
| xUnit v3 | 0 | 0 | 0 |
| NUnit 4 | 0 | 0 | 0 |
| MSTest | 1 summary, 15 uploads | 0 | 1 summary, 39 uploads |
| xUnit v3, testing platform | 1 summary, 15 uploads | 0 | |
| TUnit, testing platform | 1 summary, 15 uploads | 0 | |

A green TUnit run under `dotnet run` printed none either. (39 is 15 for the run and the rest for two earlier runs kept under the same
build id: 12 and 12.) With GitHub's variables, xUnit v2 and v3 got no `::notice` through and a red TUnit run did.

### 2.3 What the real agent does with it (RUN)

`agentcheck/` loads the agent's published libraries (5.283.1, checked against the release page's hash), feeds a captured output to
its `WorkerCommandManager` line by line, as `NodeHandler` does, and records the outcome. The job around it is a stand-in, and
nothing is sent anywhere.

| Input | The agent |
|---|---|
| xUnit v3, red, released package | acts on 0 lines |
| MSTest and xUnit v3 on the testing platform, red, released package | 16 lines: 1 section, named `ci-summary-491c5585363e4ff1888cac161e3f10cf.md`, and 15 uploads |
| 01, 02: a summary or an upload naming a file that is not there | **step result Failed** |
| 03: a container job, a summary in `/tmp`, where Kronikol writes it today | **step result Failed** |
| 04: a container job, a file under the shared work folder | 1 section |
| 07: a section name holding `:` on a Windows agent | **step result Failed** |
| 08, 09: an artifact name holding `]`, as it is and escaped | **step result Failed**; 1 upload |
| 10: one upload naming a folder | 1 upload; the folders inside it are kept (SOURCED, `FileContainerServer.cs`) |
| an upload in a classic release pipeline | **step result Failed**: "Uploading server artifact is not supported in Release" |
| a section and an upload from a step in restricted mode | nothing taken, one warning each, step result unchanged |

A failed command makes the step fail whatever the tests did (SOURCED, `StepsRunner.cs:465-468`). An upload goes on after the command
is read. The agent waits for it at the end of the step, tries a failed one once more, and then fails the step (SOURCED,
`StepsRunner.cs:408-461`, `FileContainerServer.cs:142-169`). The harness stops before that, so its "uploads" are uploads started.

### 2.4 A logger in `vstest.console` (RUN)

`dotnet test` starts `vstest.console` with no redirection, so it writes straight to the step's stdout (SOURCED, `VSTestTask.cs`).
It loads any `*.TestLogger.dll` lying beside the test assembly (SOURCED, `TestPlatform.cs:202-236`), and the test hosts it starts
inherit its environment.

The prototype logger names a folder in that environment, the test host writes its lines there, and the logger prints them when the
run completes. Ten lines of targets add it to `VSTestLogger`. Every line below arrived, at column 0:

- all four frameworks, green and red, at default verbosity, on SDK 10.0.405 and on SDK 11.0.101 with each framework's newest
  release;
- beside `--logger trx --results-directory …`, which is what `DotNetCoreCLI@2` adds, and beside
  `--logger "trx;LogFileName=results.trx"`, whose parameter survived;
- a first build and test in one command, a solution of three projects, a project with two target frameworks, `-v q`, `--tl:on`,
  `--blame-hang`, a runsettings file with a logger of its own, and one with environment variables (`results/edges.txt`).

`dotnet test x.dll` runs no targets, so nothing arrived; with `--logger kronikol` added, it did.

**An MSBuild target after the tests would need no DLL, and does not work.** One hooked after `VSTest` ran when the tests passed and
did not run when they failed (RUN).

**Projects that finish together cut each other's lines.** `Console.Out` passes text on in pieces of 256 characters. Four programs
printing at once into one stdout, the worst case on purpose: of 7,890 commands an agent would act on, 6,612 were whole. Written as
one raw write each, all 16,000 were (RUN, `results/torn.txt`). A cut path is a missing file, and a missing file fails the step.

**A test host knows which project it runs, with no logger.** The first file in `AppContext`'s `APP_CONTEXT_DEPS_FILES` was the test
project's `deps.json` under xUnit v2, NUnit 4 and MSTest, with a second one beside it, the case #194 is about (RUN,
`results/process-facts.txt`).

**A package's targets reach the test project through an adapter.** Kronikol's adapters depend on `Kronikol` with
`exclude="Build,Analyzers"`, which leaves `buildTransitive` alone. A test project that references only the adapter got the logger
with `TF_BUILD` set and not without (RUN, `package-flow/`).

### 2.5 The whole path (RUN)

The design's core built into this source (`prototype/prototype.patch`), packed, and used by the projects of §2.2:

| Project | Azure DevOps, red | Azure DevOps, green | GitHub, red |
|---|---|---|---|
| xUnit v2, xUnit v3, NUnit 4, MSTest | 1 section, 1 upload | 1 section, 1 upload | the `::notice` |
| xUnit v3 on the testing platform, SDK 10 | 1 section, 1 upload | **nothing** | the `::notice` |

The real agent took one section and one upload from each of the nine runs that delivered, with the step result unchanged. Sections
are named like `Kronikol - kx3 - 00.05.11`, and the upload names one folder holding the project's fifteen files.

A green TUnit run under `dotnet run`, which prints nothing with the released package, delivered both commands and the pointer. Under
SDK 10's `dotnet test` it stayed silent, as the table's second row does.

**On Linux the same** (Ubuntu 24.04, SDK 10.0.401, in a container): every cell of the table came out alike, and no folder of the
logger's was left behind.

**The adapters that end a run in other ways deliver too.** Kronikol's own templates for LightBDD (xUnit v2 and v3), Reqnroll (xUnit
v2 and v3), BDDfy and MSTest, on the prototype's core with 5.35.2's adapters, each printed the pointer once at default verbosity.

### 2.6 What is wrong with what is printed today

| # | Fault | Effect | Evidence |
|---|---|---|---|
| F1 | The summary is posted from the system's temp folder (`CiSummaryWriter.cs:30`). A container job shares the agent's own temp folder and not that one | The step **fails**. Live today from `kronikol merge` and a red `kronikol ingest`, and from a red run that delivers | RUN case 03; SOURCED `ContainerOperationProviderEnhanced.cs:631` |
| F2 | The upload is printed in a classic release pipeline too | The step **fails** | RUN; SOURCED logging commands page |
| F3 | Files of `runs/` and `attachments/` are sent with a `containerfolder` other than the artifact's (`CiArtifactPublisher.cs:87`), so one artifact is linked to several places | Probably fails with "already exists": one report says so, and no public script found sends two | INFERRED, §10 A3 |
| F4 | One command per file | 15 for a run of two scenarios, 39 with two earlier runs kept; each is an upload task and a link | RUN |
| F5 | Every project uploads to the same paths (`TestReports/TestRunReport.html`) | Two test projects in a build leave one artifact with files of both | READ `CiArtifactPublisher.cs:77` |
| F6 | `CiArtifactName` goes into the command as it is | A `]` in it **fails** the step; a `;` cuts the name short | RUN case 08; SOURCED `Command.cs:84-92` |
| F7 | The section is named after a temporary file | `ci-summary-` and 32 hex digits | RUN |
| F8 | The temporary copies are never deleted | One file a run stays on a self-hosted agent | READ, RUN |
| F9 | The text says the files "are in this build's `TestReports` artifact" whether or not the upload was heard | A false statement in the summary | READ `RunSummaryConsoleWriter.cs:423-426` |
| F10 | The default artifact name, `TestReports`, is the name the wiki's own publish step uses (`CI-Artifact-Upload.md:230`), and for six months that page said the option was all Azure DevOps needed | Where both are in place, the publish step would meet a name already taken, once the upload arrives. `PublishPipelineArtifact@1` fails on one | READ; SOURCED (azure-pipelines-tasks#12718, #12854) |

### 2.7 How a logger could hurt a consumer (RUN)

- **VSTest stops the run over a logger it cannot find:** "Could not find a test logger with AssemblyQualifiedName, URI or
  FriendlyName 'kronikol'", exit 1, no test run. The targets register it only when its file is there or is about to be built. With
  the file taken away and `--no-build`, the prototype's run was untouched.
- **It cannot find one lying beside the test assembly** when a runsettings file sets `TestAdapterLoadingStrategy` to `Explicit`: the
  same message, and no test run (RUN, `results/edges.txt`). The same goes for a `DesignMode` that is true, from a file or after `--`
  (RUN, `results/consoles.txt`): VSTest then takes the caller for an IDE, which says where its extensions are.
- **A test platform that takes no logger warns about one.** Microsoft.Testing.Platform 1.9.1, started by MSBuild, prints MTP0001 when
  `VSTestLogger` is set, and `-warnaserror` makes that an error (READ, its targets file; RUN by the reviewer).
- **It stops the run over a logger that throws while starting** (SOURCED, `TestLoggerManager.cs`). The logger must not throw.
- **A mistake in the targets file stops every consumer's build.** The first prototype had `--` inside an XML comment, and all
  five projects failed with MSB4024.

## 3. Root cause

Every line Kronikol says at the end of a run is printed by the process that runs the tests. Under `dotnet test` that process's
stdout is not the step's. `vstest.console` captures it, or `dotnet` does. On GitHub the channels that matter most are files the
runner reads, so this cost only the annotation and the log copy. Azure DevOps has no such file, so there it cost everything.

Three things followed.

- **The channel was treated as given.** 3.1.0 measured the loss and put the durable words in files. Later work corrected the docs
  (4.19.7), told people to paste from the job summary (4.20.6), and planned a pipeline step (the parity plan). The parity plan did
  weigh "a better stdout for the library", but only as reaching for the parent's console or walking up the process tree. Nobody
  asked what else runs in the process that owns the stdout.
- **Nobody heard the lines, so nobody checked them.** §2.6 is what an agent would have shown on the first run.
- **The library cannot tell whether it was heard,** so it can neither say so nor avoid saying the files "are in" an artifact.

Microsoft met the same wall on its testing platform and answered it the same way: its Azure DevOps reporter hands `##vso[...]`
lines from the test app to the process that owns the stdout, over the pipe between them, from protocol 1.2 (SOURCED,
`DotnetTestPassthroughOutputDevice.cs`).

## 4. Options

| Option | Verdict |
|---|---|
| A `kronikol` command a pipeline step runs (the issue's 1) | Works everywhere. Every pipeline has to install the tool and add the step, and the options that are on by default still do nothing until someone does. New surface. **Not needed** once the logger is there |
| A fixed file and a documented step (the issue's 2) | The same cost per pipeline without the tool. **Kept as the fallback** (§5.7) |
| **A VSTest logger the package registers on CI** | No pipeline change, every VSTest framework, red and green, and GitHub's annotation too. Its cost is a part that runs inside the consumer's test run (§2.7). **Chosen** |
| An MSBuild target after the tests | Ruled out: does not run when tests fail (RUN) |
| `Console.Error`, or a framework's own message channel | Different in each framework, and NUnit's no longer arrives on the newest stack (RUN) |
| Turning VSTest's capturing off, or raising the verbosity | Does nothing for xUnit v3 (RUN), and changes everything else the step prints |
| A Microsoft.Testing.Platform extension | On SDK 11 the raw stream already arrives, and on SDK 10 the platform has nothing to forward through. The API also moved under the prototype: `AddTestSessionLifetimeHandle` is an error in 2.5.3 (RUN) |
| The REST API with `System.AccessToken` | The pipeline has to map the token, and `CROSS_RUN_HISTORY_PLAN.md` §14 keeps provider calls out of the library |

## 5. The design

### 5.1 Where a run-end line goes

One internal class, `RunEndOutput`, is asked once a run and has two methods. `Command` writes one of Kronikol's own CI commands as
it is. `Say` writes anything else, and first breaks what a CI would read as a command: `##vso[` and `##[` anywhere, as `OneLine`
does today (`RunSummaryConsoleWriter.cs:718`), and a `::` that is the first thing on a line after any blanks, which `OneLine` does
not. That matters more once these lines are delivered, because they then reach an agent for the first time.

The lines go to the first of these that applies:

1. **A logger is listening** (R2). `KRONIKOL_RUN_END` names a folder whose `sources` file lists the run's test assemblies, and one
   of them lies in this process's base directory. The lines go to a file of this process's own in that folder, and nowhere else, so
   none is printed twice. A program a test started inherits the variable too, but has no such assembly beside it, so it keeps its
   lines to itself. The match is by file name: comparing whole paths would miss a short (`RUNNER~1`) or linked one, in silence. It
   decides only whether to listen, never what the project is called.
2. **Under VSTest with no logger.** `Console.Out`, as today. The entry assembly is `testhost`, or, for xUnit v3, the program was
   started with the `@@ <file>` argument its adapter uses (RUN, `results/process-facts.txt`). That adapter reads the raw stream for
   its own messages, so nothing else may be written there.
3. **Any other program that runs tests, on CI.** The raw stdout stream. This alone makes a green TUnit, MSTest or NUnit run under
   `dotnet run` deliver, and every testing-platform run on SDK 11 with platform 2.3 or later. A program that runs tests is one with
   a framework in it: `Microsoft.Testing.Platform` or `xunit.v3.core` is loaded.
4. **Anything else.** `Console.Out`, as today: off CI, and in a program that runs no tests. `kronikol ingest` is one, and so is a
   program of the consumer's own that calls `IngestPipeline`. If it has put another writer in the console's place, say to keep its
   stdout for its own output, it means Kronikol's lines too.

**A command is always one raw write of its own,** a line break before it and after it, by the logger and by rule 3 alike (§2.4).

**What goes through it:** the CI commands, the debug section, the pointer with GitHub's annotation, and warnings. The counts printed
on every run ("Report diagnostics: 40 log entries…") stay on `Console.Out`. Both come from one list of strings today, told apart by
how they start (`Warning:`, `⚠`). One that starts so is a count all the same: that the span store is empty, which every suite that
records no spans is told on every run, since the option behind it is on by default. **So a green run on CI prints one line a
project,** the pointer, as its option has always said, and a line for each warning about that run.

**A failure to write costs the lines, never the run.** Every write is caught, and falls to `Console.Out`.

`kronikol merge` and `kronikol ingest` own their stdout and keep writing to it.

### 5.2 The logger

`src/Kronikol.TestLogger`, one file, `netstandard2.0`, with no dependency but the test platform's object model, which
`vstest.console` supplies. It is not a package. `Kronikol` carries it under `tasks/netstandard2.0/`, as
`Kronikol.AssertionTracking` carries its weaver. Its name for `--logger` is `kronikol`.

- **Start:** name a folder in the system's temp folder in the variable. VSTest raises a logger's events on a thread of its own, so by
  the first of them a test host's environment may be settled.
- **Run start:** make the folder, write the code page the logger prints in to `encoding`, and the run's test assemblies to `sources`.
  The library settles a name for the console that prints it (§5.4), and that is the logger's: xUnit v3's program sets UTF-8 for its
  own. Not before: a listing starts a logger too, and
  hears of no run, so its folder would stay.
- **Run complete:** print every file's lines, each command as a raw write of its own (§5.1), then delete the folder. The line break
  before a command is also what GitHub needs, which reads one only at the start of a line.
- **It never throws.** Every entry point catches everything.

It composes nothing. The library writes the finished lines, so the logger does not change when they do. A line that starts with
`##vso[` or `::` is a command, since `Say` has broken every other.

### 5.3 How it is registered

`Kronikol.targets`, in both `build/` and `buildTransitive/`:

- copies the DLL beside the test assembly when `IsTestProject` is true;
- adds `;kronikol` to `VSTestLogger` in a target before `VSTest`. It has to be a target: a logger named on the command line makes
  the property global, and only a target can add to it (RUN);
- does so on CI only (`TF_BUILD` or `GITHUB_ACTIONS`), under `--no-build` only when the DLL is in the output, and not at all when the
  run's settings file or its command-line settings name `TestAdapterLoadingStrategy` or set `DesignMode` to true, where VSTest does not
  look beside the test assembly (§2.7);
- leaves a project alone that MSBuild runs on Microsoft.Testing.Platform (`TestingPlatformDotnetTestSupport`). That platform brings a
  `VSTest` target of its own, and 1.9.1 warns about a logger in it (MTP0001), which `-warnaserror` makes an error.

One property, `KronikolTestLogger`, says whether the logger is registered: unset, on CI only; `true`, everywhere; `false`, never.
MSBuild reads it from the environment too, so a pipeline can set it as a variable. It does not silence Kronikol: what rule 2 prints
still arrives where it arrives today. The options for the summary, the section and the pointer do that. No package is added, so no
consumer's lock file changes.

### 5.4 What Azure DevOps is handed (R1)

- **Only paths the agent can see.** Everything handed over is copied into a new folder under `AGENT_TEMPDIRECTORY`, "a temporary
  folder that is cleaned after each pipeline job" (SOURCED), which container jobs share. **When that variable is missing, or names
  no folder here, no command is printed.** That is the case in a `docker run` of the consumer's own, and in a build elsewhere that
  sets `TF_BUILD` for its side effects. A command there could only fail the step.
- **One upload, one folder:** `##vso[artifact.upload containerfolder=<name>;artifactname=<name>]<folder>`, holding the files the list
  names today, with `runs/` and `attachments/` inside it. This ends F3 and F4. A file that cannot be copied costs itself and a
  warning, not the upload. The folder is made before anything is said about what will be in it, so one that cannot be written is
  found out while the text can still say so.
- **An artifact of the run's own:** `TestReports-Shop.Tests-net10.0`, which is `CiArtifactName`, the project and its framework; then
  the stage, the job and the leg of its matrix (`SYSTEM_STAGENAME`, `SYSTEM_PHASENAME`, `SYSTEM_JOBNAME`), each left out at its
  default, but for an unnamed job's leg, which is `Job-linux`, since a job beside it may be named `linux`; and `attempt2`, by the
  highest of the stage's, the phase's and the job's counters. The first draft took `Agent.JobName`.
  That is the job's display name (SOURCED, `JobRunner.cs:190`), and an artifact belongs to the whole build, so two stages that run one
  job would have shared a name. The three identifiers and their defaults (`__default`, `Job`, `__default`) are read off two public
  dumps (actions/runner-images#1082, cake-build/cake#2608). The legs of a matrix are its keys, and the slices of `parallel: 3` are
  `Job1` to `Job3` (SOURCED, `ParallelExecutionOptions.cs` in actions/runner v2.160.0, which still held the server's own library), so
  no two jobs of a build are named alike. A server that sends none of them still sends the display name. A
  second run of the project in the same job, with another filter say, adds `-2`: a taken name is a file made with "create new" in the
  temp folder, which one job has to itself, under the build's and the job's ids, since what a container's root user leaves there the
  agent cannot remove. No limit is documented for a name's length, so one is cut at 120 characters and ends in a
  hash of the whole. A letter the console's encoding lacks is a `_`, settled before the name is claimed or said, with a hash that
  keeps two such projects apart. The files lie at the artifact's root. No two uploads share a name, so nothing is overwritten (F5) and nothing
  meets the name of a publish step (F10), whatever the service does with a name used twice. Microsoft's own reporter names one
  artifact per project and framework in the same way.
- **A merge keeps `CiArtifactName` as it is,** and so does the public `CiArtifactPublisher.Publish` with the name it is given.
- **The project's name** is the test program's; under VSTest, the one `APP_CONTEXT_DEPS_FILES` names (§2.4); then the suite; then
  `tests`.
- **No upload in a classic release:** only where `SYSTEM_HOSTTYPE` is `build`. `PublishBuildArtifacts@1` refuses there too. The agent
  sets that variable for every step and fails an upload where it is anything else, so where it is missing the process was given a
  part of the agent's variables, as by a `docker run` that passes the folder: it knows neither that it is in a build nor in which
  job, and nothing is uploaded.
- **A named section:** `##vso[task.addattachment type=Distributedtask.Core.Summary;name=Kronikol - Shop.Tests net10.0]`,
  the long form Microsoft's own reporter uses. The job and the attempt join it as they join the artifact, and a second run of the
  project in the job is `… (2)`, by the same claim. A merge's reads `Kronikol - merged report` and an ingest's
  `Kronikol - ingested report`.
  Characters any agent's system forbids in a file name become `_`, in both names.
- **Escaped** as the agent reads it: `%`, `;`, `]`, CR and LF to `%AZP25`, `%3B`, `%5D`, `%0D` and `%0A`.
- **The section beside the report too:** with `WriteCiSummary` off, a red run on Azure DevOps leaves its section in `CiSummary.md`,
  so the fallback step has a file to post under default options. A run with no section takes the last run's away, when that run's
  `Run.json` lists it: an agent of one's own keeps its workspace, and a green report would go up with the red one's section beside it.
- **The text names the artifact** it went to, and the queries a download of it, only when an upload will be printed and is known to be
  heard (F9): by §5.1's first and third rule. By the third, not for a green testing-platform run under `dotnet test`, which the
  .NET 10 SDK drops, nor for a red one told to give a passing run's exit code, nor for one MSBuild started. Such programs are told by
  the `--dotnet-test-pipe`, `--ignore-exit-code` and `--internal-msbuild-node` they were started with.
- **Paths are plain ASCII** below the agent's folder, and where the console's encoding lacks a letter of that folder's own path nothing
  is printed: it would come out as `?`, and a path with one names no file.

Two things in `ReportGenerator` have to move for this. Whether an upload will be printed, and why not, is worked out before the
report is rendered, from the option, the agent's temp folder, the host type and §5.1's rule: the text needs the answer, and the
report's diagnostics are gathered at `ReportGenerator.cs:552`, well before the CI code at `:802`. And the section's file is written
before `Run.json`, which today comes first (`:836`, `:873`), so that the manifest lists it and the upload holds it.

**An upload that fails later fails the test step** (§2.3), as a failing publish step would fail its own. The option is off by default,
and its documentation will say this.

### 5.5 What GitHub gets (R2)

Nothing new in kind. The `::notice`, the log copy of "Debug this run" and the pointer have been documented as going to stdout since
3.1.0 and 3.3.0. Under VSTest they now arrive: for each red project one annotation, one section in the log and the pointer, and for
each green one the pointer's single line.

### 5.6 Saying why

When Azure DevOps was detected and there was something to hand over, but no way to, the run records one `OptionNotApplied`
diagnostic saying which case it is and what to do: no agent temp folder here, or none that can be written or printed; a classic
release, or no word on what this is; VSTest with no logger (rule 2, R2).
It is on the labs page, which the reports folder carries. `kronikol merge` has no such page to write to in time, so it says the same
on stderr and still exits 0, since the merged report is there. The two public methods write it to `Console.Error`.

### 5.7 The step for the rest

| Case | What to do |
|---|---|
| A green run on the testing platform under SDK 10, or under SDK 11 with a platform before 2.3 | the step below with `condition: succeeded()`, since a red run posts its own; or SDK 11 with a current framework |
| `dotnet test x.dll`, `vstest.console`, `VSTest@3` | `--logger:kronikol`, with a colon, which all three take (RUN; with a blank, `vstest.console` takes `kronikol` for a test file and stops): the DLL is beside the test assembly |
| Run settings with `TestAdapterLoadingStrategy`, or `DesignMode` true | the step below, with `condition: succeededOrFailed()` |
| A step with `target: commands: restricted` | the same, in a step that is not restricted. The tests' own step logs two warnings a project |

`fallback-step.sh` posts the summary of every report this build wrote, under its project and framework. It takes a summary only when
the run's own `Run.json` lists it, so one an earlier build left in a kept workspace stays where it is, and it prints nothing when there
is nothing to post, so unlike today's documented echo it cannot fail a step. Over eight layouts it posted the five it should, and
the real agent took them (RUN, `results/fallback.txt`). The reports themselves go up with `PublishPipelineArtifact@1`, as documented.

### 5.8 Where the prototype falls short of this

It falls back to the system's temp folder, prints the upload in a classic release, uses one artifact with a folder per project and
names neither framework, job nor attempt, writes through `Console.Out` in the logger, sends every diagnostic line and breaks no
commands in them, compares whole paths in `sources`, does not look for `TestAdapterLoadingStrategy`, takes the project's name from the
logger, records no diagnostic, leaves the summary's text as it was, and its logger catches only I/O failures.

## 6. Releases

**R1, a patch: what Azure DevOps is handed is right wherever it arrives.** §5.4, §5.1 without its first rule, §5.6 for the agent's
temp folder and the classic release, and the corrections of §8. Bug fixes, nothing new to call. Behaviour the changelog calls out: a
run's artifact carries the project and framework after `CiArtifactName`, with its files at the root; sections have names; nothing is
printed where the agent's temp folder is not visible; a red run on Azure DevOps leaves a `CiSummary.md`; TUnit, MSTest and NUnit
programs run directly on CI print their pointer.

**R2, a minor: it arrives under `dotnet test`.** §5.1's first rule, §5.2, §5.3, §5.5, the rest of §5.6 and the wiki's rewrite. New
surface: the logger's name and the `KronikolTestLogger` property.

**R1 first.** Today F1, F2 and F6 are quiet in most runs because nobody hears them. R2 without R1 would turn those steps red.

What an Azure DevOps user sees on upgrading to R2: a "Debug this run" section on a red run, by default; the whole summary and the
artifact where the options are on; one more line in the log for each green project; and, for someone who added the documented summary
step, the summary twice until the step goes. The changelog says so.

## 7. Tests, red first

**R1**, in `tests/Kronikol.Tests/Reports/`. An oracle, `AgentCommand`, ports the agent's `Command.TryParse` and `Unescape` (105 and
60 lines), so the facts read a command as an agent does. Red on 5.35.2 unless marked.

| # | Fact |
|---|---|
| T1 | The summary and the upload name paths under `AGENT_TEMPDIRECTORY`, for a run and a merge; an ingest's summary does |
| T2 | With no `AGENT_TEMPDIRECTORY`, or one that is not a folder here, no `##vso[` line is printed. A run's labs page says why, a merge's stderr does and it exits 0 |
| T3 | With `SYSTEM_HOSTTYPE=release`, or without that variable, the section is posted and the upload is not |
| T4 | One upload. The staged folder holds exactly the listed files, `runs/…` and `attachments/…` in place; `baseline/` and a stranger's `.cs` are not there (guard); one unreadable file costs itself |
| T5 | A run's artifact is named for its project and framework, with a job's name and an attempt where they are set, and `-2` for a second run in the job; a merge's and the public `Publish`'s are the name given |
| T6 | The section's name carries the same, holds none of `"<>\|:*?\/%;]`, and differs between two runs of a project in a job |
| T7 | `AgentCommand` reads back every name and path given, with `;`, `]`, `%3B` and a CR in them |
| T8 | A red run with the summary off leaves `CiSummary.md` and lists it in `Run.json`; on GitHub it does not (guard) |
| T9 | The text names the artifact only when the upload was printed |
| T10 | A green TUnit program under `dotnet run` prints both commands (0 today); an xUnit v3 one under VSTest writes nothing to the raw stream (guard) |
| T11 | A diagnostic naming a component `##vso[task.setvariable variable=x]y`, or starting a line with blanks and `::error::x`, reaches the output as text |
| T12 | A write that fails costs a warning, and the run still writes `Run.json` |

**R2** needs programs it can turn red and configure, which the example projects are not, and which reach the targets file, which a
`ProjectReference` does not. The harness's `consumers/` become fixtures under `tests/`, one per framework: they take their options and
their failure from the environment, and import `src/Kronikol/build/Kronikol.targets` with the DLL's path overridden.

| # | Fact |
|---|---|
| T13 | xUnit v2, xUnit v3, NUnit 4 and MSTest, red and green, with an agent's variables and `--logger "trx;LogFileName=…"`: one section command and one upload (0 today) |
| T14 | The same with GitHub's variables: one `::notice` at the start of a line on a red run, none on a green one |
| T15 | Off CI nothing is added, and with `KronikolTestLogger=true` the pointer is printed; on CI with `false` no logger is registered. MSBuild is asked in one process for twenty ways to start a run, the two of T16 and §2.7's others among them |
| T16 | With the DLL removed from the output and `--no-build`, and with a settings file naming `TestAdapterLoadingStrategy`, the tests run (both stop without their guard) |
| T17 | The packed `Kronikol` holds the DLL and both targets files, each the file T15 evaluates; the DLL references nothing but netstandard and the object model; no folder of any package is written with a backslash, which a pack on Linux turns into a doubled slash |
| T18 | No adapter's dependency on `Kronikol` excludes `buildTransitive` (guard) |
| T19 | The logger, driven through `TestLoggerEvents`: an unwritable temp folder, a locked file and an empty run throw nothing and print nothing; a listing leaves no folder; a run of chosen tests is for their assembly |
| T20 | Four loggers printing at once into one pipe lose no command (`torn/`) |
| T21 | A process that inherits the variable without the run's test assembly beside it does not write to the folder; one whose base directory is named by another path to the same place does |
| T22 | A CI step in the templates lane packs `Kronikol` and an adapter, builds a consumer on them and finds both commands in its `dotnet test` output (`package-flow/`) |

**Pins that move** (READ): `CiArtifactPublisherTests` (`:49`, `:50`, `:73-79`, `:105`, `:179-180`), `CiSummaryWriterTests` (`:42`,
`:88-89`), `MergeCarriesAttachmentsTests` (`:210`, `:230`), `MergeWritesTheRunOutputsTests` (`:316`), `MissingAttachmentTests`
(`:436`), the Azure DevOps rows of `CiSummaryAudienceTests`, and `CiDebugSectionTests`, which reads `Console.Out` and has to be handed
the writer.

**Mutations each release has to kill.** R1: the system's temp folder back; the visibility check dropped; the release check dropped;
an escape dropped; the framework, job or attempt dropped from a name; a second upload command; `Say` writing its text unbroken; the
`@@` check dropped. R2: the variable not set; the `sources` check dropped; `Console` written as well as the folder; a command written
through `Console.Out`; the `--no-build` guard dropped; the settings-file guard dropped; the property ignored.

**On real services.** GitHub: the four `CiPreview` examples import the targets with R2, and `ci-summary-preview.yml`'s three failing
legs then each carry Kronikol's notice in `gh run view`; today none does. Azure DevOps: `agentcheck/` on the fixtures' output, and
§10's rows if the owner runs the parity plan's S0.

## 8. Records

- **Statements to correct in R1** (each says more than §2.1 supports): `ReportConfigurationOptions.cs:350-359`, `:449-456`, `:464-473`,
  `:483-489`; `RunSummaryConsoleWriter.cs:81-95`, `:230-234`, `:272-285`, `:325-327`, `:510-512`; `FailuresDigestGenerator.cs:26`; `ReportGenerator.cs:813-820`, `:865-871`, `:1047`;
  `CiReader.cs:10-13`, `:48-52`. One is plainly wrong: a `::notice` is not read "from stdout and nowhere else"
  (`RunSummaryConsoleWriter.cs:276`), as GitHub's runner parses stderr too (SOURCED, `ScriptHandler.cs:335-336`).
- **Wiki**, with R2: `CI-Summary-Integration.md` (`:29`, `:71`, the Azure DevOps section from `:161`, `:349-350`),
  `CI-Artifact-Upload.md` (`:5`, `:22`, `:43-46`, `:67`, `:72`, `:97`, the Azure DevOps section, `:252`, `:261`), `Merging-Parallel-Reports.md` (`:122-123`), `Generated-Reports.md` (`:539`, `:1496`, `:1579`),
  `Report-Configuration.md` (`:172`, `:232`), `API-Reference.md` (`:94-95`), and a short section on `KronikolTestLogger`.
- **README** `:160` and `:164`.
- **The wiki's publish step** should name another artifact than `TestReports` now, without waiting for a release (F10).
- **`AZURE_DEVOPS_PARITY_PLAN.md`:** its F1 and the library's half of S1 for it move here. S2's template shrinks to §5.7's cases.
  §4.2's advice to run the tests in restricted mode would now switch delivery off, so it becomes the choice of someone who does not
  want the tests' output to drive the agent at all. F2, F3, F6's tool guard and F11 stay there.
- **`ROADMAP.md`:** 1.14 loses F1; a row for this plan; Appendix C's `CI_SUMMARY_AUDIENCE_PLAN` row loses Q13.
- **`CI_SUMMARY_AUDIENCE_PLAN.md`:** a log line that G16's "nothing in the code can carry it there" was wrong.
- **Kronikol4J:** a ledger line. The port prints the same two commands from the test JVM (`CiSummaryWriter.java:46`,
  `CiArtifactPublisher.java:51`), so F1 to F8 are questions there too. What Gradle and Surefire pass on is not measured.
- **#177:** the comment in Appendix C with R1, and closed with R2.

## 9. Questions for the owner

| # | Question | Recommendation |
|---|---|---|
| Q1 | R1 and R2 as two releases, or one minor | **Two.** R1 fixes steps that fail today and should not wait. R2 puts a new part into every consumer's test run and is easier to take back alone |
| Q2 | Register the logger on CI only, or on every machine | **CI only for now.** Locally it would print the pointer after every `dotnet test`, which is what 3.1.0 wanted it to do and rarely does. It is also a visible change for everyone. Decide it after a release in the field; until then `KronikolTestLogger=true` turns it on |
| Q3 | On GitHub too, or on Azure DevOps only | **Both.** The options already say these lines are printed. The cost is one more line in the log for each green project |
| Q4 | Print nothing when the agent's temp folder is not visible | **Yes.** A command there fails a green step. The diagnostic says what happened |
| Q5 | An artifact of its own for each run (`TestReports-Shop.Tests-net10.0`), or one `TestReports` with a folder per project | **Its own.** A shared one reads better in the list, but it takes the name the wiki tells people to publish under (F10), and it depends on what the service does with a name used twice. A script that fetches a run's artifact by the exact name has to change; a merge's keeps it |
| Q6 | Build the issue's option 1, a `kronikol` command, as well | **No.** §5.7's step covers what is left with nothing installed |
| Q7 | Take F1 out of roadmap 1.14 and do this without waiting for D27 | **Yes.** R1 is a live defect (rule 1), and neither release needs an organisation |
| Q8 | Hold R2 until it has run on a real Azure DevOps organisation | **No.** The agent's own code has judged every command, and no upload shares a name with another. What only the service can show is an upload finishing and how a title looks (A1, A2). An hour on a scratch organisation before R2 would settle both, if the owner has one |

## 10. Assumptions

| # | Assumption | Basis | If wrong |
|---|---|---|---|
| A1 | The Extensions tab titles a section with the attachment's name | INFERRED; Microsoft's reporter calls that name "a friendly title" | The name is only less useful |
| A2 | An upload of a folder to a name nobody else uses succeeds | SOURCED: `PublishBuildArtifacts@1` prints this very command (`publishbuildartifacts.ts:142-159`), and has for years | The test step fails where `PublishCiArtifacts` is on. The parity plan's S0 step A7 shows it |
| A3 | Differing `containerfolder` values for one artifact fail | One search result quoting a docs issue that can no longer be opened | Nothing: the design uses one value |
| A4 | Two sections with one name on one step leave one | INFERRED from the call, which names the record, the type and the name | The number after the name is needless |
| A5 | SDK 10 will not start streaming a testing-platform app's output | SOURCED: `release/10.0.4xx` at `9c9de59bed` does not | The gap in §5.7 closes by itself |
| A6 | VSTest goes on finding loggers beside the test assembly and calling a target named `VSTest` | SOURCED; every logger package relies on the first, and Microsoft's own platform targets hook the second | T13 fails on the SDK that changes it |
| A7 | The runtime goes on listing the application's own `deps.json` first in `APP_CONTEXT_DEPS_FILES` | RUN on .NET 10 for three frameworks | The name falls to the suite, then to `tests`, and two such projects in a job would share an artifact name |

## 11. Found on the way

- **`dotnet test` refuses xunit.v3 4.x in VSTest mode** (§2.1), unless the project sets `IsTestingPlatformApplication` to
  `false` or opts into the testing platform. Kronikol's templates pin 3.2.2 and are not affected. A template that moves to 4.x is.
- **The echo step the wiki gives for the summary fails the step when the file is missing** (§1, row 8). R1's docs can swap it for
  §5.7's step without waiting for R2.

## 12. Log

- **2026-12-28.** Written at the owner's ask to analyse #177 critically and plan a fix for the underlying problem, in worktree
  `C:/Code/Kronikol-177` (branch `plan/177-ado-delivery` at `895980fe`). Nothing in `src/` is changed: the prototype is a patch in
  the harness.
- **2026-12-28, reviewed.** An independent review of the first draft, with the harness and the code before it, named eighteen
  faults. Each was checked before anything changed. It changed the design in these places: an artifact of its own for each run, where
  the draft shared `TestReports` and would have met the wiki's own publish step (F10); each command a raw write of its own, where the
  draft's "one write" was cut into pieces of 256 characters (§2.4); the framework, the job and the attempt in the names; the project's
  name without the logger, so that R1 stands alone; no logger where a settings file names `TestAdapterLoadingStrategy`; the reason
  decided before the report is rendered, and said by a merge too; a failed write or copy that costs only itself; and a fallback step
  that no longer posts an earlier build's summary. It also moved the R2 tests onto fixtures, since the examples can neither be turned
  red nor reach the targets, corrected five statements the evidence did not support, and asked for the edge cases to be scripts
  (`results/edges.txt`).
- **2026-12-28, R1 reviewed.** A second independent review, of R1's code, named eight faults and six suspicions. Each was checked
  against the source, given a fact that failed (27 of 107 did), and fixed. The three that mattered most: the reason printed for a
  container of one's own asked for the temp folder alone, and a pipeline that followed it would have uploaded every leg of a matrix
  under one name, and in a classic release failed its step, so an upload now needs `SYSTEM_HOSTTYPE` (§5.4); a program that is no test
  program and has redirected its console lost Kronikol's lines to its real stdout (§5.1, rule 4); and a merge said its reports were in
  an artifact before it found that the agent's folder could not be written. The others: names claimed before their letters were
  replaced, two sections in one second, an unnamed job's leg and a job of that name, a stranger's `CiSummary.md` taken away, and a
  project called `TestHosting.Tests` taken for VSTest's host. Of the suspicions, `parallel: 3` turned out safe (§5.4), leftovers of a
  container's root user are covered by the ids in a claim, an ignored exit code and an exception while all this is settled are handled,
  and what the service does with a name used twice is still not known, which is why nothing here uses one twice. Read on the way: a
  testing-platform program that MSBuild starts is heard by nobody (§2.1).
- **2026-12-28, R1 released as 5.38.1.** As designed above, with the changes the review made, each written into §5. 91 deliberate breaks,
  each caught, one of them by the new lane alone (`tests/Kronikol.Tests.RunEnd`). The agent's own code took every command of a merge, an
  ingest and a passing TUnit program, on Windows and from a Linux container job (`results/agentcheck-r1.txt`).
- **2026-12-28, R2 reviewed.** A third independent review, of R2's code, named nine faults, and the pull request's own CI two
  more. Each was checked against the source or a real run, and given a fact that failed first where one could. Three could fail a
  consumer's step: a logger named to a testing platform that takes none (MTP0001), run settings with `DesignMode` true (§2.7), and
  the advice to write `--logger kronikol`, which `vstest.console` takes for a test file (§5.7). A listing left the logger's folder
  behind, a green run said that it had no spans, and the README promised that no pipeline needs a step. From CI: packed on Linux,
  as releases are, the logger lay in `tasks/netstandard2.0//`, and so did the weavers' files in every release before; and the
  logger's own facts moved the temp folder of the builds the lane started beside them. What the review had not got to was run
  afterwards (`results/consoles.txt`): the logger works in the .NET Framework `vstest.console.exe` of Visual Studio 2022 and 18,
  which Azure DevOps' `VSTest` task starts, and its file is skipped there when the task's default pattern takes it for a test
  assembly. A listing, `--blame`, code coverage, an adapter path of the caller's own, two assemblies in one run and MSBuild's own
  output mode are right too. So is all of it on the .NET 11 SDK, with each framework passing and failing and a `net11.0` suite on
  the packages alone (`results/consoles-sdk11.txt`). The first CI logs with the logger in them showed a line nobody had read: the
  warning about components that were never invoked named every unused instance, one name 18 times over in an example suite, also
  where another of that name was used. It names a component once now, and only where no instance of it was used, as the diagnostic
  report has done. Left as it is: publishing a test project that refers to another on a different Kronikol version finds two files
  for one path (NETSDK1152), as it does for the test adapters.
- **2026-12-28, R2 released as 5.39.0.** As designed above, with the changes the review made, each written into §2.7 and §5. The lane runs
  the four frameworks with a real `dotnet test`, 36 cases in all; 47 deliberate breaks, each caught; and the agent's own code took one
  section and one upload from each of the eight runs (`results/agentcheck-r2.txt`). What is left is §5.7's step, and A1 and A2 of §10,
  which need a real organisation.

## Appendix A. Harness

[`CI_DELIVERY_PLAN.harness/README.md`](CI_DELIVERY_PLAN.harness/README.md) says what each script answers and how to run it.

## Appendix B. Sources

Read on 2026-12-27 and 28, at these revisions.

| Project | Revision | Read for |
|---|---|---|
| `microsoft/azure-pipelines-agent` | `b148a697c5`; binaries 5.283.1 | `Command.cs`, `WorkerCommandManager.cs`, `TaskCommandExtension.cs`, `ArtifactCommandExtension.cs`, `FileContainerServer.cs`, `ExecutionContext.cs`, `StepsRunner.cs`, `CommandStringConvertor.cs`, `ContainerInfo.cs`, `ContainerOperationProviderEnhanced.cs`, `TempDirectoryManager.cs` |
| `microsoft/azure-pipelines-tasks` | `db0cb1d8c8` | `DotNetCoreCLIV2/dotnetcore.ts`: `--logger trx --results-directory`, or `--report-trx` on the testing platform. `PublishBuildArtifactsV1/publishbuildartifacts.ts`: the upload command, and its refusal outside a build. Issues [#12480](https://github.com/microsoft/azure-pipelines-tasks/issues/12480), [#12854](https://github.com/microsoft/azure-pipelines-tasks/issues/12854) |
| `microsoft/vstest` | `7854928637` | `VSTestTask.cs`, `Microsoft.TestPlatform.targets`, `TestPlatform.cs`, `TestLoggerManager.cs`, `TestHostManagerCallbacks.cs` |
| `dotnet/sdk` | `release/10.0.4xx` `9c9de59bed`, `release/11.0.1xx` `b71cd8a638` | `TestApplication.cs`, `TerminalTestReporter.cs`, `CliConstants.cs`; the change that streams output is `ea67ffb778` (2026-06-17) |
| `microsoft/testfx` | `8f90b18cde` | `AzureDevOpsSummaryReporter`, `AzureDevOpsArtifactUploader`, `DotnetTestPassthroughOutputDevice.cs` |
| `actions/runner` | `main`, read 2026-12-27 | `ActionCommand.cs`, `ScriptHandler.cs`, `OutputManager.cs` |
| `JetBrains/TeamCity.VSTest.TestAdapter` | `d6b2df6e00` | `TeamCity.VSTest.TestAdapter.props`, in the repository since 2017-08-15: sets `VSTestLogger` when it runs under TeamCity and no logger was named |
| `Tyrrrz/GitHubActionsTestLogger` | `7a21fa4237` | a line break before a command, "to make sure there is no preceding text" |

Microsoft Learn: [predefined variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/build/variables) (`Agent.TempDirectory`:
"A temporary folder that is cleaned after each pipeline job"; `Agent.JobName`: "usually `Job` or `__default`, but in multi-config
scenarios, it's the configuration"), [logging commands](https://learn.microsoft.com/en-us/azure/devops/pipelines/scripts/logging-commands)
("Artifact publishing is not supported in Classic release pipelines"),
[PublishPipelineArtifact@1](https://learn.microsoft.com/en-us/azure/devops/pipelines/tasks/reference/publish-pipeline-artifact-v1)
("wildcards are not supported"). xUnit: [migrating to v3](https://xunit.net/docs/getting-started/v3/migration) and the
[v3 4.0.0 release notes](https://xunit.net/releases/v3/4.0.0).

## Appendix C. Draft comment for #177

> Confirmed, with a correction to the cause. On the released 5.35.2, xUnit v2, xUnit v3 and NUnit 4 get nothing to the step under
> `dotnet test` at default verbosity. A failing MSTest run does get both commands through, and so do failing xUnit v3 and TUnit runs
> on Microsoft.Testing.Platform. Passing ones do not.
>
> The commands are printed by the test host, and `vstest.console` is the process that writes to the step. It loads loggers, so the
> fix is a small logger in the Kronikol package, registered on CI by the package's own targets. No pipeline step is needed. It
> carries GitHub's annotation too. Neither option in the issue is needed for that, though a documented step stays for the few cases
> a logger cannot cover: a passing Microsoft.Testing.Platform run on the .NET 10 SDK, a test assembly run without its project, and a
> step in restricted mode.
>
> Something has to be fixed first. The Azure DevOps agent fails a step when a command names a file it cannot see. Kronikol posts the
> summary from the system's temp folder, which a container job does not share, so `kronikol merge` can already fail a step there.
> The upload also uses the artifact name our own wiki tells people to publish under. That is a patch release. The logger is the minor
> release after it.
>
> Plan: `plans/CI_DELIVERY_PLAN.md`.
