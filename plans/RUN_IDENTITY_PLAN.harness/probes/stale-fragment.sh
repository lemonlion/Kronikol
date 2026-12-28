#!/bin/bash
# A run that writes no History.run.json, in the folder of one that did, with the runs not kept: whose results does a
# reader of the report get? Menu passes throughout; Place order passes in run 1 and fails in run 2.
#
#   K=... R=... SW=... stale-fragment.sh
source "$(dirname "$0")/lib.sh"
root=$SW/stale
fresh "$root"
one() { # ledger or off, keep runs, at, how Place order ends
  KRONIKOL_HISTORY=$1 KRONIKOL_KEEP_RUNS=$2 "$R" "$root/reports-$2" --at "$3" "Place order|$4|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu" > "$root/run.log" 2>&1 \
    || { echo "a run FAILED"; tail -3 "$root/run.log"; }
}
for keep in off 5; do
  ledger=$root/history-$keep.jsonl
  "$K" history init --history "$ledger" > /dev/null 2>&1
  one "$ledger" "$keep" "$(at 1)" pass
  one off "$keep" "$(at 2)" fail
  folder=$root/reports-$keep
  echo "##### run 1 with history, run 2 without it, runs kept: $keep"
  echo "the report on top        $("$K" query scenarios "$folder" 2> /dev/null | grep -m1 'Place order' | tr -s ' ' | cut -d' ' -f2,6-)"
  echo "beside it                $(cd "$folder" && ls -d History.run.json runs 2> /dev/null | tr '\n' ' ')"
  echo "query history            $("$K" query history "$folder" --history "$ledger" 2>&1 | history_line)"
  echo "                         $("$K" query history "$folder" --history "$ledger" 2>&1 | grep -m1 -o 'run local:[^ ]*')"
  "$K" history gate "$folder" --history "$ledger" > "$root/gate.log" 2>&1; code=$?
  echo "history gate             exit $code, $(grep -m1 '^pass rate' "$root/gate.log"), $(tail -1 "$root/gate.log")"
done
