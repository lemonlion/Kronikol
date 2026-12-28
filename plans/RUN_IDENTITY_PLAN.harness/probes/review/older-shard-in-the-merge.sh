#!/bin/bash
# A merge handed one shard of an older run beside today's (a folder left from last week, or a shard only re-run on Mondays).
# Place order broke four runs ago and has failed since: today's merge should say so.
source "$(dirname "$0")/common.sh"
root=$RV/older-shard-in-the-merge; rm -rf "$root"; mkdir -p "$root"
mapfile -t A < <(pad "A"); mapfile -t B < <(pad "B")
for n in 1 2 3 4 5 6 7; do
  po=pass; [ $n -ge 4 ] && po=fail
  run $RNEW "$root/a$n" --at 2026-12-0${n}T10:00:01Z "${A[@]}" "Place order|$po|10$n|POST:/orders:Orders" &
  [ $n -le 3 ] && run $RNEW "$root/b$n" --at 2026-12-0${n}T10:00:02Z "${B[@]}" "Refund order|pass|10$n|POST:/refunds:Payments"
  wait
done
L=$root/h.jsonl; "$K3" history init --history "$L" > /dev/null 2>&1
for f in a1 b1 a2 b2 a3 b3 a4 a5 a6 a7; do "$K3" history record "$root/$f" --history "$L" > /dev/null 2>&1; done
look() { # label, tool, inputs...
  local label=$1 k=$2; shift 2; mkdir -p "$root/m"
  "$k" merge "$@" -o "$root/m/Combined.html" --history "$L" > "$root/m.log" 2>&1
  "$k" history gate "$root/m/Combined.krkl" --history "$L" > "$root/g.log" 2>&1; local c=$?
  echo "$label | $(hist < "$root/m.log") | gate exit $c, $(tail -1 "$root/g.log")"
}
echo "ledger: $(ids "$L")"
look "prototype, today's shard A alone          " "$K3" "$root/a7"
look "prototype, today's A with B of 3 December " "$K3" "$root/a7" "$root/b3"
look "5.35.2,    today's A with B of 3 December " "$KOLD" "$root/a7" "$root/b3"
