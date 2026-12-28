#!/bin/bash
# The same import under Actions, on the published tool: what the shape does today.
source "$(dirname "$0")/common.sh"
root=$RV/import-shards-actions; rm -rf "$root"; mkdir -p "$root"
mapfile -t A < <(pad "A"); mapfile -t B < <(pad "B")
export GITHUB_ACTIONS=true CI=true GITHUB_RUN_ID=9007 GITHUB_RUN_ATTEMPT=1 GITHUB_RUN_NUMBER=7 GITHUB_REF_NAME=main GITHUB_REF=refs/heads/main GITHUB_SHA=abc7 GITHUB_REPOSITORY=o/r GITHUB_SERVER_URL=https://github.com GITHUB_EVENT_NAME=push
run $ROLD "$root/s1" --at 2026-12-07T10:00:01Z "${A[@]}" "Place order|fail|100|POST:/orders:Orders"
run $ROLD "$root/s2" --at 2026-12-07T10:00:09Z "${B[@]}" "Refund order|fail|100|POST:/refunds:Payments"
mkdir -p "$root/copy/shard1" "$root/copy/shard2"
cp "$root/s1/TestRunReport.krkl" "$root/copy/shard1/"; cp "$root/s2/TestRunReport.krkl" "$root/copy/shard2/"
L=$root/h.jsonl; "$KOLD" history init --history "$L" > /dev/null 2>&1
echo "### 5.35.2, Actions: import of two shard reports"; "$KOLD" history import "$root/copy" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-130
L=$root/h2.jsonl; "$KOLD" history init --history "$L" > /dev/null 2>&1
echo "### 5.35.2, Actions: record of the same two shards' fragments"; "$KOLD" history record "$root/s1" "$root/s2" --history "$L" 2>&1 | grep -E 'recorded|duplicate' | cut -c1-130
