#!/usr/bin/env bash
# What the action's read.sh and record.sh do on one git: against a private and a public repository, on a machine with
# no credential helper and on one whose helper holds the machine's own identity.
#
# Usage: matrix.sh <label> <directory of the git to test, or - for PATH's> <scripts directory> <work directory>
#   One tab-separated line per cell on standard output. The jobs stay under <work directory>/<label>/jobs.
# PHASES, REPOS and HELPERS narrow it. STAND_IN names a version for stand-in.sh to act as, in place of a real old git.
set -uo pipefail
. "$(dirname "$0")/common.sh"
label=$1 git_dir=$2 scripts=$(cd "$3" && pwd)
# The label is the git that runs, or nothing here means anything: a relative path would fall back to PATH's own.
if [ "$git_dir" != - ]; then
  git_dir=$(cd "$git_dir" && pwd) || exit 2
  case "$("$git_dir/git" version)" in "git version $label" | "git version $label."*) ;; *) echo "$git_dir/git is not $label" >&2; exit 2 ;; esac
fi
world "$4/$label"

cell() {
  job "$1-$2-$3" "$2"
  [ "$3" = none ] || machine_helper
  phase "$1" "$scripts" "$git_dir" ${STAND_IN:+BASH_ENV="$H/stand-in.sh" STAND_IN="$STAND_IN"}
  printf '%s\t%s\t%s\t%s\texit %s\t%s\t%s\t%s\t%s\n' "$label" "$1" "$2" "$3" "$STATUS" "$(did)" "$(seen)" "$(asked)" "$(said)" > "$JOB/line"
}

pids=
for phase in ${PHASES:-read record}; do
  for repo in ${REPOS:-private public}; do
    for helper in ${HELPERS:-none helper}; do cell "$phase" "$repo" "$helper" & pids="$pids $!"; done
  done
done
wait $pids
cat "$W"/jobs/*/line
