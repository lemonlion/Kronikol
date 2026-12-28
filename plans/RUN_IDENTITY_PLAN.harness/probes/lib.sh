#!/bin/bash
# What every probe here shares. Set before sourcing:
#   K   the kronikol tool to measure
#   R   the fixture, run.cs built (dotnet build run.cs -o <folder>; the run executable in it)
#   SW  a scratch folder
: "${K:?the kronikol tool}" "${R:?the built run.cs}" "${SW:?a scratch folder}"

# The environment a provider gives a job, for run number $2. Set by hand: a simulation, never a real runner.
envs() { # flavour, run number
  case $1 in
    gh | gh-custom) echo "GITHUB_ACTIONS=true CI=true GITHUB_RUN_ID=$((9000 + $2)) GITHUB_RUN_ATTEMPT=1 GITHUB_RUN_NUMBER=$2 GITHUB_REF_NAME=main GITHUB_REF=refs/heads/main GITHUB_SHA=abc$2 GITHUB_REPOSITORY=o/r GITHUB_SERVER_URL=https://github.com GITHUB_EVENT_NAME=push" ;;
    ado) echo "TF_BUILD=True BUILD_BUILDID=$((9000 + $2)) BUILD_BUILDNUMBER=20261201.$2 BUILD_SOURCEBRANCH=refs/heads/main BUILD_SOURCEVERSION=abc$2 BUILD_REPOSITORY_NAME=r SYSTEM_TEAMFOUNDATIONSERVERURI=https://dev.azure.com/o/ SYSTEM_TEAMPROJECT=p" ;;
    gitlab) echo "GITLAB_CI=true CI=true CI_PIPELINE_ID=$((9000 + $2))" ;;
    local) echo "KRONIKOL_PROBE=local" ;;
  esac
}

# The HistoryRunId the consumer sets, where the wiki advises one (gitlab) or the consumer chose one (gh-custom).
custom() { # flavour, run number
  case $1 in
    gitlab) echo "--run-id gitlab:$((9000 + $2)):1" ;;
    gh-custom) echo "--run-id custom:$2:1" ;;
  esac
}

# When run number $1 ended: a day apart, so a local id has a stamp of its own.
at() { printf '2026-12-%02dT10:00:%02dZ' "$1" "${2:-0}"; }

# Twelve scenarios that never change, so one that goes missing is not a partial run.
padding() { for n in 01 02 03 04 05 06 07 08 09 10 11 12; do printf '%s\n' "Stable $n|pass|100|GET:/health:Menu"; done; }

# The run ids a ledger holds, in order.
ledger_ids() { grep -o '"t":"run","id":"[^"]*"' "$1" | cut -d'"' -f8 | tr '\n' ' '; }

# Start a flavour's folder over. With REUSE=1 the test runs already in it are kept, since a change to the tool alone does
# not change what a run writes: only the ledger and what the tool wrote are made again.
fresh() { # folder
  mkdir -p "$1"
  if [ -n "${REUSE:-}" ]; then
    find "$1" -mindepth 1 -maxdepth 1 ! -name 'run[0-9]*' ! -name 'attempt[0-9]*' ! -name .kronikol -exec rm -rf {} +
  else
    find "$1" -mindepth 1 -delete
  fi
}
# Whether a run's report is there already, to keep.
made() { [ -n "${REUSE:-}" ] && ls "$1"/TestRunReport.* > /dev/null 2>&1; }

# The pointer's or the gate's history line, without the text around it.
history_line() { grep -m1 -oE 'history: .*' | cut -c1-200; }
