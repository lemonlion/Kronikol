# query.cs and the repository it is built in: #114

**Written:** 2026-12-27 and 28, at 5.35.2 (`main` at `895980fe`). **Status: executed 2026-12-28 as 5.38.2**, on the owner's word of that
day: "Go with your recommendations and implement the plan in full". Every question of §8 is answered as recommended. §10 is the record of
the work, and where it differs from what the plan expected, §10 is right.

Evidence labels: **RUN** (measured here by a script in
[`QUERY_SCRIPT_ISOLATION_PLAN.harness/`](QUERY_SCRIPT_ISOLATION_PLAN.harness/README.md)), **READ** (in the source, `file:line` at
`895980fe`, or in the document named), **INFERRED** (reasoned, stated by nobody), **ISSUE** (taken from #114).

Every run writes `query.cs` beside its report, so that `dotnet run --file query.cs -- summary .` answers as `kronikol query` does
with nothing installed. #114 reports that in a repository with central package versions and two feeds, the first run prints
NuGet's NU1507 twice ahead of the answer, so a `--json` answer does not parse. It asks for one more line in the script:
`#:property ManagePackageVersionsCentrally=false`.

**The report is right in every detail I could test. The line it asks for is the wrong fix:** tried under the settings of 102 public
repositories with central versions, it mends none and stops the script in 23 where it answers today, among them Polly, Avalonia,
Jellyfin and Roslyn. And the warning is the mildest sign of a wider fault. In some ordinary repositories the script does not print
an extra line. It never answers at all.

## 0. Summary

1. **#114 holds (RUN).** Two lines of NU1507 on stdout, exit 0, on six SDKs on Windows, 10.0.100 to 11.0.101, and on Linux (10.0.401).
2. **Its suggested line breaks working scripts (RUN).** Of the 102 sampled repositories with central versions, 32 name packages for
   every project in `Directory.Build.props` without a version, most often analyzers. Switch central versions off, and the build stops
   with NU1015 (§2.2).
3. **The underlying problem (§3): the SDK builds `query.cs` as one more project of the consumer's repository.** Whatever that
   repository gives its projects, the script gets: packages, usings, source files, frameworks, checks. The script defends itself
   with `#:property` lines, one for each failure somebody has met. A property can change a value. It cannot take away a package.
4. **What that costs today (RUN).** Of the 226 sampled repositories that hand a script any build file, 15 stop it for certain and 4
   print into its answer. In 37 its build writes files into the repository. It also needs the network where a repository gives every
   project a package, which the documents say it never does.
5. **No line in the script can fix it (READ).** The switch has to be set before the SDK is imported, and a script's lines come after.
   The SDK's maintainers say so, and have an isolated mode only as an idea (dotnet/sdk#52804).
6. **The fix (§4) is a second small file.** MSBuild reads the nearest `Directory.Build.props` and no other, so one beside `query.cs`
   keeps the repository's away. Microsoft's page on such scripts recommends it, and Roslyn does it for a script of its own. With it ours
   answered in all 226 repositories, on .NET 10 and on .NET 11, and wrote nothing into any.
7. **The script's lines stay,** for the one place the file must not go: a repository's own root, where `kronikol merge` writes unless told
   otherwise. Three more keep NuGet's feeds, which no build file can keep out, from printing into the answer or stopping the script.
   That closes #114 there too.
8. **One patch release.** No command changes, and nothing public is added. Three questions for you are in §8.

## 1. The report, checked

Each statement of #114, tried again on Windows and in a Linux container (`issue.txt`, `claims.txt`):

| #114 says | |
|---|---|
| The first run prints NU1507 twice on stdout, nothing on stderr, exit 0 | **Right**, on SDK 10.0.100, 10.0.116, 10.0.204, 10.0.300, 10.0.405 and 11.0.101 |
| Later runs print only the answer | **Right.** It comes back when a build file above the script changes, not when a test run writes the same `query.cs` again |
| No warning with a local folder as the second source | **Right** |
| `ImportDirectoryPackagesProps=false` lands too late; `-v q` changes nothing | **Right** |
| `NoWarn=NU1507` and `ManagePackageVersionsCentrally=false` both silence it | **Right**, in the issue's own small repository |
| "The script references no packages, so central versions have nothing to manage there" | **Not in general.** It references whatever the repository gives every project (§2.2) |

Two things it does not mention. Under `MSBuildTreatWarningsAsErrors` the same NU1507 is an error, and the script stops on every run.
And the test that should have caught #114 turns central versions on but names no feeds (READ:
`QueryScriptEndToEndTests.cs:209-215`), so whether NuGet warned depended on the machine it ran on.

## 2. What was measured

### 2.1 One setting at a time (RUN)

22 small repositories, each with one thing repositories have, in three forms: the script as 5.35.2 writes it, with #114's line, and
with the file of §4 beside it (`matrix.txt`, SDK 10.0.405).

| The repository has | Today | #114's line | The file beside it |
|---|---|---|---|
| Central versions, two feeds (#114) | prints NU1507 x2 | clean | clean |
| the same, and MSBuild warnings as errors | **stops**, NU1507 | clean | clean |
| Central versions, an analyzer for every project | clean | **stops**, NU1015 | clean |
| Central versions, xunit and the test SDK for every test project | clean | **stops**, NU1015 | clean |
| MinVer for every project, no git history | prints MINVER1001 | clean | clean |
| `<Using Include="Xunit" />` for every test project | **stops**, CS0246 | **stops** | clean |
| A shared `AssemblyInfo.cs` in every project | **stops**, CS0579 | **stops** | clean |
| `TargetFrameworks` net8.0 and net9.0 | **stops**, NETSDK1005 | **stops** | clean |
| A `RuntimeIdentifier` for another system | **stops**: cannot start | **stops** | clean |
| A check in the props that warns | prints it | prints it | clean |
| Package lock files | writes `packages.lock.json` beside the report | the same | nothing written |
| Its own output folders, or `UseArtifactsOutput` | writes 25 files into them | the same | nothing written |

Eight more are not in the table. Six are clean in every form, central versions with one feed among them. Two are #114's setup in
another shape, and print today: with central versions switched on in `Directory.Build.props`, #114's line mends it, and with an
analyzer for every project it stops the script. The file beside it is clean in all 22. One repository with nearly everything above at
once answers with it on all six SDKs, and on none without (`sdks.txt`).

### 2.2 Real repositories (RUN)

The build files of 482 public .NET repositories, the sample #218's plan drew. 460 have a project. For each, one test project's
reports folder, and what a script there is given (`sample-report.txt`): 226 (49%) hand it at least one build file, 102 (22%) use
central versions, 71 (15%) give every project a package.

- **5 have #114's setup**, central versions and two unmapped feeds. All five silence NU1507 themselves, so none prints it. Public
  repositories under-count this case: a private feed beside nuget.org is mostly a company's setup.
- **32 give every project a package without a version**, which is what #114's line breaks. In 17 of them it is an analyzer, in 8 a
  test package.

Then the script itself was run under the settings of all 226 (`replay-*.txt`), in a container, since a build runs what those files
say. Whatever did not come out clean was run again on a real clone, 38 in all (`clones.txt`), and the clone decided.

| | answers | prints into it | stops | writes into the repository |
|---|---|---|---|---|
| **All 226**, today | 196 | 4 | 15, and 11 more in doubt | 37 |
| with the file beside it | **226** | 0 | 0 | **0** |
| **The 102 with central versions**, today | 82 | 1 | 12, and 7 in doubt | 18 |
| with #114's line | 60 | 0 | 35, and 7 in doubt | 17 |
| with the file beside it | **102** | 0 | 0 | **0** |

- **#114's line** stops 23 that answer today, 22 of them with NU1015, and mends none.
- **The 15:** a using without its package (AutoMapper, ReactiveUI, OpenIddict, booking-microservices). A path that is right from a
  project's folder, to a signing key, an icon or another project (Dapper, NSwag, Quartz.NET, Mapster, StackExchange.Redis,
  ArchiSteamFarm, Sitko.Core, MaterialDesignInXamlToolkit). A framework or platform that is not the script's (Git Extensions,
  Greenshot, lf2-taiwu-mods).
- **The 11 in doubt** stop here for something a fully set up checkout may have: a submodule, a generated file, a newer SDK. Each is
  named with its reason in `verdicts.txt`.
- **The 37** are lock files and output folders of the repository's own, filled with the script's.

### 2.3 "No network" (RUN)

The documents promise it: "It restores nothing and downloads nothing" (READ: the wiki's Querying-Reports). In a container with the
network cut and no package cache, that holds with no settings above the script. Where the repository gives every project an
analyzer, the script stops with NU1301. With the file beside it, it answers (`offline.txt`).

### 2.4 Writing the file once (RUN)

The SDK builds the script from the start whenever a build file above it is newer than the compiled one. A `Directory.Build.props`
written again by every run, with the same bytes, made the next query take 6.8 s instead of 1.7 (`cache.txt`). Writing `query.cs`
itself again costs little, because the SDK then calls only the compiler.

Half of the sampled repositories have no build files for the file to keep away. There it costs nothing: 2.1 s for a first query with it
and 2.2 without, 0.9 and 0.9 for the first one after a test run, 0.4 and 0.4 after that (`cost.txt`, medians of three).

### 2.5 Two queries at once (RUN, while the plan was carried out)

The SDK compiles a script into one place and guards nothing there. On Windows, with the file of §4 beside the script, on SDK 10.0.405
and for one pair 10.0.100 (`together.txt`, `again.txt`):

| Two queries started together | Pairs in which one failed |
|---|---|
| on a script never compiled | **7 of 8**, with CS2012: the compiled file is in use |
| on one a test run has just written again, the same bytes | **3 of 14**: "The process cannot access the file [...] csc.rsp", and no answer |
| on one compiled and not written since | 0 of 6, and of three together 0 of 17 |

The second row was new. A run wrote `query.cs` every time, so after every test run the next query compiled it again. The plan had measured
only what that costs (§2.4) and called it nothing.

## 3. The underlying problem

`dotnet run --file` makes up a project for the script, in the script's own folder, and builds it. MSBuild then looks upwards for
`Directory.Build.props`, `Directory.Packages.props` and `Directory.Build.targets`, as it does for any project. And the build's
console output goes to stdout, where the answer goes (READ: `VirtualProjectBuildingCommand.cs` and `CommonRunHelpers.cs`, the same in
10.0.100 and 11.0.101).

A report lies in a test project's `bin`, so the script is always inside the repository. Microsoft's page on these scripts says not to
put one there: "Don't place file-based apps within the directory structure of a `.csproj` project. The project file's implicit build
files and settings can interfere with your file-based app" (READ: *File-based apps*, learn.microsoft.com).

The generator knows this and answers with eleven `#:property` lines (READ: `QueryScriptGenerator.cs:81-91`). They are read after the
repository's files. So they can change a value, but not remove what was added: a package, a using, a source file, a target. The plan
that built the script said so and left it: "Items a consumer's `Directory.Build.props` adds [...] still reach the file, since a
property cannot remove an item [...] None was seen" (READ: `QUERY_FALLBACK_PLAN.md` §11.5). #114 is the first one seen. Its line
would be the twelfth, with the next report still to come.

## 4. The recommended change

A run writes one more file beside `query.cs`, named `Directory.Build.props` because MSBuild fixes the name. `beside.props` in the harness is
the whole of it. What it comes to:

```xml
<Project>
  <!-- [sets _KronikolScript for query.cs in this folder, and for anything else finds the Directory.Build.props above] -->
  <PropertyGroup Condition="'$(_KronikolScript)' == 'true'">
    <ImportDirectoryPackagesProps>false</ImportDirectoryPackagesProps>
    <ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>
  </PropertyGroup>
  <Import Project="$(_KronikolRepositoryProps)" Condition="'$(_KronikolRepositoryProps)' != ''" />
</Project>
```

- **It is the nearest one,** so the repository's is not read, and it turns the other two off. Nothing is listed, so nothing can be
  missing from a list.
- **It is for `query.cs` only.** It asks for the SDK's own mark of a script (`FileBasedProgram`, set before anything of the repository's is
  read, on every SDK tried), for this folder and for the name. For anything else, a project or a script of somebody's, it imports the
  file it stands in front of, and gives back the folder the SDK works a repository's artifacts path out of. The build comes out as if
  the file were not there: the same properties, items and imports in 62 arrangements, on the MSBuild of five SDKs (RUN, `same.txt`).
- **It is never written over.** Its text is the same for every run and version, so one that is there is either this one (§2.4) or
  somebody's.
- **`query.cs` is written again only where its text would change** (§2.5). Then only the first query compiles, and two started together
  after a test run do not collide.
- **It is never written where a repository keeps build files of its own:** a folder holding a `.git`, a solution, a project,
  `global.json`, `nuget.config` or another `Directory.*` file. `kronikol merge` writes into the current folder unless told otherwise,
  and that can be the repository's root. A build file there is not Kronikol's to add.
- **In such a folder the script has its own lines,** as today. They gain `NoWarn=$(NoWarn);NU1507;NU1803`, which closes #114 there and, unlike the
  line it asks for, breaks nothing (§5).
- **Two more lines are needed beside the file as well** (RUN, `feeds.txt`, `packs.txt`). NuGet stops every restore that names a feed over
  `http://` (NU1302). `SdkAnalysisLevel=8.0.400`, its documented switch, makes that the warning it was in SDK 8. And
  `DisableTransitiveFrameworkReferenceDownloads=true` keeps the SDK from fetching the reference assemblies of frameworks the script does not
  use, where the SDK was installed without them.

Roslyn keeps a script of its own in `eng/isolated`, beside a `Directory.Build.props` that stops the repository's from reaching it and
silences NU1507 (READ).

## 5. Options considered

| Option | Why not |
|---|---|
| #114's `ManagePackageVersionsCentrally=false` | Stops the script where a repository gives its projects packages without versions: 32 of 460, against 5 with #114's setup |
| #114's other line, `NoWarn=NU1507` | Harmless, and taken up for the folders the file must not go into. Alone it leaves everything else in §2.1 |
| A line for each setting found | `TargetFrameworks=`, `RuntimeIdentifier=` and so on would mend some rows of §2.1. No line mends a using, a package, a source file or a target |
| `RestoreSources=clear`, so no feed at all | Two feeds and an `http://` one are gone at a stroke. But in a repository's root the packages it gives every project come from those feeds, and on a machine that has not fetched them yet the script would stop where it answers today. And should an SDK come to need a package for every script, as 10.0 does for native AOT, no network could help it (§10) |
| A file under a name of our own, imported by a line of the script, that takes out what came in | It could not touch any other project. But it has to name every kind of thing to take out, and a target or an output folder is past taking out by then (INFERRED) |
| Switches in the command, `-p:ImportDirectoryBuildProps=false` | Works (RUN), but every document, script and agent block that names the command would have to change, in every consumer's repository |
| An SDK that isolates (`#:sdk Isolated.NET.Sdk`, by an SDK maintainer) | Has to be downloaded, and the script's point is to need no network (READ: dotnet/sdk#52804) |
| Wait for an isolated mode in the SDK | An idea since February 2026, not in 11.0.101. When it comes, the oldest supported SDK still will not have it |
| Write the script already compiled: `dotnet query.dll summary .` | No build, so none of this, and it runs under a `global.json` that pins SDK 8 (RUN: 11 KB, the same answer). But it puts a binary into a folder people publish, and changes the command in every document. Worth its own plan if the SDK keeps being a burden |

## 6. The work

**Code**, about 120 lines, more than half of them comments and the file's own text:

- `QueryScriptGenerator`: the text; `TakesSettings`, which holds the two rules and never throws, since it is asked outside the isolation
  that keeps one failed output from stopping the rest; `WriteSettings`, which writes to a temporary name and renames, since nothing would
  ever repair half a file; the lines for NuGet and the SDK; and the comments, which now explain two layers.
- `ReportGenerator.cs:717` and `MergedRunOutputs.cs:113`: written with `query.cs`, as an output of its own, not listed in `Run.json`.
- `CiArtifactPublisher.ReportFiles`: an Azure DevOps upload names every file, so it takes this one, when it is Kronikol's.

**Facts**, written first, in the test files that cover the script already:

| Fact | 5.35.2 | Prototype |
|---|---|---|
| In a repository with nearly all of §2.1 at once, a first run prints what the tool prints, and nothing is written there | fails | passes |
| #114's repository with the script in its root, so on its own lines | fails | passes |
| A project below the reports folder still gets all three of the repository's files | fails | passes |
| A run writes the file, whole, and the next run does not touch it | fails | passes |
| A merge writes it, and an Azure DevOps upload takes it | fails | passes |
| One that is there is left as it is, the repository's or ours with somebody's lines added | passes | passes |
| None is written beside build files of any of eight kinds, nor without a `query.cs` | passes | passes |
| A folder that cannot be listed takes none, and stops nothing | no such method | passes |

With the facts around them, 149 were run on both: 13 failed on 5.35.2's code and none on the prototype. The whole core suite passed on it
too: 12,770 passed and 2 skipped, which is 5.35.2's 12,751 and the 19 new ones. §10 has the released code's numbers.

**Mutations.** The prototype was broken in 16 ways, one at a time, and every one was caught. One of them happened for
real: my first draft of the file did not parse, and stopped the script in every repository. So a fact has to build the text that ships.

**Documents:**

- The wiki's Querying-Reports says "A repository's build settings do not reach it". That is untrue today and becomes true: rewrite the
  bullet, and say what the second file is and that it travels with the script. One row in Generated-Reports, a word each in
  Report-Configuration and CI-Artifact-Upload, and the doc comment of `WriteQueryScript`. The skill lists what a reports folder holds,
  so its line on `query.cs` gains a clause.
- The merge recipe in Merging-Parallel-Reports uploads its files one by one from the workspace's root, and would leave the new one
  behind. Have it merge into a folder of its own (`-o combined/TestRunReport.html`) and upload `combined/`.
- The changelog: the new file, why it is there, and that `query.cs` keeps working without it as it did.
- Kronikol4J writes no `query.cs` (READ), so nothing there.

**Release:** one patch, by the versioning rule: a bug fix, and nothing new to call. That a run writes one more file goes in the
changelog as a change in behaviour. #114 is closed with it, saying why the fix is not the line it asked for.

**Acceptance:** the released package in a scratch copy of #114's repository, `query services <report> --json | jq` on the first run, on
Linux, and the replay of §2.2 again with the released script.

## 7. What it will not do

- **A `global.json` that pins an older SDK** still stops any `dotnet run` under it. Known, documented, and not a matter of build settings.
- **An `.editorconfig` above the script still applies.** 188 of the 226 have one, 62 of them with something raised to an error, and none of
  it stopped the script with the file beside it (RUN).
- **In a repository's own root** the script is no better isolated than today, apart from NU1507. A merge can be told to write elsewhere,
  and whoever ran it has the tool.
- **`query.cs` copied away without the other file** is on its own lines again.
- **From SDK 12 on a feed over `http://` will stop the script again.** The level that turns NuGet's error back into a warning runs out three major
  versions after the change it undoes (READ: *MSBuild reference for .NET SDK projects*, `SdkAnalysisLevel`).
- **Two first queries at once still fail.** The SDK compiles the script twice into one place: 7 pairs of 8 on Windows, 1 try in 3 in a
  Linux container with no repository settings at all (RUN, `together.txt`, `again.txt`, `cache.txt`), and Microsoft documents it. See Q3.
- **Two runs that share a reports folder** name two engines, so each writes the other's `query.cs` again, and what §2.5 says of a script
  written again holds there. Two test projects do that, or two frameworks of one.

## 8. The questions, each answered as recommended on 2026-12-28

- **Q1. Go?** One patch release as §4 and §6 describe. *Recommended: yes.*
- **Q2. Write the file always, or only where a repository has build files above the report?** Half of the sampled repositories have none.
  *Recommended: always.* A reports folder is also copied out of containers and unpacked from artifacts into checkouts, and one rule is
  easier to explain than two.
- **Q3. Tell readers not to start two first queries at once?** One sentence in the instructions beside the report, the skill and the wiki:
  the first query compiles the script, so run one before running several. Agents do start commands in parallel. It is not part of #114.
  *Recommended: yes, in the same patch.*

## 9. Before 5.38.2

This works with an older version, in #114's repository and in the one with every setting at once (RUN, `workaround.txt`):

```bash
dotnet run --file query.cs -p:ImportDirectoryBuildProps=false -p:ImportDirectoryPackagesProps=false -- services . --json
```

Keep the two switches on every call: without them the SDK compiles the script again, with the repository's settings.

## 10. The record (2026-12-28)

Built on 5.37.0 as §4 and §6 say, the facts first. What came out differently:

1. **`query.cs` is left alone when its text would not change** (§2.5). The plan had two queries at once collide on the first query only, and
   Q3's sentence would have been untrue after every test run.
2. **`WriteSettings` takes its temporary file away whatever happens.** The prototype did so only where another run had been faster, and would
   have left one more behind on every run in a folder that refuses the rename.
3. **The instructions beside a report name the second file too**, not the skill alone. A build file in a folder of reports looks like the
   repository's own, and a script copied away without it is on its own lines.
4. **The script says "The next run undoes any change below this line"** where it said "rewritten on every run", which is no longer so.

**Looked for and not a hole:** a `Directory.Build.rsp` above the script. MSBuild's command line reads one, `dotnet run --file` does not
(`response-file.txt`).

**A side effect the plan had not named:** a workflow that hashes every `Directory.Build.props` in a step after the tests counts this file.
`actions/cache` keeps the key it began with, so it is not affected. A separate `actions/cache/save` that works its key out again would save under
a key that no restore asks for. The changelog says so.

**A second look, before the release.** Since the file is never written over, its first text is the one that stays. I went over it again after
the pull request was up, and an independent review read the whole change. Both came with faults:

1. **It cut off other people's scripts.** It held for every script in the folder or below it, so one further down lost the
   `Directory.Packages.props` that has its versions, and stopped (NU1015). It now asks for `query.cs`, in this folder.
2. **In a filesystem's root it imported itself.** The folder above a container's `/` is `/`, and every project built below said MSB4011 six
   times (RUN, `root.txt`). It now looks above itself only where there is an above.
3. **It moved a repository's output.** With `UseArtifactsOutput` the SDK puts the output beside the nearest `Directory.Build.props`, so with a
   report in `tests/` it went to `tests/artifacts`. 11 of the 482 sampled repositories turn that on, and 8 name no path of their own.
4. **It lost a repository's settings in a folder named with `%20`,** which is what cloning an Azure DevOps repository with a space in its
   name gives. MSBuild hands a file its own path unescaped, so the lookup found nothing and said nothing.
5. **A feed over `http://` still stopped the script,** with NU1302. My first answer was to name no feed (`RestoreSources=clear`). Run on six SDKs, that
   stopped the script on the four I had downloaded, and showed something older: **the script was not free of the network.** Those four had been
   unpacked without some reference assemblies, and the SDK had been fetching them all along, for frameworks the script does not use. Arch Linux's
   SDK package comes without ASP.NET Core's. The script now asks for neither, and keeps the feeds, as §5 says.
6. **The instructions called a repository's own `Directory.Build.props` Kronikol's,** where a merge writes them into a root. They now say how
   Kronikol's begins, and that any other is the repository's.
7. **Three names were missing** from the build files that keep the file out of a folder: `Directory.Build.rsp`, `Directory.Solution.props` and
   `Directory.Solution.targets`.
8. **An artifact unpacked over a checkout's root** replaces the repository's `Directory.Build.props`, which `actions/download-artifact` does when
   it is given no `path`. Nothing in the file can help that. The changelog and the wiki say to unpack it into a folder of its own.
9. **Three facts were weaker than they read:** the one on NU1507 depended on the machine's own disabled feeds and mappings, "whole or not at
   all" passed with the file written in place, and no fact merged into a repository's root.

**Over 5.37.3.** That release came out while this one waited, and its merge says what it left of a folder. It knows what a run writes by the
ending of the name, and `.props` was not one: given `Reports/*`, it called the new file one that "may be a shard that was damaged", in the merged
report as well. Each change was right alone and git put them together without a conflict. 5.37.3's own facts, which hand a merge everything
a run and a merge wrote, said so: seven cases failed until the ending was added (`ReportFolders.IsAPageOrAText`).

**Measured again with the released text:** the 226 repositories of §2.2 with the file, on 10.0.401 and 11.0.101, in containers with no network at all: 226 answer on each and no
file is written into any (`replay-3`, `replay-4`). The script alone, as in a repository's root, on 10.0.401: in every one of the 226 it comes out as 5.35.2's did, clean in 187 (`replay-5`; the 196 of §2.2 count the
clones as well). The repository with every setting at once: with the file it answers on all six SDKs (`sdks.txt`).

**As published.** 5.38.2 went out on 2026-12-28 (`0fc0819c`), over 5.38.1. CI passed on this change over 5.37.1, 32 of 32 jobs, and on the release commit, 33 of 33. The history
action's live lane passed on 5.38.3, which contains it, 12 of 12. The core suite on Windows, on exactly the released code: 14,190 tests, 3 skipped, and one failed that deletes a cache
file other runs on the machine use too; it passed by itself. Then the packages from nuget.org in the issue's repository, with a real xUnit v3 test project (`accept.txt`): on 5.38.1 the
first answer does not parse in the reports folder, in a merged one and in the repository's root. On 5.38.2 all three do, and a merge given `Reports/*` takes the new file for what it is. A
first query in the root takes as long as it did, 19 seconds on a busy machine with either.

Known and left: in a folder whose name holds an escape that is escaped again, `a%2520b`, the lookup still misses.

**Facts.** 34 new cases beside the changed ones. 21 fail on 5.37.0's code (`facts.txt`). Of the second round's, nine failed on the first round's code; the others hold what it
did right and no fact had held.
**Mutants.** 33, all in one build and each switched on by a variable (`mutants.py`, `mutants.sh`), since a build each took two minutes on a busy machine. Each
is caught (`mutants.txt`). One survived at first: a merge that writes the file beside somebody else's `query.cs`. The merge's fact looks for it now.
