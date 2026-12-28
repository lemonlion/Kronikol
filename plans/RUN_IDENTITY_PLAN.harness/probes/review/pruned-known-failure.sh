#!/bin/bash
# Section 5.4's rule for a run with no line, at the gate: a test that has failed since run 1, gated again after its run's line was pruned.
source "$(dirname "$0")/common.sh"
root=$RV/pruned-known-failure; rm -rf "$root"; mkdir -p "$root"
gh() { env GITHUB_ACTIONS=true CI=true GITHUB_RUN_ID=$((9000+$1)) GITHUB_RUN_ATTEMPT=1 GITHUB_RUN_NUMBER=$1 GITHUB_REF_NAME=main GITHUB_REF=refs/heads/main GITHUB_SHA=abc$1 GITHUB_REPOSITORY=o/r GITHUB_SERVER_URL=https://github.com GITHUB_EVENT_NAME=push "${@:2}"; }
L=$root/h.jsonl; "$K3" history init --history "$L" > /dev/null 2>&1
for n in 1 2 3 4 5 6; do
  gh $n env KRONIKOL_HISTORY="$root/none.jsonl" "$RNEW" "$root/r$n" --at 2026-12-0${n}T10:00:00Z "Known failure|fail|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu" > "$root/r$n.log" 2>&1 || echo FAILED
  rm -f "$root/none.jsonl"
  gh $n "$K3" history record "$root/r$n" --history "$L" > /dev/null 2>&1
done
cp "$L" "$root/pruned.jsonl"; "$K3" history prune --window 2 --history "$root/pruned.jsonl" > /dev/null 2>&1
for led in h pruned; do for k in "5.35.2 $KOLD" "with-the-rule $K3"; do set -- $k
  gh 3 "$2" history gate "$root/r3" --history "$root/$led.jsonl" > "$root/g.log" 2>&1; c=$?
  echo "$led | $1 | $(hist < "$root/g.log") | gate exit $c, $(tail -1 "$root/g.log")"
done; done
echo "--- does compact drop a line left twice, as verify says it does?"
cp "$RV/line-left-twice/h.jsonl" "$root/dup.jsonl"; "$KNEW" history compact --history "$root/dup.jsonl" 2>&1 | tail -1 | cut -c1-160; echo "after compact: $(ids "$root/dup.jsonl")"
