#!/bin/bash
# A ledger in which merge=union left another run's line twice: is it counted twice, and does the scenario view open?
source "$(dirname "$0")/common.sh"
root=$RV/line-left-twice; rm -rf "$root"; mkdir -p "$root"
L=$root/h.jsonl; "$KOLD" history init --history "$L" > /dev/null 2>&1
for n in 1 2 3 4; do
  po=pass; [ $n -ge 3 ] && po=fail
  run $ROLD "$root/r$n" --at 2026-12-0${n}T10:00:00Z "Place order|$po|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu"
  [ $n -le 3 ] && "$KOLD" history record "$root/r$n" --history "$L" > /dev/null 2>&1
done
grep '"t":"run"' "$L" | tail -1 > "$root/dup"; cat "$root/dup" >> "$L"
echo "ledger: $(ids "$L")"
for k in "5.35.2 $KOLD" "prototype $K3"; do set -- $k
  echo "$1 | $("$2" query history "$root/r4" --history "$L" 2>&1 | hist)"
  "$2" query history "$root/r4" --history "$L" 2>&1 | grep -A1 'Place order' | tail -1 | cut -c1-140
  echo "--- query history s0"; "$2" query history "$root/r4" s0 --history "$L" 2>&1 | head -12 | cut -c1-200; echo "exit ${PIPESTATUS[0]}"
done
echo "--- verify"; "$KOLD" history verify --history "$L" 2>&1 | tail -3 | cut -c1-200
