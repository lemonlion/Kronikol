#!/bin/bash
# One run in two processes, one reports folder and one id: Place order fails in both, so the first is kept under runs/. Does an
# import of the folder count the attempts as a record of it does?
source "$(dirname "$0")/common.sh"
root=$RV/retry-that-fails-again; rm -rf "$root"; mkdir -p "$root"
one() { KRONIKOL_HISTORY="$root/none.jsonl" KRONIKOL_KEEP_RUNS=5 "$RNEW" "$root/Reports" --run-id gitlab:9007:1 --at "$1" "Place order|$2|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu" > "$root/run.log" 2>&1 || echo "RUN FAILED"; }
for second in fail pass; do
  rm -rf "$root/Reports"; one 2026-12-07T10:00:00Z fail; one 2026-12-07T10:05:00Z $second
  echo "##### Place order fails, then: $second (kept: $(ls "$root/Reports/runs" 2> /dev/null | wc -l))"
  for how in record import; do for k in "5.35.2 $KOLD" "prototype $K3"; do set -- $k
    L=$root/$second-$how-$1.jsonl; "$2" history init --history "$L" > /dev/null 2>&1
    "$2" history $how "$root/Reports" --history "$L" > "$root/$how.log" 2>&1
    printf '%-7s %-10s %s\n' "$how" "$1" "$(grep '"t":"run"' "$L" | grep -oE '"(results|attempts)":"[^"]*"' | tr '\n' ' ')"
  done; done
done
