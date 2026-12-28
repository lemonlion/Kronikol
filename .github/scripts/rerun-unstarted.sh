#!/usr/bin/env bash
# Runs a workflow run's jobs again when all that kept it from passing is that GitHub never gave them a machine.
#
# "The job was not acquired by Runner of type hosted even after multiple attempts": GitHub ran short of macOS machines on
# 2026-12-27 and 28 and cancelled 34 of 76 macOS jobs after a quarter of an hour in the queue, with no step run. Each made its run
# red until somebody pressed Re-run. A run with any other failure in it is left as it is: that is for a person to read.
#
#   rerun-unstarted.sh <run id> <attempt>      needs GH_TOKEN and REPOSITORY; DRY_RUN=1 only says what it would do
set -euo pipefail
run=$1 attempt=$2
unstarted=0

while IFS=$'\t' read -r id conclusion steps name; do
  [ -n "$id" ] || continue
  # Cancelled with no step run is also what a person's Cancel leaves behind, so the job's own note decides.
  if [ "$conclusion" = cancelled ] && [ "$steps" = 0 ] &&
    gh api "repos/$REPOSITORY/check-runs/$id/annotations" --jq '.[].message' | grep -q 'not acquired by Runner'; then
    unstarted=$((unstarted + 1))
    echo "never given a machine: $name"
  else
    echo "left as it is, for $name ended $conclusion"
    exit 0
  fi
done < <(gh api --paginate "repos/$REPOSITORY/actions/runs/$run/attempts/$attempt/jobs?per_page=100" \
  --jq '.jobs[] | select(.conclusion != "success" and .conclusion != "skipped" and .conclusion != "neutral") | [.id, .conclusion, (.steps | length), .name] | @tsv')

if [ "$unstarted" = 0 ]; then
  echo "nothing to run again"
elif [ -n "${DRY_RUN:-}" ]; then
  echo "would run $unstarted job(s) of $run again"
else
  gh run rerun "$run" --failed --repo "$REPOSITORY"
  echo "running $unstarted job(s) of $run again"
fi
