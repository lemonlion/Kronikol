# Agents' ignore block plan: #218

**Written:** 2026-12-27, at 5.35.2 (main at `16559d9f`). **Status: green-lit the same day** ("can you implement the plan in
full", in answer to the offer to implement every recommendation of §8). **R1, the patch, is 5.35.3; R2, the `.ignore` in the
templates (Q4), is 5.36.0.** §10 is the log, and says where the releases differ from the text above it, which is kept as it
was written.

Evidence labels: **RUN** (measured here by a probe in [`AGENTS_IGNORE_PLAN.harness/`](AGENTS_IGNORE_PLAN.harness/README.md)),
**READ** (in the source, `file:line` at `16559d9f`, or in the document named), **INFERRED** (reasoned, stated by nobody),
**ISSUE** (taken from #218, not measured again).

`kronikol init-agents` writes a block of rules in a repository's `.ignore`, so that ripgrep, and the agents and editors that
search with it, find a run's `Failures.md` under the `bin/` that `.gitignore` excludes. #218 reports that the rules hold only
for a test project at the repository's root. A nested project's `Failures.md` stays hidden, and its whole `TestResults/` comes
into every search. It suggests opening every rule with `**/`.

**The report is right, and the fix it suggests is right as far as it goes.** But that fix adds a fault worse than the one it
removes: it hides source code. `**/bin/**` applies to every folder named `bin`, and repositories keep code in some of them: an
AWS CDK app's entry point is `infra/bin/app.ts`. Those files are found today and would silently stop being found, for everybody
who searches the repository.

## 0. Summary

1. **Both symptoms are real (RUN).** Under either standard `.gitignore` (`dotnet new gitignore`, GitHub's Visual Studio
   template) no nested project's Debug or Release report is found, on ripgrep 14.1.1, 15.1, 15.2 and 16.0 alike (§2.1).
2. **The suggested rules find them, and hide source (RUN).** Of 482 public .NET repositories, 6 would lose 22 code files from
   search, the CDK entry point in 5 of them. Claude Code's own Grep tool shows it in two calls (§2.2, §2.3).
3. **The underlying problem: every rule here is an override, and only half of what it does was ever checked.** `.ignore`
   outranks every `.gitignore`, so a rule in it can hide as well as reveal. The block was only checked for what it reveals, for
   one project at the root, over a `.gitignore` of a few lines. Two released versions were wrong for that reason, and the
   issue's would be the third (§3).
4. **The fix is one rule narrower than the issue's: `**/bin/*/**` for `**/bin/**` (§4).** A build writes a folder or more below
   `bin`; source kept in a `bin` sits directly in it. In the sample that holds for 11 of 12 code files, and the twelfth is a
   test's copy of a build output. No rule can tell the two kinds of `bin` apart by name, and this is where they differ.
5. **Two layouts neither version reaches are added:** .NET's artifacts output (20 of 464 sampled repositories, dotnet/eShop and
   the CleanArchitecture template among them) and a reports folder with another name (§4).
6. **The `TestResults/` rules are best dropped (Q1).** Kronikol never writes there unless told to. The rules bring stray files in
   on the ripgrep that Claude Code ships, whatever their form, and they hide a source folder of that name.
7. **Walking the build output costs little:** about 70 ms a search over 17,686 output files, for any block that reaches the
   reports (§2.5).
8. **Two more faults in the same command**, fixed with it (§2.6): on Windows a second run rewrites a fresh `.ignore` and says
   `updated`, and the block, placed below a repository's own rules, overrules them.
9. **The facts are the larger half of the work (§6).** They lay out every place a run can put a report under the `.gitignore`
   files repositories really have, and hold three things: the reports are found, nothing else is, and nothing is lost. 12 of 18
   fail on 5.35.2, 9 fail on the issue's block, and all pass on the prototype.
10. **One patch release** (5.35.3 as things stand). No public API changes. Five questions for you are in §8.

## 1. The report (ISSUE)

A private .NET 10 monorepo with six test projects under `services/<service>/test/<Project>/`, ripgrep 14.1.1, a Visual Studio
style `.gitignore`. In one project, a search from the root found 13 files under `TestResults/` (a `.trx` and 12
`coverage.cobertura.xml`) and none under `bin/`. With `**/` before every rule it found none and 20: the four files, in two
configurations, with their kept runs. The repository now carries the edited block, which the next `init-agents` run would
overwrite. The issue also names a limit it did not explain: searching a sub-path applies the root's `.ignore` "only in part".

## 2. What was measured

### 2.1 What a search of the whole repository finds (RUN)

A tree with 16 layouts a run can write its report in, so 64 files to find, a build's output around them, and folders named `bin`
and `TestResults` that hold source. *Found* is out of 64; *brought in* is anything else the block made searchable; *hidden* is
what was searchable without the block and is not with it. ripgrep 14.1.1 and 16.0 agree in every cell, and 15.1 and 15.2 on
the first two blocks.

| `.gitignore` | | 5.35.2 | the issue's | recommended (§4) | recommended, `TestResults` kept (Q1) |
|---|---|---|---|---|---|
| `dotnet new gitignore` | found | 24 | 52 | 56 | 64 |
| | brought in / hidden | 43 / 0 | 0 / 6 | 3 / 2 | 3 / 3 |
| GitHub's Visual Studio template | found | 20 | 52 | 56 | 64 |
| | brought in / hidden | 17 / 0 | 0 / 6 | 0 / 2 | 0 / 3 |
| `bin/`, `obj/`, `TestResults/`, `artifacts/` by hand | found | 56 | 52 | 56 | 64 |
| | brought in / hidden | 165 / 0 | 0 / 6 | 3 / 2 | 3 / 3 |
| one in each project folder | found | 24 | 52 | 56 | 64 |
| | brought in / hidden | 43 / 0 | 0 / 6 | 3 / 2 | 3 / 3 |

- The recommended block's missing 8 are the two `TestResults` layouts, which it leaves to `.gitignore` on purpose.
- The tree holds the worst cases deliberately. What the recommended block still brings in are files directly in a `bin` that git
  ignores (`legacy/Web/bin/Old.xml`). What it still hides is source in a subfolder of a `bin` that git keeps
  (`infra/bin/lib/stack.ts`). §2.2 says how often either happens.
- What 5.35.2 brings in depends on the `.gitignore`. By hand, it is the whole nested build output. Under the templates it is
  nested `TestResults/` and `.logs/`, with the report itself (`TestRunReport.html`, tens of megabytes) if one is there. The
  templates hide `coverage*.xml` by name, and GitHub's hides `*.trx`. The issue's repository can have neither line, since both
  kinds came in there (INFERRED).

### 2.2 How often a repository keeps source in a folder with one of these names (RUN)

The file lists of 482 public C# repositories: the 300 most starred, and those tagged `microservices`, `monorepo` and `aws-cdk`.

- **`bin`:** 8 keep code in one, 12 files, 5 of the 8 among the 25 CDK repositories. 11 of the 12 sit directly in it
  (`infra/bin/app.ts`, `apps/desktop/src-tauri/src/bin/*.rs`, `src/NSwag.Npm/bin/nswag.js`).
- **`TestResults`:** 1 keeps code in one (dotnet/dotnet, 16 C# files).
- **`artifacts`:** 2 keep code in one. 20 of the 464 with a project file build into one.
- **On the other side,** of the 17,248 files under `bin` folders in the checkouts on this machine, 2 sit directly in one (a
  Gradle distribution's launchers). Java modules use `bin/main` and `bin/test`, 7,951 files.

Replaying those repositories under their own `.gitignore` files, the code each block takes out of a search:

| | repositories | code files |
|---|---|---|
| 5.35.2 | 2 (`bin/stack.ts` at the root) | 2 |
| the issue's | 6 | 22 |
| recommended | 1 (generated files under UnityCsReference's `artifacts/`) | 6 |
| recommended, `TestResults` kept | 2 | 22 |

### 2.3 Claude Code's own search tool (RUN)

A scratch repository with a nested report, a nested `.trx` and a kept `infra/bin/app.ts`, searched from its root with the Grep
tool of Claude Code 2.1.358:

| Block | `Failures.md` | `a.trx` | `infra/bin/app.ts` |
|---|---|---|---|
| none | no | no | found |
| 5.35.2 | no | **found** | found |
| the issue's | found | no | **gone** |
| recommended | found | no | found |

Its Glob tool finds `Failures.md` with no block at all: Glob does not follow `.gitignore`, Grep does (READ: Claude Code's tools
reference). Codex is told to search with `rg` and `rg --files` (READ: its prompt), so for it the block is the only way in.

### 2.4 The limit the issue noticed is a ripgrep bug, fixed in 15.0 (RUN, READ)

Given a sub-path, ripgrep 14 matches a parent folder's rules against a path with its middle folders missing
(`crates/ignore/src/dir.rs`, `matched_ignore`), so a rule that names a folder and something in it fails. 15.0.0 (2025-10-15)
fixed it (#829 and seven more). Claude Code 2.1.358 carries 14.1.1, Codex pins 16.0.0, VS Code's prebuilt package is at 15.0.1.

Searching one project's folder on 14.1.1, no block finds the reports under `bin/` with a standard `.gitignore`. What differs is
the harm: 5.35.2, the issue's and any version that keeps the `TestResults/` rules bring in 8 or 9 stray files there. Without
those rules the result is exactly what it is with no block at all. With a hand-written `bin/` the project's build output still
comes in, as it does today (30 files with 5.35.2, 19 with the recommended block).

### 2.5 What it costs (RUN)

To reach a report, a search has to walk the build output. On 6,000 source files and 17,686 files of build output, laid out as a
real checkout holds them, ripgrep 14.1.1 looks at 17,702 entries it would otherwise skip. That doubles its processor time
(1,703 ms against 875) and takes about 70 ms on the clock (540 against 470), for the issue's block and the recommended one alike.

Three more rules, to keep a search out of `refs/`, `runtimes/` and `.playwright/`, would cut the entries to 2,690 and the processor
time to 1,406 ms, and nothing that showed on the clock. They are left out. Every rule in this file is an override, and these would
buy nothing anybody notices.

### 2.6 Found on the way

- **F1. A second run on Windows is not a no-op (RUN).** `InitAgentsCommand.cs:183` adds `Environment.NewLine` to a block of LFs,
  so a fresh `.ignore` holds 28 LFs and one CRLF. The next run sees the CRLF, rewrites the file in it and reports `updated`. The
  wiki promises `unchanged`.
- **F2. The block overrules the repository's own rules (RUN).** It is added below them, and in a `.ignore` the last rule that
  matches decides. A repository that re-included `bin/notes/` and excluded `vendor/bin/` lost the first and got the second back.
  The wiki says its rules "survive"; the lines do, their effect does not. With the block above them the exclusion holds again. The
  folder has to name its contents as well (`!/bin/notes/**`), since the block decides about any file no rule below it names.
- **F3. `--help` and the README do not say the command writes a `.ignore`** (READ: `InitAgentsCommand.cs:282-301`, `README.md:235`).
- **F4. The templates ship the skill and the two instruction files but no `.ignore`** (READ: `Kronikol.Templates.csproj:49-60`), so
  a scaffolded project's reports stay hidden (Q4).

## 3. The underlying problem

ripgrep takes the first answer it gets from `.ignore`, and asks `.gitignore` only if there is none (READ: `dir.rs`). So a rule in
the block is the last word on every path it matches, for every tool that reads the file and every person who searches. It has to
be right about three things: the reports are found, nothing else is, and nothing that was found is lost.

Only the first was ever asked, and only for `bin/`, `TestResults/` and `.logs/` at the root:

- **3.3.0** was "measured both ways on a scratch repository" whose `.gitignore` said `bin/`. Under `dotnet new gitignore`, which
  excludes `[Dd]ebug/` too, it reached no report under `bin/` at all, not even at the root (RUN).
- **4.27.1** fixed that, for the root. Its facts (`InitAgentsIgnoreTests.cs:43`, `:83`) use three root folders and a four-line
  `.gitignore`, and flatten both files into one list.
- **The issue's** version is right for every nested project, and was measured on what it brings in. It would have shipped the
  third fault with every fact green.

The `**/` is therefore the smaller half of the fix. The larger half is facts that ask all three questions, of the places reports
really go, under the `.gitignore` files repositories really have.

## 4. The recommended block

```gitignore
# kronikol:begin
# Kronikol writes its reports under the build output, which .gitignore excludes. These lines put
# Failures.md, Failures.jsonl and the CLAUDE.md and AGENTS.md beside them back within reach of a content
# search, in every project of the repository, and nothing else: the report itself is tens of megabytes,
# read through kronikol query. A rule of your own below this block wins over it.
# Git does not read this file, so nothing here becomes committable.
!**/artifacts/
**/artifacts/*/**
!**/bin/
**/bin/*/**
!**/bin/**/
!**/bin/**/Failures.md
!**/bin/**/Failures.jsonl
!**/bin/**/CLAUDE.md
!**/bin/**/AGENTS.md
!**/.logs/
**/.logs/**
!**/.logs/kronikol/
!**/.logs/kronikol/**/
!**/.logs/kronikol/**/Failures.md
!**/.logs/kronikol/**/Failures.jsonl
!**/.logs/kronikol/**/CLAUDE.md
!**/.logs/kronikol/**/AGENTS.md
# kronikol:end
```

17 rules, for 23 today, and removing any one of them changes what is found (RUN, `each-line.txt`).

- **`**/bin/*/**` and not `**/bin/**`.** Files directly in a `bin` are left as `.gitignore` has them. GitHub's current template
  ignores them by itself (`**/[Bb]in/*`), so under it nothing at all is brought in.
- **`Failures.md` anywhere under `bin/`, not only under `Reports/`.** `ReportsFolderPath` renames the folder, and the file names
  are Kronikol's own. No other `CLAUDE.md` or `AGENTS.md` turned up in any build output or cached package here.
- **`artifacts/`** needs only its two lines: the report is under `artifacts/bin/`, so the `bin` rules do the rest.
- **The new block goes above a repository's own rules** when a `.ignore` is already there (F2). One that is already installed is
  replaced where it stands, as now.

## 5. Options considered

| Option | Why not |
|---|---|
| The issue's: `**/` before every rule | Hides the source in every `bin` (§2.2). Misses the artifacts output and a renamed folder |
| Exclude by name: `Debug`, `Release`, `net*` | Hides no `bin` source at all, but lets the rest of an ignored `bin` in: a Java module's `bin/main`, a downloaded toolchain. Misses a configuration of one's own under GitHub's template. 28 rules |
| One `.ignore` in each test project's folder | Exact, on every ripgrep. But `init-agents` would have to find the projects, and Kronikol often comes in through a shared project or `Directory.Build.props`. One it misses is #218 again, in silence, and so is every project added later |
| Ask git at install time which `bin` folders it keeps, and write exceptions | Right on the day, wrong the day somebody adds a `bin` |
| Drop the block and rely on the instructions | Costs nothing and hides nothing, but an agent that searches with `rg`, as Codex is told to, finds no report. ROADMAP 10.2 wants an agent "given only the repo" to find the run |

## 6. The change

**Code**, all in `src/Kronikol.Tool/InitAgentsCommand.cs`: the block and its doc comment (`:52-87`); one line ending throughout
(`:183`, F1); a new block placed above existing rules, by a parameter of the private `Merge` (`:241`, F2), so the public
`AgentInstructionsBlock` is untouched; `--help` and the closing line name `.ignore` (F3).

**Facts**, in `InitAgentsIgnoreTests.cs`, written first. The two template files go in `TestData/AgentsIgnore/` whole, because a
shortened one is what hid the last two faults.

| Fact | 5.35.2 | the issue's block | recommended |
|---|---|---|---|
| The four files of every reports folder are found (4 `.gitignore`s) | fails | fails (artifacts, renamed folder) | passes |
| Nothing else is brought in (4) | fails | passes | passes |
| Nothing that was found is hidden (4) | passes | **fails** | passes |
| What it cannot tell apart is pinned: files directly in a `bin`, and in its subfolders | fails | fails | passes |
| Every rule opens with `**/` | fails | passes | passes |
| A repository's own rules win; a second run changes nothing; an older block is replaced in place; git is left alone | 2 of 4 fail | passes, with F1 and F2 fixed | passes |

Git answers for ripgrep in them, since the CI images do not carry it (READ: the ubuntu-24.04 and windows-2022 lists). Patterns
on git's command line outrank every `.gitignore`, as `.ignore` does, and `git ls-files --others` lists what is left. That list
was ripgrep 16.0's, file for file, in all 24 pairs of block and `.gitignore` compared (RUN). The old facts could not do this:
they flattened the two files into one list, which goes wrong as soon as a project has a `.gitignore` of its own.

The recommended block and both fixes pass these and the 60 neighbouring facts on the agent files (RUN, `facts-green-plan.txt`).

Still to write: the second run over a `.ignore` in CRLF; what a repository's own rules do to a search, where the prototype
checks only their order; and whatever §8 changes. The prototype takes Q1 and Q2 as recommended. If Q1 is no, two `TestResults`
layouts join the list to find, and the C# file in a folder of that name moves to the pinned limits.

**Mutations** to run before the release: each `**/` removed; `**/bin/*/**` widened to `**/bin/**`; each of the folder
re-includes removed; the block placed below; `Environment.NewLine` put back; the `artifacts` pair removed.

**Docs:** the changelog, saying that a repository must re-run `init-agents`, that `TestResults/` is no longer covered (Q1), and
that files directly in an ignored `bin/` become searchable, and how a repository's own rules sit with the block (F2). The wiki's
Querying-Reports passage (line 1882) and its list of what is installed, the README's sentence, `--help`. Kronikol4J has no such
command (READ), so its ledger needs no line.

**Release:** one patch, by the versioning rule: bug fixes and nothing new to call. #143 asks for options on the same command and
can follow in its own release.

**Acceptance:** the published tool run in a scratch copy of the layouts, then in this repository, whose own test projects are
nested up to four folders deep and which has never had the block; and one search each with Claude Code's Grep and ripgrep 16.
#218 is closed with the release.

## 7. What it will not do

- **Source in a subfolder of a kept `bin`** (`infra/bin/lib/stack.ts`) goes out of search. A rule below the block brings it back:
  `!/infra/bin/**`. None of the 482 repositories needs it.
- **Files directly in an ignored `bin`** come in, except under GitHub's current template.
- **Searching a sub-path on ripgrep 14** finds no report under `bin/`. Claude Code's fix is a newer ripgrep; until then, search
  from the root.
- **A build output that is not called `bin` or `artifacts`** is not reached.

## 8. Questions for you

- **Q1. Drop the `TestResults/` rules?** *Recommended: yes.* Kronikol writes there only if `ReportsFolderPath` says so, and the
  only case found is this repository's own example runner. The rules bring stray files into every sub-path search on Claude Code's
  ripgrep, and hide a source folder of that name. The instructions still name it as a place to look. Keeping them means seven
  more lines and accepting both; from the root they work.
- **Q2. Include the two `artifacts/` lines?** *Recommended: yes.* About 1 repository in 23 builds there, and one of those is a
  common starting point for new services. The cost is that code in a subfolder of a kept `artifacts/` goes out of search: 1 of 482.
- **Q3. Leave earlier runs out of a search?** Kronikol keeps up to four of them under `runs/`, and a search finds their
  `Failures.md` too, so most hits are old: in #218's repository 40 of 52 (INFERRED from its counts). `kronikol query` and
  `merge` leave `runs/` alone, and the newest `Failures.md` already names the run before it if that one failed. *Recommended:
  yes, one more line per group.* A 4.27.1 fact asks for the opposite, so I have not put it in the block above.
- **Q4. Ship the same `.ignore` in the `dotnet new` templates (F4)?** *Recommended: yes, as its own minor release.* In a project's
  own folder the block works on every ripgrep.
- **Q5. Tell agents how to find the report?** The instructions say where reports usually are, not how to look. `kronikol query
  summary .` at the root lists every report below it with its suite and failures, or opens the only one (RUN for several, READ
  for one), and depends on no ignore rule. *Recommended: yes, one sentence in the block and the skill, in the same patch.*

## 9. Until 5.35.3

In a repository whose block already has the `**/` prefixes, such as #218's, check for source in a `bin` (`git ls-files "bin/*"
"*/bin/*"`). If there is any, add `!<folder>/bin/**` below `# kronikol:end`; `init-agents` leaves lines outside the markers
alone.

## 10. Log

### R1, 5.35.3 (2026-12-27)

**What shipped** is §4's block with the earlier runs left out (Q3), §6's two fixes, the sentence of Q5, and the faults met on the
way. A first version passed every fact and 67 mutations; an independent review then broke it in ways nobody had asked about,
and the second version is what shipped.

**The block has 25 rules** (`blocks/released.ignore`), and differs from §4's in three ways:

- **It is asked from every starting folder, not only from the root.** That was the first version's worst fault, and this
  plan's: §3's third question, "nothing that was found is lost", was only ever put to a search of the whole repository. A
  `.gitignore`'s `bin/` keeps a search from walking into `bin` and says nothing of one that starts inside it; a rule in a root
  `.ignore` speaks about every file below, wherever the search starts. So `rg timeout <reports>/attachments`, and Claude
  Code's Grep given that folder, went from finding it to silence (RUN, `starts.py`). What can be kept out as a folder now is,
  with its contents let through again: `attachments/`, `runs/`, and `**/artifacts/*/` for `**/artifacts/*/**`. What cannot
  be helped is what lies directly in `bin/<configuration>/<framework>`, beside the report, or in a `.logs/`: a search
  started there finds the four files, and `rg -u` the rest. The block, the changelog and the wiki say so.
- **`runs/` is left out by its name**, as `kronikol query` and `merge` leave it out, so a reports folder that is itself called
  `runs` is not found.
- **The four files are named anywhere under `.logs/`**, not only under `.logs/kronikol/`: ripgrep 14, given `.logs`, reads the
  path without its middle folder and lost them.

**Measured on the block the built tool writes** (`results/released-*.txt`): from the root 60 of 68 files on ripgrep 14.1.1 and
16.0 alike, the 8 being the two `TestResults` layouts, and no digest of an earlier run; the same three files brought in and two
hidden as in §2.1; every rule needed, and `each_line.py` found that a report a folder down in `.logs/kronikol/` had been
missing from the layouts; git's list equal to ripgrep 16.0's under every `.gitignore` and from each of 19 starting folders;
and of the 482 repositories one loses code, the six generated files of §2.2.

**Found on the way, all fixed in the release:**

- **F2, two more halves.** The prototype put the block above rules that did not end in a line break and left them so, and the
  next run added it and said `updated`: F1 again. And a repository whose own `.ignore` says `bin/` now hides the reports again,
  as its rules win; `init-agents` names such a rule.
- **F5. `kronikol query summary .`, the sentence of Q5, failed at the root of some repositories (RUN).** It walked with
  `Directory.EnumerateFiles`, which throws at a folder it may not list (a container's data folder), and on Windows follows
  links between folders until a path is too long (two packages linked into each other's `node_modules`); on Linux it listed
  their one report dozens of times. So did `ctrf`, `card`, `decode`, `merge`, `ingest`, `export`, `history record`, `history
  gate`, and `history import` skipped the whole input. One walk now serves them all (`FolderSweep`): each folder by its own
  path, then the links, each to where it really leads. A lookup names what it could not list and goes on; what would give a
  wrong answer without a piece stops.
- **F6. A report a linked folder leads to as well counted as two (RUN)**, so an npm workspace with one report answered
  "Several reports".
- **F7. The answer did not say which report it was about (RUN).** A lookup from above now does, for a kept run (`--run`) too.
- **F8. In `--json` a line said on the way could stand in for the error (RUN)**, where the failing site names no message.
- **F9. The skill's `query.py` counted a report under `attachments/` (RUN)**, which the tool has left out since 5.28.2.
- **The review's findings on the walk's first version (RUN, each with a fact that failed on it):** it dropped shards linked
  into a folder named `runs/`, read links twice when the folder given was itself reached through one, missed on Windows a
  folder whose name ends in a space or a full stop, let `merge` write over an input through a link, let the gate pass over a
  folder it could not see into, refused a merge for a folder nothing would have been taken from, and said nothing with
  `--run`. Nine sentences of the changelog and the wiki were wrong or claimed too much.

**Not done:** the block is not in this repository. Its worktrees hold no reports once a suite has cleaned up, and the `.logs`
rules would take a tracked fixture out of search (`plans/INGEST_STEP_TREE_PLAN.harness`, not merged yet). None of the 482
sampled repositories tracks anything in a `.logs`.

**Proof.** 39 of the 102 facts of the first version fail on 5.35.2's code (`results/released-facts-red-on-5.35.2.txt`), and 11 of
the review's on that version, each for the fault it names. 71 mutations (`mutate.py`,
`results/mutations.tsv`), all caught: every rule removed, two held to the root, six widened or narrowed, and 38 faults in the
code, 26 of them judged on Linux and two that only Windows shows. On Linux the facts that depend on the system pass as an
ordinary user, and as root all but the 18 that need a folder root may not list, which skip. The core suite
passed on Windows before the review's fixes (12,791 passed, 2 skipped) and the classes they touch after them, and CI's whole
matrix ran on the release's commit before the tag.

R1 was accepted with the published tool: it writes the measured block, byte for byte; in this repository, with a report four
folders down, ripgrep 14.1.1 and 16.0 and Claude Code's Grep found nothing before and its `Failures.md` and `Failures.jsonl`
after, from the root and in the reports folder; and a search took the same time with the block and without.

### R2, 5.36.0 (2026-12-28)

- **Every `dotnet new kronikol-*` template ships the `.ignore`** (Q4, F4), and the rules are one file, `templates/agents/.ignore`,
  that the templates pack and `init-agents` writes. In the project's own folder they work on ripgrep 14 too, whichever way the
  search is started (`results/released-nested.txt`).
- **Found on the way: the templates pinned Kronikol 5.4.4.** They are to name the release before the one that ships them, and
  none of the 89 releases from 5.5.1 to 5.35.3 moved them. They pin 5.35.3, and a fact fails once the pin is more than ten
  releases old.
- `TemplateAgentFilesTests` holds the package, CI's template job and the package's README to the files `init-agents` writes. Six
  of the release's facts fail on 5.35.3's code.
