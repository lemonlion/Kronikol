#!/bin/bash
# Off CI, new library, prototype tool. Two shards run; Place order (shard A) breaks. The developer re-runs shard A alone and merges
# it with shard B's report of the first time. Which shard's process ended first decides what the merged gate says.
source "$(dirname "$0")/common.sh"
tool=${1:-new}; K=$KNEW; R=$RNEW; [ $tool = old ] && { K=$KOLD; R=$ROLD; }
root=$RV/one-shard-rerun-locally-$tool; rm -rf "$root"; mkdir -p "$root"
mapfile -t A < <(pad "A"); mapfile -t B < <(pad "B")
for n in 1 2 3; do
  run $R "$root/a$n" --at 2026-12-0${n}T10:00:01Z "${A[@]}" "Place order|pass|100|POST:/orders:Orders" &
  run $R "$root/b$n" --at 2026-12-0${n}T10:00:02Z "${B[@]}" "Refund order|pass|100|POST:/refunds:Payments"; wait
done
run $R "$root/a7" --at 2026-12-07T10:00:01Z "${A[@]}" "Place order|fail|100|POST:/orders:Orders" &
run $R "$root/b7" --at 2026-12-07T10:00:02Z "${B[@]}" "Refund order|pass|100|POST:/refunds:Payments"; wait
run $R "$root/a8" --at 2026-12-07T10:20:00Z "${A[@]}" "Place order|fail|120|POST:/orders:Orders"
rec() { "$K" history record "$root/$1" --history "$L" > /dev/null 2>&1; }
for first in a b; do
  second=b; [ $first = b ] && second=a
  L=$root/h-$first.jsonl; "$K" history init --history "$L" > /dev/null 2>&1
  for n in 1 2 3; do rec $first$n; rec $second$n; done
  rec ${first}7; rec ${second}7; rec a8
  mkdir -p "$root/m-$first"
  "$K" merge "$root/a8" "$root/b7" -o "$root/m-$first/Combined.html" --history "$L" > "$root/m-$first.log" 2>&1
  "$K" history gate "$root/m-$first/Combined.krkl" --history "$L" > "$root/g-$first.log" 2>&1; code=$?
  echo "$tool | shard $first's line first | merge: $(hist < "$root/m-$first.log") | gate exit $code, $(tail -1 "$root/g-$first.log")"
done
