#!/usr/bin/env bash
# rule-upgrade.sh <work dir> <new Kronikol.dll> <new Kronikol.Tool.dll>
# Three runs recorded by 5.34.2 (shape rule 11), and a fourth with a real change made by the library given (rule 12): what
# its merge says, and what the run's own line says. NEW empty: the published 5.35.2. R is the checkout, K the published
# kronikol 5.35.2, which records the runs.
set -euo pipefail
W=$1; LIB=${2:-}; TOOL=${3:-}; R=${R:?the checkout}; K=${K:?the published kronikol, 5.35.2}
mkdir -p "$W/m"; w() { cygpath -w "$1" 2>/dev/null || echo "$1"; }
for v in 5.34.2 5.35.2; do
  mkdir -p "$W/src-$v"
  sed "s/#:package Kronikol@5.27.13/#:package Kronikol@$v/" "$R/plans/CALLS_AND_EVENTS_PLAN.harness/probes/merge-round-trip-rules.cs" > "$W/src-$v/rules.cs"
  dotnet build "$W/src-$v/rules.cs" -o "$W/bin-$v" -p:WarningLevel=0 -v q -nologo > "$W/build-$v.log" 2>&1 &
done; wait
[ -z "$LIB" ] || cp "$LIB" "$W/bin-5.35.2/Kronikol.dll"
as() { env -u KRONIKOL_HISTORY GITHUB_ACTIONS=true GITHUB_RUN_ID=$((2000+$1)) GITHUB_RUN_ATTEMPT=1 GITHUB_REF_NAME=main GITHUB_SHA=abc$1 GITHUB_REPOSITORY=x/y GITHUB_SERVER_URL=https://github.example "${@:2}"; }
new() { if [ -n "$TOOL" ]; then as 4 dotnet "$TOOL" "$@"; else as 4 "$K" "$@"; fi; }
for n in 1 2 3; do as $n dotnet "$W/bin-5.34.2/rules.dll" "$(w "$W/run$n")" - $n 4 > "$W/run$n.log" 2>&1; as $n "$K" history record "$(w "$W/run$n")" --history "$(w "$W/ledger.jsonl")" | tail -1; done
as 4 dotnet "$W/bin-5.35.2/rules.dll" "$(w "$W/run4")" - 4 4 > "$W/run4.log" 2>&1
echo "the merge:            $(new merge "$(w "$W/run4")" -o "$(w "$W/m/merged.html")" --history "$(w "$W/ledger.jsonl")" 2>&1 | grep -m1 '^ *history:' | sed 's/^ *//' || true)"
echo "the run's own line:   $(new history gate "$(w "$W/run4")" --history "$(w "$W/ledger.jsonl")" 2>&1 | grep -m1 '^history:' || true)"
