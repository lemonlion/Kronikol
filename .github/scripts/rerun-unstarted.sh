#!/usr/bin/env bash
# Runs a workflow run's jobs again when all that kept it from passing is that GitHub never gave them a machine, or lost the one
# it gave.
#
# "The job was not acquired by Runner of type hosted even after multiple attempts": GitHub ran short of macOS machines on
# 2026-12-27 and 28 and cancelled 34 of 76 macOS jobs after a quarter of an hour in the queue, with no step run. Each made its run
# red until somebody pressed Re-run. A run with any other failure in it is left as it is: that is for a person to read.
#
# "The hosted runner lost communication with the server" ended two of the 260 jobs that failed from October 2026 to then. Tests that
# use up a machine's memory end the same way, so that is run again twice and no more.
#
# Two more are left. Where a workflow's runs cancel the one before (macos.yml, the history action's lane), an old run started again
# would cancel the newest one of its branch. And a closed pull request's run would hold one of the few macOS places the account has.
#
#   rerun-unstarted.sh <run id> <attempt>      needs GH_TOKEN and REPOSITORY; DRY_RUN=1 only says what it would do
set -euo pipefail
run=$1 attempt=$2
lacking=0

while IFS=$'\t' read -r id conclusion steps name; do
  [ -n "$id" ] || continue
  # Cancelled with no step run is also what a person's Cancel leaves behind, so the job's own note decides.
  note=$(gh api "repos/$REPOSITORY/check-runs/$id/annotations" --jq '.[].message')
  if [ "$conclusion" = cancelled ] && [ "$steps" = 0 ] && grep -q 'not acquired by Runner' <<< "$note"; then
    lacking=$((lacking + 1))
    echo "never given a machine: $name"
  elif [ "$attempt" -lt 3 ] && grep -q 'runner lost communication with the server' <<< "$note"; then
    lacking=$((lacking + 1))
    echo "lost with its machine: $name"
  else
    echo "left as it is, for $name ended $conclusion"
    exit 0
  fi
done < <(gh api --paginate "repos/$REPOSITORY/actions/runs/$run/attempts/$attempt/jobs?per_page=100" \
  --jq '.jobs[] | select(.conclusion != "success" and .conclusion != "skipped" and .conclusion != "neutral") | [.id, .conclusion, (.steps | length), .name] | @tsv')

if [ "$lacking" = 0 ]; then
  echo "nothing to run again"
  exit 0
fi

IFS=$'\t' read -r workflow number event head path branch < <(gh api "repos/$REPOSITORY/actions/runs/$run" \
  --jq '[.workflow_id, .run_number, .event, "\(.head_repository.owner.login):\(.head_branch)", .path, .head_branch] | @tsv')
newest=$number
if grep -q 'cancel-in-progress: true' "$path"; then
  newest=$(gh api -X GET "repos/$REPOSITORY/actions/workflows/$workflow/runs" -f branch="$branch" -f per_page=1 \
    --jq '.workflow_runs[0].run_number // 0')
fi
if [ "$newest" -gt "$number" ]; then
  echo "left as it is, for it would cancel the newer run of $branch"
elif [ "$event" = pull_request ] &&
  [ "$(gh api -X GET "repos/$REPOSITORY/pulls" -f state=open -f head="$head" --jq length)" = 0 ]; then
  echo "left as it is, for the pull request of $branch is closed"
elif [ -n "${DRY_RUN:-}" ]; then
  echo "would run $lacking job(s) of $run again"
else
  gh run rerun "$run" --failed --repo "$REPOSITORY"
  echo "running $lacking job(s) of $run again"
fi
