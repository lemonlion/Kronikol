#!/bin/bash
# A ledger section 2.4 already damaged: HistoryRunId on Actions, the run recorded as custom:7:1 and then imported by 5.35.2 from its
# merged report as gh:9007:1. The same old report read by the prototype.
source "$(dirname "$0")/common.sh"
root=$RV/ledger-damaged-by-import; rm -rf "$root"; mkdir -p "$root"
gh() { env GITHUB_ACTIONS=true CI=true GITHUB_RUN_ID=$((9000+$1)) GITHUB_RUN_ATTEMPT=1 GITHUB_RUN_NUMBER=$1 GITHUB_REF_NAME=main GITHUB_REF=refs/heads/main GITHUB_SHA=abc$1 GITHUB_REPOSITORY=o/r GITHUB_SERVER_URL=https://github.com GITHUB_EVENT_NAME=push "${@:2}"; }
L=$root/h.jsonl; "$KOLD" history init --history "$L" > /dev/null 2>&1
for n in 1 2 3 7; do
  po=pass; [ $n = 7 ] && po=fail
  gh $n env KRONIKOL_HISTORY="$root/none.jsonl" "$ROLD" "$root/r$n" --run-id custom:$n:1 --at 2026-12-0${n}T10:00:00Z "Place order|$po|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu" > "$root/r$n.log" 2>&1 || echo FAILED
  rm -f "$root/none.jsonl"
  gh $n "$KOLD" history record "$root/r$n" --history "$L" > /dev/null 2>&1
done
mkdir -p "$root/copy"; cp "$root/r7/TestRunReport.krkl" "$root/copy/"
g() { gh 7 "$2" history gate "$root/copy" --history "$L" > "$root/g.log" 2>&1; local c=$?; echo "$1 | $(hist < "$root/g.log") | gate exit $c, $(tail -1 "$root/g.log")"; }
echo "ledger: $(ids "$L")"
g "prototype, before the import     " "$K3"
gh 7 "$KOLD" history import "$root/copy" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-90
echo "ledger: $(ids "$L")"
g "prototype, after 5.35.2's import " "$K3"
