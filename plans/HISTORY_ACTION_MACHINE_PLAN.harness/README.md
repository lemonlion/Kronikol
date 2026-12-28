# Harness for HISTORY_ACTION_MACHINE_PLAN

What the plan measured, and how to measure it again. The scripts run the action's own `read.sh`, `record.sh` and `gate.sh`, as their
steps run them, against an origin over HTTP that writes down whose credential each request carried.

## Scripts

| File | What it does |
|---|---|
| `common.sh` | Sourced by the rest: the origin, a job with a home and a temporary directory of its own, one phase run with an environment built for it, and what it said and did |
| `origin.py` | The origin: a private and a public repository, and a redirect for a renamed one. It knows the job's token and the machine's identity, and never logs either |
| `matrix.sh` | One git: `read` and `record`, private and public, on a machine with and without a credential helper. It stops when the git is not the version it was told |
| `versions.sh` | `matrix.sh` for every git in a directory of them |
| `edges.sh` | A machine without git, a broken configuration, askpass programs, headers, helpers, a `.netrc` and URL rewrites of its own, settings for the runner's folder alone, an empty token, a job that traces its git, a checkout's configuration, hooks, and a gate after a failed read. `GIT_VERSION` runs it on another git |
| `stand-in.sh` | The machine's git acting as an old one, for `STAND_IN=<version> matrix.sh …`. The facts have the same in C# |
| `debian11.sh` | Everything real: run in `buildpack-deps:bullseye-scm`, it installs the .NET 10 SDK, and records and reads with the published tool |
| `recipe.sh` | The wiki's manual recipe, the two blocks it is given, on five machines and in a job that traces its git. `recipe/` holds them as the page has them since this plan |
| `mutations.py` | Each guard broken in turn, and the facts that notice |

Every script takes a fresh work directory and refuses one that is there. None deletes anything outside it.

## The gits

Prebuilt, from conda-forge, one environment each:

```bash
micromamba create -y -p <gits>/2.30.2 --override-channels -c conda-forge git=2.30.2
bash versions.sh <gits> <the action's folder>/scripts <work> <results file>
```

`PATH`'s own git serves the origins and has to be a recent one. On Windows, `matrix.sh` runs under Git Bash with an unpacked MinGit's
`cmd` directory as the git to test.

## The design that was not chosen

`prototype/alternative-b.diff`, for `git apply` at the repository's root on `870e20dd`, the commit before the change: an old git refused by
`record` and named by `read` (section 4, B). It still empties `GIT_ASKPASS`, which the review found to break a proxy whose password
comes from there. Its own facts were not kept.

## Results

From 2026-12-28, on `main` at `870e20dd` and with the change: before and after, in a file's name or in its headings.

| File | |
|---|---|
| `versions-before.txt`, `versions-after.txt` | 13 gits, 8 cells each, on `870e20dd` and with the change |
| `versions-forced.txt` | The same with `GIT_CONFIG_PARAMETERS` given to every git, whatever it reads |
| `images.txt` | The same cells in the real Debian 11 and Ubuntu 20.04 images |
| `stand-in.txt` | `stand-in.sh` against the real 2.27.0 and 2.30.2 |
| `edges-before.txt`, `edges-after.txt` | `edges.sh` on git 2.53.0, then the credential cases again on 2.30.2 |
| `net-images.txt` | .NET 10's images: their git, what they lack of what the scripts call, and what `gate` and `record` say in them. The report and the fragment are dummies, so a tool that refuses them is a tool that was found, installed and run |
| `debian11.txt` | `debian11.sh` before the change and with it |
| `recipe-before.txt`, `recipe-after.txt` | `recipe.sh` on the page's blocks, as of wiki `1be80f3`, and on `recipe/` |
| `recipe-scenarios.txt` | `recipe/` through the scenarios of `HISTORY_ACTION_PLAN.harness` and through `HISTORY_SIZE_PLAN.harness/scripts/wiki-recipe.sh`, against the page before it |
| `windows.txt` | Git for Windows 2.30.2 and 2.53.0 under Git Bash |
| `bash32.txt` | `matrix.sh` under bash 3.2.57, on a current git and on `stand-in.sh` |
| `github.txt` | What github.com answers with no credential and with a wrong one, and `read.sh` against this repository with git 2.30.2 |
| `facts.txt` | The facts before the change and with it, on Linux and natively on Windows |
| `mutations.txt` | `mutations.py`, and the older `HISTORY_ACTION_PLAN.harness/mutations.py` on the same scripts |
| `lane.txt` | The live lane on GitHub: each job, its git, and what the check counted |

Traps met on the way:

- A relative path to the git under test falls back to `PATH`'s own after a `cd`, and every version then passes. `matrix.sh` checks.
- Git for Windows' bash makes slashes of the backslashes in an argument it takes for a path. In design C a `\n` in the helper's text put the
  token into the username, and git printed it. No Linux run could show it.
- A stub `git` on `PATH` never wins under Git for Windows' bash.
- Git Bash gives git a POSIX path in an environment variable as a Windows one, so what git says of a setting is not always what it was given.
  `kh_native` in the action's scripts is for that. The recipe has none, and asks git for the token's header.
- `sq_dequote` in an old git refuses `GIT_CONFIG_PARAMETERS` with a space at its start.
- An editor open on the machine opens every repository a run makes, and may fetch in it. A 401 to that fetch asks the person's own credential
  manager, and the fetch empties `FETCH_HEAD` under the script being measured. The origin serves the harness's own git and nobody else's.
