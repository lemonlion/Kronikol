#!/bin/bash
# One run of two shards, each a process of its own, six times over and then a seventh that changes something. What the
# ledger then holds for the run, and what a merge of the two shards reads before and after.
#
#   K=... R=... SW=... shards.sh <gh|gitlab|local|local-auto>
#
# local-auto is the default off CI: the ledger is found above the reports, and each process appends its own line as it
# ends, so there is no moment between the run and the record for a merge to go in.
source "$(dirname "$0")/lib.sh"
flavour=$1
env_flavour=${flavour%-auto}
root=$SW/shards/$flavour
# Each process of local-auto appends its own line, in order, so its runs are the thing measured and are never kept.
[ "$flavour" = local-auto ] && REUSE=
fresh "$root"
if [ "$flavour" = local-auto ]; then
  mkdir -p "$root/.kronikol"; ledger=$root/.kronikol/history.jsonl
else
  ledger=$root/history.jsonl
fi
"$K" history init --history "$ledger" > /dev/null 2>&1
mapfile -t pad < <(padding)

one() { # run number, shard number, scenarios...
  local n=$1 s=$2; shift 2
  made "$root/run$n/shard$s" && return
  local hist=KRONIKOL_HISTORY="$root/none-$n-$s.jsonl"
  # A folder of the consumer's own holds .kronikol above the reports, as a repository does.
  [ "$flavour" = local-auto ] && hist=KRONIKOL_PROBE=auto
  env $(envs "$env_flavour" "$n") "$hist" "$R" "$root/run$n/shard$s" $(custom "$env_flavour" "$n") --at "$(at "$n" "$s")" "${pad[@]:$(((s - 1) * 6)):6}" "$@" > "$root/run$n-$s.log" 2>&1 \
    || { echo "run $n shard $s FAILED"; tail -3 "$root/run$n-$s.log"; }
  rm -f "$root/none-$n-$s.jsonl"
}
record() { env $(envs "$env_flavour" "$1") "$K" history record "$root/run$1" --history "$ledger" 2>&1 | grep -E '^(recorded|duplicate|not recorded)'; }
merge() { mkdir -p "$root/$1"; env $(envs "$env_flavour" 7) "$K" merge "$root/run7" -o "$root/$1/Combined.html" --history "$ledger" > "$root/$1.log" 2>&1; }

for n in 1 2 3 4 5 6; do
  if [ "$flavour" = local-auto ]; then
    one "$n" 1 "Place order|pass|100|POST:/orders:Orders"
    one "$n" 2 "Refund order|fail|100|POST:/refunds:Payments"
  else
    one "$n" 1 "Place order|pass|100|POST:/orders:Orders" &
    one "$n" 2 "Refund order|fail|100|POST:/refunds:Payments" &
  fi
done
wait
[ "$flavour" = local-auto ] || for n in 1 2 3 4 5 6; do record "$n" > /dev/null; done
one 7 1 "Place order|fail|100|POST:/orders:Orders"
[ "$flavour" = local-auto ] || cp "$ledger" "$root/before.jsonl"
one 7 2 "Refund order|pass|100|POST:/refunds:Payments"

echo "##### $flavour"
if [ "$flavour" = local-auto ]; then
  echo "merge before the record  there is none: each process appended its line as it ended"
else
  merge m-before
  echo "merge before the record  $(history_line < "$root/m-before.log")"
  record 7 | cut -c1-90 | sed 's/^/record                   /'
fi
merge m-after
echo "merge after the record   $(history_line < "$root/m-after.log")"
grep '^History:' "$root/m-after/Failures.md" | cut -c1-170 | sed 's/^/                         /'
merged=$(ls "$root"/m-after/Combined.krkl "$root"/m-after/Combined.json 2> /dev/null | head -1)
echo "query history <merged>   $(env $(envs "$env_flavour" 7) "$K" query history "$merged" --history "$ledger" 2>&1 | history_line)"
env $(envs "$env_flavour" 7) "$K" history gate "$merged" --history "$ledger" > "$root/gate.log" 2>&1; code=$?
echo "history gate <merged>    after the record: exit $code, $(tail -1 "$root/gate.log")"
ids=$(ledger_ids "$ledger")
echo "ledger                   $(wc -w <<< "$ids") lines, the last four: $(tr ' ' '\n' <<< "$ids" | grep . | tail -4 | tr '\n' ' ')"
echo "                         partial: $(grep '"t":"run"' "$ledger" | grep -c '"partial":true') of $(grep -c '"t":"run"' "$ledger")"
