#!/bin/bash
# One flavour: six recorded runs, then a seventh that changes something for every verdict history gives, merged before
# and after `kronikol history record`. Then every other reader of the merged report, and of a shard copied without the
# files beside it, asked the same question after the record.
#
#   K=... R=... SW=... every-verdict.sh <gh|ado|gitlab|local|gh-custom>
source "$(dirname "$0")/lib.sh"
flavour=$1
root=$SW/every/$flavour
fresh "$root"
ledger=$root/history.jsonl
"$K" history init --history "$ledger" > /dev/null 2>&1

mapfile -t pad < <(padding)
# The run must not append its own line here, so that "before the record" exists for every flavour: history is off for it.
one() { # run number, scenarios...
  local n=$1; shift
  made "$root/run$n" && return
  env $(envs "$flavour" "$n") KRONIKOL_HISTORY="$root/none$n.jsonl" "$R" "$root/run$n" $(custom "$flavour" "$n") --at "$(at "$n")" "${pad[@]}" "$@" > "$root/run$n.log" 2>&1 \
    || { echo "run $n FAILED"; tail -3 "$root/run$n.log"; }
  rm -f "$root/none$n.jsonl"
}
record() { env $(envs "$flavour" "$1") "$K" history record "$root/run$1" --history "$ledger" 2>&1 | grep -E '^(recorded|duplicate|not recorded)' ; }

PLACE='GET:/menu:Menu,POST:/orders:Orders'
for n in 1 2 3 4 5 6; do
  refund=pass; [ "$n" -ge 5 ] && refund=fail
  one "$n" "Place order|pass|100|$PLACE" "Refund order|$refund|100|POST:/refunds:Payments" "Cancel order|pass|100|DELETE:/orders/1:Orders" \
    "List orders|pass|100|GET:/orders:Orders" "Track order|pass|100|GET:/orders/1:Orders" "Old scenario|pass|100|GET:/menu:Menu" &
done
wait
for n in 1 2 3 4 5 6; do record "$n" > /dev/null; done
# Run 7: Place order breaks, Refund order is fixed, Cancel order takes ten times as long for the first time, List orders
# makes its call twice for the first time, Track order calls a service nobody called before, Old scenario is gone and
# New scenario arrives.
one 7 "Place order|fail|100|$PLACE" "Refund order|pass|100|POST:/refunds:Payments" "Cancel order|pass|1000|DELETE:/orders/1:Orders" \
  "List orders|pass|100|GET:/orders:Orders,GET:/orders:Orders" "Track order|pass|100|GET:/orders/1:Orders,GET:/prices:Pricing" "New scenario|pass|100|GET:/menu:Menu"

merge() { mkdir -p "$root/$1"; env $(envs "$flavour" 7) "$K" merge "$root/run7" -o "$root/$1/Combined.html" --history "$ledger" > "$root/$1.log" 2>&1; }
failure() { grep -m1 '^History:' "$1" | cut -c1-170; }

echo "##### $flavour"
merge m-before
echo "merge before the record  $(history_line < "$root/m-before.log")"
echo "                         $(failure "$root/m-before/Failures.md")"
cp "$ledger" "$root/before.jsonl"
echo "record                   $(record 7 | cut -c1-70)"
merge m-after
echo "merge after the record   $(history_line < "$root/m-after.log")"
echo "                         $(failure "$root/m-after/Failures.md")"

# Every reader of the merged data file, the run recorded, each in the run's own environment.
merged=$(ls "$root"/m-after/Combined.krkl "$root"/m-after/Combined.json 2> /dev/null | head -1)
echo "query history <merged>   $(env $(envs "$flavour" 7) "$K" query history "$merged" --history "$ledger" 2>&1 | history_line)"
echo "query failures <merged>  $(env $(envs "$flavour" 7) KRONIKOL_HISTORY="$ledger" "$K" query failures "$merged" 2>&1 | grep -m1 -iE '^ *history:' | cut -c1-170)"
env $(envs "$flavour" 7) "$K" history gate "$merged" --history "$ledger" > "$root/gate-after.log" 2>&1; after=$?
env $(envs "$flavour" 7) "$K" history gate "$merged" --history "$root/before.jsonl" > "$root/gate-before.log" 2>&1; before=$?
echo "history gate <merged>    before the record: exit $before, $(tail -1 "$root/gate-before.log") | after: exit $after, $(tail -1 "$root/gate-after.log")"
cp "$ledger" "$root/import.jsonl"
env $(envs "$flavour" 7) "$K" history import "$merged" --history "$root/import.jsonl" > "$root/import.log" 2>&1
echo "history import <merged>  $(grep -E '^(imported|duplicate) ' "$root/import.log" | cut -c1-110) | ledger lines $(ledger_ids "$ledger" | wc -w) -> $(ledger_ids "$root/import.jsonl" | wc -w)"

# The same readers over the shard's own report, copied on its own as an artifact upload of the data file is.
mkdir -p "$root/copy"; cp "$root"/run7/TestRunReport.krkl "$root/copy/"
echo "query history <copy>     $(env $(envs "$flavour" 7) "$K" query history "$root/copy" --history "$ledger" 2>&1 | history_line)"
env $(envs "$flavour" 7) "$K" history gate "$root/copy" --history "$ledger" > "$root/gate-copy.log" 2>&1; copied=$?
echo "history gate <copy>      after the record: exit $copied, $(tail -1 "$root/gate-copy.log")"
env $(envs "$flavour" 7) "$K" history gate "$root/copy" --history "$ledger" --fail-on behaviour-change > "$root/gate-behaviour.log" 2>&1; copied=$?
echo "  --fail-on behaviour-change  exit $copied, $(tail -1 "$root/gate-behaviour.log")$(grep -q 'behaviour verdicts off' "$root/gate-behaviour.log" && echo ' (behaviour verdicts off)')"
cp "$ledger" "$root/import2.jsonl"
env $(envs "$flavour" 7) "$K" history import "$root/copy" --history "$root/import2.jsonl" > "$root/import2.log" 2>&1
echo "history import <copy>    $(grep -E '^(imported|duplicate) ' "$root/import2.log" | cut -c1-110) | ledger lines $(ledger_ids "$ledger" | wc -w) -> $(ledger_ids "$root/import2.jsonl" | wc -w)"
echo "ledger                   $(ledger_ids "$ledger")"
