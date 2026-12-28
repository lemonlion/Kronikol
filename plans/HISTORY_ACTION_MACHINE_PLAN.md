# History action machine plan: #185

**Written:** 2026-12-27, at 5.35.2 (`895980fe`). **Executed 2026-12-28, on `main` at 5.37.0 (`870e20dd`),** on the owner's word of that
day: "Go with your recommendations and implement the plan in full". So both questions of section 8 are as recommended. The record is
section 13. "Today", in sections 0 to 5, is the action as it was before that.

Evidence labels: **RUN** (run here by a script of the [harness](HISTORY_ACTION_MACHINE_PLAN.harness/README.md), its output kept
under `results/`), **READ** (in the source at `870e20dd`, as `file:line`, or in another project's source), **DOCS** (a page read on
2026-12-27, listed in section 12), **INFERRED** (reasoned, stated by nothing). `scripts/` is
`templates/github-actions/kronikol-history/scripts/`.

#185 reports that the `kronikol-history` action gives git its settings and its token through variables git reads only from 2.31 on,
says so nowhere, and on an older git warns as if the token were wrong. It asks for git 2.31 to be a stated requirement, checked
once: below it `read` warns and `record` fails.

## 0. Summary

1. **The report is valid.** On 13 gits from 2.17.1 to 2.56.1 the border is exactly where it says: wrong on 2.30.2, right on 2.31.0
   (RUN). Its worst consequence holds too. Where the machine has a credential helper, `record` on git 2.28 to 2.30 pushes as whoever
   that helper holds, and the job is green.
2. **The version is one case of a wider fault: the action takes its machine for granted.** It does not say what it needs, does not
   notice when something is missing, and then reports whatever broke next. Three more cases, none about an old git (2.2, 2.3):
   - .NET's own .NET 10 images on Azure Linux have no `awk`. There `gate` says the machine has no .NET 10 SDK, and `record` exits
     127 with no annotation. Neither phase works in them.
   - Where the machine holds a header for one owner's repositories, git sends it in the token's place. `record` pushes as that
     identity, and the job is green.
   - Where git is missing, or the machine's git configuration does not parse, `record` says `branch 'kronikol-history' is not a
     branch name git takes`.

   The first is the likeliest to be met: those images are supported, and the two distributions #185 names are not on .NET 10's list.
3. **The fix #185 asks for would take something away.** On Debian 11's git, `read` reads a public repository today, this
   repository's own ledger on github.com included (RUN). Stopping below 2.31 would end that.
4. **The fix here is to stop needing a new git.** The settings and the token stay in the environment and stay what they are. A git that
   does not read them there gets the same ones in the variable `git -c` itself uses, which every git reads. It takes a handful of lines. With them
   `read` and `record` did their work on all 13 gits, on the job's token alone, and nothing is left to require or to check.
5. **The rest is small.** The header is set for the repository's own URL as well as for the server. A helper of the action's own answers when git asks again, so a
   wrong token is called one and nobody is asked for another. `record` quotes git when git fails, and the gate says why it has no
   ledger. Nothing calls `awk`. The README says what the machine needs. The wiki's manual recipe has the same faults and gets the
   same corrections.
6. **What it was tried on** (RUN): the version table before and after, 104 cells each; every fact under
   `tests/Kronikol.Tests/Templates`, 241 of them and none failing, on Linux (26 skipped, as the image has neither Node nor Python)
   and natively on Windows (one skipped); 31 of the 38 new cases failing on today's scripts; 42 mutations, 41 of them caught
   (section 6); a real Debian 11 with the .NET 10 SDK and the published tool, from the first record to a clean `history verify`;
   the .NET images; bash 3.2.57, which is macOS's; Git for Windows 2.30.2 and 2.53.0; and the live lane on GitHub, in two job
   containers and on macOS (section 13).
7. **No version of its own:** a template's change goes under `[Unreleased]` and counts as a patch.

An independent reader broke an earlier design (section 4, row C), and then found a regression in this one, fixed since (5.1, the
header's two keys). Another, on the code, found two more and four older faults of the same scripts (13.1).

## 1. The report, checked

| What #185 says | Verdict | Evidence |
|---|---|---|
| Git reads `GIT_CONFIG_COUNT` from 2.31.0 on, and an older one ignores it without a word | **True** | RUN `versions-before.txt`; READ git's `config.c`, which has no such name at v2.30.2; DOCS release notes |
| Nothing in the action names a git version or checks one | **True of the action.** The repository knew: `HISTORY_ACTION_PLAN.md:745` says "git 2.31 and later", and the facts' own probe refuses an older git (`GitProbe.cs:31`), so every fact that would have failed is skipped there | READ |
| On a private repository `record` fails at its first `ls-remote` | **True without a checkout.** From one that kept its token, as in the README's own workflow, `ls-remote` answers with the checkout's credential and `record` fails at `fetch`. So it does lean on the job's checkout, which `README.md:223` says it never does | RUN `edges-before.txt` |
| From 2.28 `read` warns the same | **True for a private repository.** A public one is read, with no credential | RUN |
| Where the machine has a helper, git authenticates with what it holds | **True, and the job is green.** On a real Debian 11, two reads and two records made 24 requests as the machine's user and none with the token. The helper was asked 14 times and told to store 14 times | RUN `debian11.txt` |
| Before 2.28 `read` stops at `init -b`, and `record` exits there with no annotation | **True:** exit 129. Without the `-b` a public repository would still not be read, because a first `fetch --filter` needs 2.28 as well | RUN |
| It commits with the machine's line-ending conversion and hooks | **Half.** `prepare-commit-msg`, `post-commit` and `reference-transaction` ran. `--no-verify` skips `pre-commit`, `commit-msg` and `pre-push`. No line ending is converted on a branch the tool made: its `.gitattributes` says `text eol=lf`, which `core.autocrlf` does not override | RUN `edges-before.txt`; READ `HistoryFormat.cs:57` |
| This is about self-hosted runners and `container:` jobs | **True, and the two distributions it names are the unlikely ones** (2.4) | RUN, DOCS |
| `git init`, then `symbolic-ref`, in place of `-b` makes it worse | **True on its own.** Once the settings reach git it is right, as the push names the branch. The local name matters only to a machine that sets something for a branch by its name (5.2) | RUN |
| Fix: compare `git version` with 2.31 before the first git command | **Right to refuse a push made as somebody else, wrong for `read` on a public repository,** and it finds none of 2.2 and only half of 2.3 | RUN |

## 2. What was measured

Everything here was first run at `895980fe`, while the plan was written, and again on 2026-12-28 at `870e20dd`, before the
change and with it. The results kept are the second round's. What both rounds ran agrees row for row.

### 2.1 Thirteen gits (RUN, `versions-*.txt`)

2.17.1, 2.18.0, 2.20.1, 2.25.0, 2.26.2, 2.27.0, 2.28.0, 2.30.2, 2.31.0, 2.32.0, 2.39.2, 2.43.0 and 2.56.1, each against a private
and a public repository, on a machine with and without a credential helper. "The machine" is that helper's identity. Every version
inside a column did the same.

| Today | 2.17 to 2.27 | 2.28 to 2.30 | 2.31 to 2.56 |
|---|---|---|---|
| `read`, private | warns: unknown switch `b'` | warns: could not read Username. With a helper: reads, as the machine | reads, with the token |
| `read`, public | the same warning | reads, with no credential | reads, with the token |
| `record`, private | fails: could not read Username. With a helper: exit 129, no annotation | fails the same. With a helper: **pushes as the machine, green** | pushes, with the token |
| `record`, public | exit 129, no annotation | fails: could not read Username. With a helper: **pushes as the machine, green** | pushes, with the token |

With the change, all 104 cells are right: every request on every version carries the token, the first one included, and the helper is
never asked. From 2.31 on the requests are today's.

The new route was also forced on every version, whatever it reads from `GIT_CONFIG_COUNT` (`versions-forced.txt`): 104 right again. So
nothing hangs on telling an old git from a new one.

The real images of #185's two distributions agree with these cells (`images.txt`), and so does Git for Windows 2.30.2
(`windows.txt`).

### 2.2 A machine with settings of its own, on a current git (RUN, `edges-*.txt`, git 2.53.0)

The README's "What git is told" (`README.md:279-284`) makes five promises about the scripts' git. Two do not hold.

| The machine has | Today | With the change |
|---|---|---|
| a header for a longer URL than the server's, such as `http.https://github.com/<owner>/.extraheader` | it is sent in the token's place: `read` and `record` run as the machine, green | the token |
| an askpass program (`core.askPass`, `GIT_ASKPASS` or `SSH_ASKPASS`), and the token is wrong or empty | it is asked, twice by `read` and four times by `record`. A real one opens a window and waits | not asked |
| a checkout in the job's directory that rewrites the server's URL, or whose configuration does not parse | `record`'s two `ls-remote` calls follow the rewrite, its `fetch` and `push` do not. The second stops `record` at the branch's name | neither matters |
| a helper for that server alone, a `.netrc`, a rewrite that puts a credential in the URL, or a repository since renamed | right | right |
| a `.netrc` or a credential in a rewritten URL, and the token is empty, as a secret that is not set is | `record` pushes as the machine, green | `record` stops and says that the token is empty |
| a job that sets `GIT_TRACE_CURL=1`, on git 2.31 or 2.32 | the header is in a file of the job's temporary directory | it is in none |
| a rewrite to another server | the token is not sent there | the same |
| a proxy, or anything else, set for the runner's folder alone (`includeIf "gitdir:…"`) or for a remote (`hasconfig:…`) | `record`'s two `ls-remote` calls hear it only from a checkout in that folder. In a job with none `record` fails | heard |

Why the first: for a setting that names a URL, "Longer matches take precedence" (DOCS), and the scripts name the server (`git.sh:35`,
`:46`). Why the second: git asks an askpass program before it looks at `GIT_TERMINAL_PROMPT` (READ `prompt.c`, `git_prompt`).

On a git before 2.31 the `.netrc` and the credential in the URL win as well today: no header is sent, so curl answers from the one and
git from the other. With the change neither does (RUN, the second half of `edges-*.txt`).

### 2.3 A machine without something (RUN, `net-images.txt`, `edges-*.txt`)

| The machine | What the action says today |
|---|---|
| `mcr.microsoft.com/dotnet/sdk:10.0-azurelinux3.0`: SDK 10.0.405, git 2.45.4, no `awk`. The one on Azure Linux 4.0 has none either | `gate`: `Kronikol.Tool 5.35.2 needs a .NET 10 SDK to install, and this machine has : add actions/setup-dotnet …`, which would change nothing. `record`: exit 127, no annotation |
| `…/sdk:10.0-alpine`: git 2.54.1, no `bash` | nothing: no step of it can start (INFERRED) |
| `…/sdk:10.0` (Ubuntu 24.04): git 2.43.0 | nothing is missing |
| no git, or a git configuration that does not parse | `record`: `branch 'kronikol-history' is not a branch name git takes`. `read` quotes git, and is right |
| a ledger `read` could not reach | `gate`: `there is no ledger yet to read this run against … the first record starts one`, with a ledger there |

`tool.sh:25` and `:27` look for the SDK with `awk`. `record.sh:54-55` throws git's words away and names the branch.

### 2.4 Who can meet which

- **GitHub's hosted machines: none of it.** They carry git 2.55 (`HISTORY_ACTION_PLAN.md` §2.4) and `awk`.
- **Missing `awk`: any job in those images.** Kronikol runs on `net10.0` alone (READ `Directory.Build.props:6`), so its users'
  containers are .NET 10's, and Azure Linux is one of the three Linux distributions .NET publishes them on (DOCS).
- **An old git: on supported systems, a self-hosted Windows machine whose Git for Windows was never updated.** GitHub's runner and
  .NET 10 both support Windows Server 2016 and later (DOCS). MinGit 2.30.2's own configuration sets `credential.helper=manager-core`
  and `core.autocrlf=true` (RUN), so there the helper is the default, not an exception. Debian 11 and Ubuntu 20.04 are on GitHub's
  list for runners and not on .NET 10's, and their own support ended on 2026-08-31 and 2025-05-31 (DOCS). The SDK runs on Debian 11
  all the same (RUN `debian11.txt`).
- **The header, askpass, a broken configuration:** any self-hosted machine, whatever its git.

So few people meet any one of these. What makes them worth fixing is that the bad outcomes are silent: a green job that pushed with
somebody else's credential, or an error that sends the reader to the wrong place.

### 2.5 The wiki's manual recipe (RUN, `recipe-before.txt`)

"Without the action" (`Cross-Run-History.md:235-238` and `:296-301` at wiki `1be80f3`) tells git the same things the same way. On 2.30.2
it sends no token and pushes as the machine's helper; on 2.56.1 a header for the owner wins and an askpass program is asked. #185 does
not mention it.

## 3. The underlying problem

**The action depends on its machine and never finds out what the machine is.** It passes git five instructions through a channel that
fails in silence, uses `awk` as if every image had it, and discards what git says when git fails. Whatever is missing, the reader is
told about the next thing that broke: the token, the branch name, the SDK. Or nothing breaks, and the job is green on somebody else's
credential.

Of the two ways to deal with a dependency like that, checking for it and not having it, #185 asks for the first. The second is
available for all of these.

**Why nothing caught it:**
- The facts skip where git is older than 2.31, so the one place that knew the requirement used it to stay quiet.
- The live lane ran on virtual machines only. CI has one container job, in .NET's Ubuntu image, which has everything, and it runs the
  facts and not the action.
- Each promise in "What git is told" had a fact for one shape: a header for the server, a helper for everything, a prompt.

## 4. What was compared

| | What | Verdict |
|---|---|---|
| A | #185: compare versions, `read` warns, `record` fails | Ends the public reads that work on 2.28 to 2.30. Finds nothing of 2.2, and an old git's users get an error where E gives them their history |
| B | Ask git for one of the settings it was given. `record` refuses, and `read` goes on and names git only when something stops it | Built, and its facts passed too ([`alternative-b.diff`](HISTORY_ACTION_MACHINE_PLAN.harness/prototype/alternative-b.diff), 93 lines added where E adds 88). It was the second choice, had the owner rather not served old gits (Q1). As kept, it empties `GIT_ASKPASS` and has the header's one key, and would need both corrected as in 5.1 |
| C | What is no secret on git's command line, and the token from a credential helper of the action's own | Built, right on all 104 cells, and **wrong**. The review found that a `.netrc` or a credential in a rewritten URL answers before any helper is asked, so the action still ran as the machine. Git for Windows' bash also made `/n` of a `\n` in the helper's text, and git printed the token. Both came from a second way in for the token |
| D | The same helper for every git, and no header | C's fault, on every git. It is what git's documentation now advises: since 2026-11-24 it says `http.extraHeader` "should not be used to pass credentials" (DOCS). The reasons its commit gives are a header tied to no URL, one on a command line and one in a file, and the action's is none of these |
| **E** | **The same settings in `GIT_CONFIG_PARAMETERS`, for a git that did not hear** | **Chosen.** One way in for the token on every git, sent with the first request, in no file and on no command line. Git calls the variable "an internal implementation detail" (DOCS, the commit that added `GIT_CONFIG_COUNT`), which is a warning about gits to come. Those before 2.31 are finished, and `git -c` writes this very form. When 2.31 changed the form, it kept reading the old one "to support any callers which manually used the old format" (DOCS) |
| F | The token in a configuration file | A weaker rule for every machine, for the sake of a few |
| G | An askpass program that prints the token | C's fault again, and a file |

## 5. The design

It is in the action's folder, its facts are in `tests/Kronikol.Tests/Templates`, and the lane is `.github/workflows/history-action.yml`.

### 5.1 `git.sh`: say it where every git listens

`kh_git_config` sets each pair as today, and also keeps it as `git -c` would quote it. After the last one, git is asked for one of the
settings, and a git that has not heard is given them all where it does listen:

```bash
if [ "$(git -C "$KH_TEMP" config --get core.hooksPath 2> /dev/null)" != "$KH_NO_HOOKS" ]; then
  export GIT_CONFIG_PARAMETERS="${GIT_CONFIG_PARAMETERS:+$GIT_CONFIG_PARAMETERS }$KH_GIT_PARAMETERS"
fi
```

- **It asks, and does not compare versions.** If it ever misread, the second variable is right on every git (2.1).
- **A quote in a setting is escaped,** because the path of the hooks is one of them and can hold one (`o'brien`). A fact runs in such a
  directory.
- **The header has two keys, the server and the remote's whole URL.** Git takes the longest that matches. The whole URL wins over anything
  the machine holds, and the server still covers a machine that rewrites the URL to another on the same server, which works today. Git
  sends one header either way.
- **The action has a credential helper of its own,** scoped to the server and set on every git. Git asks it only once the header has been
  refused, and gets the same token. So a wrong token ends as `Authentication failed for '<remote>'` in place of `could not read Username …
  terminal prompts disabled`, and neither a wrong nor an empty one reaches an askpass program. That is one more request, and only on a
  failure. Its text names the variable that holds the token.
- **The header is spelled `Authorization:`.** `actions/checkout` writes it in capitals, and so did this. Git hides it where it traces its
  requests, but up to 2.32 only when it is spelled that way. What a phase quotes of git leaves such a line out as well: the message is cut
  to a length, and no mask would know half a header.
- **`GIT_ASKPASS` is left alone.** Emptying it would be shorter, and would break a machine whose proxy password or certificate comes from
  such a program (found by the review). A fact holds it.

### 5.2 `read.sh` and `record.sh`

- Neither uses `init -b`, which git has from 2.28. `record` points `HEAD` at the data branch with `symbolic-ref`. The push would name the
  branch in any case, but on `main` the ledger's commit would get what the machine sets for `main` (`includeIf "onbranch:main"`, to sign
  what is committed there, say).
- `read` fetches without a filter when the filtered fetch fails, as every first one does before 2.28. The tip then comes whole, and the
  README's "fetches only what it reads" says so. The second fetch says `--no-filter`, because git keeps the filter of a fetch that failed:
  without it a server that refuses the filter was asked for the same twice.
- `record` stops when the token is empty. Every push needs one, and without it git takes what else it finds for the server.
- `record` says `cannot record on '<branch>' (<what git said>); nothing was recorded`. That is right for a bad name, a missing git and a
  broken configuration alike.
- `record` starts its own repository before it asks the server anything, and asks from there, as `read` does. So `README.md:223` becomes
  true, and what the machine sets for repositories by their place or their remote (`includeIf`) reaches every question. The branch's name
  is checked from the job's temporary directory.
- `record` names it when git cannot start that repository. Only `read` did.
- **Both work beside a program that looks into their folders** (13.1). Where an old folder cannot be deleted they take another: Windows
  deletes none that a virus scanner or an editor has open, and `record` used to end there after a lost race, with no annotation. And the
  tip is fetched into a ref of the action's own. `FETCH_HEAD`, where both looked for it, is whatever was fetched there last, by anybody.

### 5.3 `tool.sh` and `lib.sh`: no `awk`

The SDK is found by a `while read` loop, and `warn-ledger-mb` is turned into bytes by a small function, which reads the number a value
starts with, as `awk` did: `50`, `0.5` and `50MB` all count.

### 5.4 `gate.sh`

Without a ledger it says which of three things is so: the read phase named none (and its own message says whether there is none yet or
it could not be read), `KRONIKOL_HISTORY` is `off`, or the file it names is not there. The result stays `no-ledger`, and when the phase
passes and fails does not change.

### 5.5 The README

A section before "Inputs and outputs":

> **What the machine needs.** GitHub's hosted runners have all of it, but for `ubuntu-slim`, which has no .NET SDK. A self-hosted runner, or
> the image of a job's `container:`, needs: **bash**, which the steps run in (an Alpine image has none until it is installed); **git 2.18 or
> later**, for `read` and `record`; and **a .NET 10 SDK**, for `record` and `gate`.

2.17.1 passed as well. 2.18 is the oldest git `actions/checkout` itself uses (READ `git-command-manager.ts:15`), below which it downloads
the files another way, so it is a line people meet already. "What git is told" is rewritten to what is now true.

### 5.6 The wiki

- "On CI": the line "Its git is its own" links to the README's new section.
- The manual recipe's two blocks get the header's two keys and its spelling (5.1), the helper of their own, and a record step that
  asks from its own repository. The recipe stays a recipe: it states that it needs git 2.31, its record step checks that before the
  first request, and its read step names git's version when it fails. Nor does it get what 5.2 does for a machine where another program
  looks into the folders, which GitHub's own are not. Both blocks are in the harness (`recipe/`), #246's shortening loop included.
- They ran on 2.30.2, 2.31.0 and 2.56.1, on five machines and in a job that traces its git (`recipe-after.txt`), and through the
  scenarios the page before was accepted with, its own and #246's (`recipe-scenarios.txt`). There they do what the page does, but for
  git's version in a warning.
- **Two faults of their first form, for whoever edits them next.** With the header's key for the whole URL alone they pushed as the
  machine, on 2.56.1, where the machine rewrites the URL to another on the same server and has a `.netrc`. Today's page does not. And the
  record step's check compared the path of the hooks, which Git Bash gives to git in another form, so where the job's directory had a
  POSIX path a current git was called too old. It asks for the token's header now, which is what its message is about.
- `HISTORY_ACTION_PLAN.harness/recipe_manual_*.sh` change with them, since that harness holds the page to its copies.

### 5.7 The live lane

It had never run in a container. Two additions, both in `history-action.yml`, which runs only when the folder changes:

- a fourth leg of `test` in `mcr.microsoft.com/dotnet/sdk:10.0-azurelinux3.0`, which is a container and has no `awk`;
- a job on Debian 11 (`buildpack-deps:bullseye-scm`, pinned by digest; its last push was on 2026-08-25) that reads the ledger and records
  a run of its own with git 2.30.2.

The check job then counts four legs, seven further runs and four artifacts, and so does the fact that runs its script
(`The_lanes_check_counts_a_leg_whichever_attempt_recorded_it`).

## 6. From finding to fact

New facts are in `HistoryActionMachineTests` unless marked. An old git, and a machine without a program, are stood in for by a shell
function that bash loads (`StandInMachine`), because a stub on `PATH` never wins under Git for Windows. The stand-in gave what the real
2.27.0 and 2.30.2 gave in all 32 cells compared, but for the number of requests (`stand-in.txt`). Each mutation breaks one guard, and a fact
noticed 41 of the 42 (`mutations.txt`). The one it did not is `core.autocrlf=false`, which is today's and stays: the
branch's own `.gitattributes` keeps the ledger's line endings with or without it.

| Finding | Fact | Mutations |
|---|---|---|
| An old git | `An_old_git_uses_the_token_and_nothing_of_the_machines` (2.30.2, 2.27.0), on a machine with a helper, an owner's header, a `.netrc`, a credential in the URL, hooks and `core.autocrlf` | told nothing, as today; hooks or header left; `init -b` in either phase; no fetch without a filter |
| | `An_old_git_reads_a_public_repository`, green today, and it has to stay so | |
| | `An_old_git_puts_the_token_on_no_command_line_in_no_file_and_in_no_output` | |
| | `An_old_git_in_a_directory_with_a_quote_in_its_name_hears_every_setting`, not on Windows, where Git's bash hands git no such path | the quote not escaped |
| An old git told in the form 2.31 gave the variable | the same, as the stand-in refuses that form like a real one | the new form written |
| What the job itself gives git in its environment | `What_the_job_gives_git_in_its_environment_stays` | it dropped, for either git |
| A header for the owner | `Nothing_the_machine_holds_for_the_server_is_sent_in_place_of_the_token` | the header for the server, as today |
| A wrong or empty token | `A_wrong_token_is_named_as_one_whatever_the_git`, `An_askpass_program_of_the_machines_is_never_asked` | no helper of its own; the machine's helpers left |
| An empty token | `With_an_empty_token_record_pushes_as_nobody_else` | `record` goes on without one |
| The header in a trace, or in a message | `What_a_phase_quotes_of_git_leaves_the_header_out`; statically `The_scripts_git_waits_for_nobody_and_hides_the_header_where_it_traces`; on real old gits `edges.sh`, `curl-trace` | the header in capitals; the line quoted |
| The token on a command line | `Every_script_that_runs_git_sources_git_sh_and_none_puts_a_credential_on_a_command_line_or_in_a_file` | the token handed to another program |
| A server that takes no filter | `A_server_that_takes_no_filter_is_read_all_the_same` | the second fetch without `--no-filter` |
| Another server, or another URL on this one | `A_server_the_machine_rewrites_the_URL_to_is_not_sent_the_token`, `A_URL_rewritten_within_the_server_is_sent_the_token` | the header, or the helper, for every server; the header for the remote alone |
| A proxy whose password comes from an askpass program | `A_proxys_password_still_comes_from_the_machines_askpass_program`, green today | `GIT_ASKPASS` emptied |
| No git; a configuration that does not parse | `Without_git_record_says_so_and_does_not_blame_the_branch_name`, `A_machine_whose_git_configuration_does_not_parse_is_named_by_both_phases` | the branch name blamed |
| No `awk` | `Without_awk_the_SDK_is_found_and_a_large_ledger_is_warned_of`, and in `HistoryActionStaticTests` that no script calls it | the SDK or the size worked out with `awk`; `50MB` no longer read |
| More than one SDK | `The_newest_SDK_runs_the_tool`, in `HistoryActionToolTests` | the oldest that will do |
| The checkout's configuration | `The_jobs_checkout_configures_none_of_the_actions_git` | the name, the tip or the default branch asked from the checkout |
| What the machine sets by a repository's place or remote | `What_the_machine_sets_for_its_repositories_reaches_every_question` | the tip or the default branch asked from outside a repository |
| What the machine sets for a branch by its name | `What_the_machine_sets_for_its_first_branch_does_not_reach_the_ledgers_commit` | `HEAD` left where `git init` put it |
| A folder Windows does not delete | `A_folder_the_machine_holds_open_does_not_cost_the_run`, `Phases_run_twice_in_a_job_whose_folders_the_machine_holds_open_work_both_times` | the phase left to end there |
| Another program's fetch in the same folder | `A_program_that_fetches_in_the_phases_repositories_changes_nothing` | the tip looked for in `FETCH_HEAD`, in either phase |
| A repository git cannot start | `A_repository_git_cannot_start_is_named_by_both_phases` | git's failure left to end the phase |
| The gate's words | `A_gate_without_a_ledger_says_why_there_is_none` | the old words; no reason given |
| What the machine needs | `The_readme_says_what_the_machine_needs` | the git line left out |

## 7. Order, and when each step is done

| Step | What | Done when |
|---|---|---|
| S1 | The facts, seen red; then the scripts and the README; the changelog's `[Unreleased]` | The new facts fail on today's scripts, all but seven cases that hold already (the public read, no token to another server on either git, a rewrite within the server and the job's own settings on a current one, a proxy's password, and nothing of what the machine sets for its first branch), and pass after. The mutations read as in section 6. CI's Linux, Windows and macOS legs of the template facts are green |
| S2 | The lane, on a branch of this repository, dispatched there | Every leg is green, the container leg and Debian 11 among them. The check counts 4, 7 and 4. This is the first proof on a real runner's container |
| S3 | S1 and S2 on `main` | CI on `main`'s tip is green |
| S4 | The wiki: the recipe, its prose, and the link | `extract_recipe.py` finds no difference from the harness's copies. The recipe's own scenarios (`s1` W5, `s6` H3 to H5 and H8), `recipe.sh` and #246's `wiki-recipe.sh` pass on the page's text, as they did on 2026-12-28 with the blocks put into a copy of it |
| S5 | The next release folds `[Unreleased]` | The tag that carries it is named on #185, which is then closed |

**Bump:** none at the merge, as no package holds the folder (`HISTORY_ACTION_PLAN.md` §7). It is a bug fix, so it counts as a patch
towards the next release. No Kronikol4J ledger entry: no report byte changes.

**The changelog calls out what changes for somebody:** on a machine whose git, header or helper made the action run as another identity,
it now runs with `token`. If that token cannot write, `record` fails, naming the refusal, where it was green before. And an empty `token`
no longer falls back to an askpass program that answers for the server: it ends as `Authentication failed`.

## 8. Questions for the owner

Answered on 2026-12-28: both as recommended.

| | Question | Recommended |
|---|---|---|
| **Q1** | An old git: (a) made to work, as section 5 has it, or (b) refused by `record` and named by `read`, as #185 asks but with public reads kept (section 4's B)? | **(a).** It is no more code, and an old git's users get their history in place of an error. (b) is the choice if you would rather not rest on a variable git calls its own, though only gits that are finished get it |
| **Q2** | May S4 go out with S3, before a release? The recipe uses released tools only, and today's text can push with the wrong credential | **Yes** |

## 9. Other plans and sessions

| Plan | What it needs from this one, or the reverse |
|---|---|
| `HISTORY_SIZE_PLAN.md` (#246), under way in the same folder | Its R0 was on `main` first: a loop after the fold that shortens a ledger near GitHub's limit. Its R3 puts `record --max-size` in the loop's place and adds a `max-ledger-mb` input, and a job to the lane. Its session has the merge worked out: two spots in `record.sh`, the check of the branch's name and the `warn-ledger-mb` comparison. A number of megabytes is `kh_megabytes`' to read and not `awk`'s, which a fact here refuses |
| `RUN_IDENTITY_PLAN.md` (#230) | Shipped first, as 5.36.5. It took a limit out of the README and changed a comment in `gate.sh`, neither touched here |
| `AZURE_DEVOPS_PARITY_PLAN.md` (2.4) | Would carry these scripts, and gains from 5.2: its agent leaves a header for the whole repository URL in a checkout (`:461`), the longest match there is. With `bearer` the action's helper still answers in basic form, after a refusal only, which has to be tried there |
| `HISTORY_ACTION_PLAN.md` | §4.8 and §4.9 describe the header for the server and git's settings. They have a line pointing here |

## 10. What this plan does not do

- **It does not check for bash or the usual tools** (`find`, `sed`, `od`, `base64`). Each of .NET 10's Linux images looked at has the
  tools, and without bash no script starts at all.
- **It does not send the token where the machine rewrites the URL to,** another server or SSH. That is today's rule and a deliberate one: there
  the action is whoever the machine is, and the README says so.
- **It does not stop a redirect.** Where the repository's server sends git on to another one, the header goes along, as `actions/checkout`'s
  does. GitHub sends it to GitHub.
- **It does not outrank `GIT_CONFIG_PARAMETERS` set by the job itself** on a git from 2.31 on. Git sets that variable for its own children, and
  a job has `GIT_CONFIG_COUNT`.
- **It does not take git's advice against the header** (section 4, D).
- **It does not change `save`,** which uses neither git nor `awk`, or the tool.
- **It does not raise the facts' own floor or lower it:** their fixtures need git 2.31.

## 11. What is not known

- **Git Credential Manager itself on an old git.** The helper in these runs is a stand-in that writes down what it is asked.
- **How often a self-hosted machine has such a header or an askpass program.** Nothing counts them.

## 12. Sources

Read on 2026-12-27.

| What | Where |
|---|---|
| `GIT_CONFIG_COUNT` is new in 2.31.0, `init -b` in 2.28.0 | git's `Documentation/RelNotes/2.31.0.adoc` and `2.28.0.adoc` |
| `GIT_CONFIG_PARAMETERS` is internal, and a header holding a token is the use the newer variables were made for | git commit `d8d77153eafd` (2021-01-12) |
| Its old form is still read, on purpose, and what that form is | git commit `f9dbb64fadf5`; `config.c` at v2.17.1, at v2.30.2 and on `master` |
| The longest URL wins; `http.extraHeader` is not for credentials | git's `Documentation/config/http.adoc`; commit `c9d86aab4b` (2026-11-24) |
| Askpass before `GIT_TERMINAL_PROMPT`; an empty helper clears the list | git's `prompt.c` and `credential.c` on `master` |
| `actions/checkout` uses git from 2.18 on, and the REST API below it; a sparse checkout needs 2.28 | actions/checkout `src/git-command-manager.ts:13-16` on `main` |
| Paths in a container step | actions/runner `src/Runner.Worker/Handlers/StepHost.cs` and `Container/ContainerInfo.cs` on `main`, whose latest release is v2.339.1 |
| Systems GitHub's runner supports | docs.github.com, "Self-hosted runners reference" |
| Systems .NET 10 supports | dotnet/core `release-notes/10.0/supported-os.md`, updated 2026-09-28 |
| What .NET's images install | dotnet/dotnet-docker `src/sdk/10.0/*/amd64/Dockerfile`, and the images themselves |
| Debian 11's and Ubuntu 20.04's last days and gits | debian.org/releases/bullseye, wiki.debian.org/LTS, packages.debian.org, endoflife.date/ubuntu, launchpad.net |
| GitHub's limits on unauthenticated requests cover "cloning repositories over HTTPS" | GitHub changelog, 2025-05-08, "Updated rate limits for unauthenticated requests" |
| github.com answers a wrong credential with 401 on a public repository too | RUN `github.txt` |

## 13. Execution (2026-12-28)

### 13.1 What was built

Sections 5 and 6 as written, on `870e20dd`. The facts went in first and failed on the scripts as they were: 31 of the 38 new cases on
Linux, 30 on Windows, where one does not apply. The 7 that passed are the ones S1 names.

What came out differently, and what was found on the way:

- **The gate's message was reworded.** Its first form, seen in a real log, did not say plainly what a reader has to do with it.
- **A fact had stopped proving its guard.** `HISTORY_ACTION_PLAN.harness/mutations.py` was run again, as two of its anchors had moved with
  the lines they name. 24 of its 25 breaks were caught. The one that was not takes out `record`'s rule that a half-staged rotation
  (`runs/.incoming-*`) is not folded, and it was not caught on `main` either, since the tool has the same rule by now. The rule still
  matters to somebody who pins an older tool, so `Record_folds_a_workspace_path_without_artifacts` looks at what the tool is handed.
  With that all 25 are caught.
- **An independent review of the code** ran it on six gits, in both of the lane's images and on Windows, and broke things on purpose. What it
  found, and what came of it:

  | Found | Done |
  |---|---|
  | To stay clear of the checkout, `record` asked the server from the job's temporary directory. That is no repository, so a proxy the machine sets by place or by remote (`includeIf`) no longer reached it, and `record` failed where it had worked | It asks from its own repository, as `read` does, and so does the wiki's recipe |
  | Without `init -b` the ledger's commit got what the machine sets for its own first branch, such as a signature | `HEAD` points at the data branch |
  | With an empty token `record` pushed with a `.netrc`, or with a credential in a rewritten URL (not new) | It stops, and says so |
  | `read` looked for the tip in `FETCH_HEAD`, which any other fetch in that folder empties, and then said that the branch held no ledger yet (not new) | The tip has a ref of its own |
  | Up to 2.32 git wrote the header into a trace, as it was spelled in capitals (not new from 2.31 on) | It is spelled `Authorization:` |
  | The second fetch of `read` kept the filter the server had refused (not new) | It asks for none |
  | A redirect takes the header along, and behind a URL rewrite to SSH or to another server the action is the machine (not new) | Section 10, and the second in the README |
  | Six things could be broken with no fact failing, among them the form in which an old git is told | Five have a fact or a static rule now. The sixth is `core.autocrlf=false` (section 6) |
  | Seven sentences of the README, the changelog, the wiki draft and a script were not quite true | Corrected |

- **An editor open on the machine.** VS Code's git extension opens every new repository it sees on the disk for a second or more, and it and other
  extensions fetch in each. The review met it as the emptied `FETCH_HEAD`, and the facts on Windows as folders they could not delete, 9
  times in one run: Windows deletes none that is open. `record` could have ended the same way after a lost race. The scripts work beside
  such a program now. The origins of the facts and of this harness also answered its fetches 401, so the machine's own credential manager
  was asked, and it noted each origin in the person's git configuration (`credential "http://127.0.0.1:<port>"`, harmless). They serve
  their own git now and nobody else's. VS Code also writes a key of its own into each repository, which the fact that `read` leaves the
  checkout alone took for `read`'s. The session that looks after CI's flaky tests met the same folders that day, and the facts'
  clean-up is its: it waits for such a folder before it leaves it (#280).

### 13.2 Verification

On the code as it went in. "Right" is the phase done with the job's token on every request, and the machine's helper not asked.

| What | Before | With the change |
|---|---|---|
| The 38 new cases (`facts.txt`) | 31 fail on Linux, 30 on Windows, where one does not apply | none fails |
| Every fact under `tests/Kronikol.Tests/Templates` | | 241, none failing; 26 skipped on Linux for want of Node or Python, 1 on Windows |
| 13 gits, 8 cells each (`versions-*.txt`) | 40 of 104 right | 104, and 104 with the new route given to every git |
| Debian 11's and Ubuntu 20.04's images (`images.txt`) | none of 16 right | 16 |
| Debian 11 from the first record to a clean `history verify`, with the published tool (`debian11.txt`) | 24 requests as the machine's user; its helper asked 14 times and told to store 14 times | 24 requests with the job's token; the helper not asked |
| .NET 10's images on Azure Linux 3.0 and 4.0 (`net-images.txt`) | `gate` finds no SDK, `record` exits 127 | both work |
| bash 3.2.57, on a current git and two stand-ins (`bash32.txt`) | | 24 of 24 right |
| Git for Windows 2.30.2 and 2.53.0 (`windows.txt`) | | 16 of 16 right |
| `stand-in.sh` against the real gits (`stand-in.txt`) | the same in 16 of 16 cells | the same in 16 of 16 |
| 42 guards broken in turn (`mutations.txt`) | | a fact notices 41 |

github.com answered as the origin here does (`github.txt`): this repository's own ledger is read with no token on git 2.30.2, and a token
that is not real ends as `Authentication failed`.

### 13.3 On GitHub

Two runs of the lane. The [first](https://github.com/lemonlion/Kronikol/actions/runs/52317270427), green in all its 14 jobs, was on the
change before the review. The [second](https://github.com/lemonlion/Kronikol/actions/runs/52363484495) was on the scripts as they went in
(`lane.txt`). It is the same lane without its macOS leg, for which GitHub had found no machine in 50 minutes. 12 of its 13 jobs were green
when this was written. The last, which checks what the others left on the two branches, was waiting for a machine too, so its check was
made here, on the same two branches:

- **The Azure Linux container** (`dotnet/sdk:10.0-azurelinux3.0`, no `awk`) gated, saved, recorded and read its ledger back. It is the
  first job container the action has run in on a real runner.
- **Debian 11's git 2.30.2** read the ledger and recorded a run on it with the job's token.
- **Windows** passed as before, and in the first run macOS did too.
- **The check** counted every leg, the seven further runs and the artifacts, no run and no roster line twice, and `history verify` found
  nothing in either ledger.

### 13.4 The wiki

Changed with the merge, as Q2 has it: the line on the machine's needs, the two blocks and the prose around them. `extract_recipe.py` finds the
blocks equal to `recipe/`, which the scenarios ran on (`recipe-after.txt`, `recipe-scenarios.txt`). Read once more before it went out, the
recipe still spelled the header in capitals. On git 2.31 and 2.32, which it accepts, a job that traces its git then had the token in the
trace with every request. It is spelled as the action's now. The page says that the action up to `v5.39.0`, and a copy of the folder made
before 29 December, needs git 2.31.

### 13.5 What is left

- **S5:** the next release folds `[Unreleased]`. Its tag is then named on #185, which is closed.
- **Git Credential Manager on an old git** has still not been tried (section 11).
- **`bearer`** gets its first use with Azure DevOps (`AZURE_DEVOPS_PARITY_PLAN.md` 4.5 and 3.13), where the action's own helper has to be
  tried after a refusal.
