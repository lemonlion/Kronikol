#!/bin/bash
# A report whose own line the ledger no longer has, or never had: which runs is it read against? Order passes in runs 1 to
# 4 and fails from run 5 on, so a report of run 3 read against runs 5 to 8 says "fixed" of a test that had never failed.
#
#   OLD=<5.35.2's tool> K=<the prototype's tool> R=<run.cs built> SW=... older-than-the-ledger.sh
: "${OLD:?the published tool}"
source "$(dirname "$0")/lib.sh"
root=$SW/older; fresh "$root"
one() { # run number, how Order ends
  made "$root/run$1" && return
  env $(envs gh "$1") KRONIKOL_HISTORY="$root/none$1.jsonl" "$R" "$root/run$1" --at "$(at "$1")" "Order|$2|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu" > "$root/run$1.log" 2>&1 || echo "run $1 FAILED"
  rm -f "$root/none$1.jsonl"
}
for n in 1 2 3 4; do one "$n" pass & done; for n in 5 6 7 8; do one "$n" fail & done; wait
full=$root/full.jsonl; "$K" history init --history "$full" > /dev/null 2>&1
for n in 1 2 3 4 5 6 7 8; do "$K" history record "$root/run$n" --history "$full" > /dev/null 2>&1; done
cp "$full" "$root/pruned.jsonl"; "$K" history prune --window 4 --history "$root/pruned.jsonl" > /dev/null 2>&1
grep -v '"id":"gh:9003:1"' "$full" > "$root/never.jsonl"
say() { # label, ledger, extra arguments
  local label=$1 ledger=$2; shift 2
  for t in "$OLD" "$K"; do
    env $(envs gh 3) "$t" history gate "$root/run3" --history "$ledger" "$@" > "$root/g.log" 2>&1
    printf '%-38s %-10s %s\n' "$label" "$([ "$t" = "$OLD" ] && echo 5.35.2 || echo prototype)" "$(history_line < "$root/g.log")"
  done
}
echo "##### run 3 of 8, gated again later"
say "its line is there" "$full"
say "pruned to runs 5 to 8" "$root/pruned.jsonl"
say "never recorded, a window of 4" "$root/never.jsonl" --window 4
say "never recorded, a window of all" "$root/never.jsonl"
echo "##### run 7, whose Order fails, gated over a ledger with no run in it"
"$K" history init --history "$root/empty.jsonl" > /dev/null 2>&1
for t in "$OLD" "$K"; do env $(envs gh 7) "$t" history gate "$root/run7" --history "$root/empty.jsonl" > "$root/g.log" 2>&1; code=$?; echo "$([ "$t" = "$OLD" ] && echo 5.35.2 || echo prototype) exit $code, $(tail -1 "$root/g.log")"; done
