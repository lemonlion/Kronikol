#!/bin/bash
# The single readings the plan quotes: an older tool on a report that has the new key, an import made with --run-id, a run
# whose line is older than the gate's window, what the two files say, and what a merge of nothing says.
#
#   OLD=<5.35.2's tool> K=<the prototype's tool> R=<run.cs built on the prototype> SW=... other-claims.sh
: "${OLD:?the published tool}"
source "$(dirname "$0")/lib.sh"
root=$SW/other; fresh "$root"
ledger=$root/history.jsonl
"$K" history init --history "$ledger" > /dev/null 2>&1
one() { # run number, how Place order ends
  made "$root/run$1" && return
  env $(envs gitlab "$1") KRONIKOL_HISTORY="$root/none$1.jsonl" "$R" "$root/run$1" $(custom gitlab "$1") --at "$(at "$1")" "Place order|$2|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu" > "$root/run$1.log" 2>&1 \
    || echo "run $1 FAILED"
  rm -f "$root/none$1.jsonl"
}
# Place order passes in runs 1 to 4 and fails from run 5 on.
for n in 1 2 3 4; do one "$n" pass & done; for n in 5 6 7; do one "$n" fail & done; wait
for n in 1 2 3 4 5 6; do "$K" history record "$root/run$n" --history "$ledger" > /dev/null 2>&1; done
alone() { mkdir -p "$root/$2"; cp "$root/run$1/TestRunReport.krkl" "$root/$2/"; }
keys() { "$K" decode "$1" 2> /dev/null | tr -d '\n ' | grep -o '"runIds":\[[^]]*\]'; }

echo "##### what the files say"
echo "a run's data file            $(keys "$root/run7/TestRunReport.krkl")"
"$K" merge "$root/run4" "$root/run7" -o "$root/m/Combined.html" > /dev/null 2>&1
echo "a merge of runs 4 and 7      $(keys "$root/m/Combined.krkl")"
"$K" merge "$root/run6" "$root/run7" -o "$root/m2/Combined.html" > /dev/null 2>&1
echo "of 6 and 7, alike in all     $(keys "$root/m2/Combined.krkl"): run 7 is dropped as a copy, as before"
echo "##### 5.35.2's tool on files that have the key"
echo "query summary                $("$OLD" query summary "$root/run7" 2>&1 | grep -m1 scenarios)"
"$OLD" merge "$root/run7" -o "$root/mo/Combined.html" > "$root/mo.log" 2>&1; echo "merge                        exit $?, $("$OLD" query summary "$root/mo/Combined.krkl" 2>&1 | grep -m1 scenarios)"
echo "##### imported with --run-id, an id the report does not say"
alone 7 copy7; cp "$ledger" "$root/import.jsonl"
"$K" history gate "$root/copy7" --history "$ledger" > "$root/g.log" 2>&1; code=$?
echo "the gate before it           exit $code, $(history_line < "$root/g.log")"
echo "import                       $("$K" history import "$root/copy7" --run-id backfill:1:1 --history "$root/import.jsonl" 2>&1 | grep -m1 -E '^(imported|duplicate)' | cut -c1-60)"
"$K" history gate "$root/copy7" --history "$root/import.jsonl" > "$root/g.log" 2>&1; code=$?
echo "the gate after it            exit $code, $(history_line < "$root/g.log"), $(grep -m1 -o 'run backfill[^ ]*' "$root/g.log")"
echo "##### a merge of runs 4 and 7 imported"
imported() { grep -m1 -E '^(imported|duplicate|not imported)' | tr -s ' ' | sed -E 's# [^ ]*Combined.krkl:# Combined.krkl:#'; }
cp "$ledger" "$root/import2.jsonl"
echo "4 recorded, 7 not, 5.35.2    $("$OLD" history import "$root/m/Combined.krkl" --history "$root/import2.jsonl" 2>&1 | imported) | lines $(ledger_ids "$ledger" | wc -w) -> $(ledger_ids "$root/import2.jsonl" | wc -w)"
cp "$ledger" "$root/import3.jsonl"
echo "4 recorded, 7 not, prototype $("$K" history import "$root/m/Combined.krkl" --history "$root/import3.jsonl" 2>&1 | imported) | lines $(ledger_ids "$ledger" | wc -w) -> $(ledger_ids "$root/import3.jsonl" | wc -w)"
"$K" history init --history "$root/import4.jsonl" > /dev/null 2>&1
echo "neither recorded, prototype  $("$K" history import "$root/m/Combined.krkl" --history "$root/import4.jsonl" 2>&1 | imported) | lines 0 -> $(ledger_ids "$root/import4.jsonl" | wc -w)"
echo "##### run 3 of 6, gated with a window of 2: Place order had never failed by then"
alone 3 copy3
for t in "$OLD" "$K"; do "$t" history gate "$root/copy3" --history "$ledger" --window 2 > "$root/g.log" 2>&1; code=$?; echo "$([ "$t" = "$OLD" ] && echo "5.35.2       " || echo "the prototype")                exit $code, $(history_line < "$root/g.log")"; done
echo "##### a merge of a folder with no data file in it, as the wiki's upload of TestRunReport.json leaves it"
mkdir -p "$root/artifacts"; "$OLD" merge "$root/artifacts" -o "$root/nothing.html" > "$root/n.log" 2>&1; code=$?
echo "                             exit $code, $(tail -1 "$root/n.log")"
echo "what a run on the defaults writes: $(cd "$root/run7" && ls TestRunReport.* | tr '\n' ' ')"
