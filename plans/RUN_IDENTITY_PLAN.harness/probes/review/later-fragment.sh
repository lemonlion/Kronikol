#!/bin/bash
# The reverse of section 2.9: the LATER run's History.run.json beside an EARLIER report (the later run wrote no data file, or its
# data file could not replace one held open). Menu passes; Place order fails in the report, passes in the later run.
source "$(dirname "$0")/common.sh"
for lib in old new; do
  R=$ROLD; [ $lib = new ] && R=$RNEW
  root=$RV/later-fragment-$lib; rm -rf "$root"; mkdir -p "$root"
  L=$root/h.jsonl; "$K3" history init --history "$L" > /dev/null 2>&1
  one() { KRONIKOL_HISTORY=$L KRONIKOL_KEEP_RUNS=off "$R" "$root/$1" --at "$2" "Place order|$3|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu" > "$root/$1.log" 2>&1 || echo FAILED; }
  one r0 2026-12-01T10:00:00Z pass
  one r1 2026-12-02T10:00:00Z fail
  one r2 2026-12-03T10:00:00Z pass
  mkdir -p "$root/mix"; cp "$root/r1/TestRunReport.krkl" "$root/mix/"; cp "$root/r2/History.run.json" "$root/mix/"
  for k in "5.35.2 $KOLD" "prototype $K3"; do set -- $k
    "$2" history gate "$root/mix" --history "$L" > "$root/g.log" 2>&1; c=$?
    echo "library $lib, tool $1 | report: $("$2" query scenarios "$root/mix" 2>/dev/null | grep -m1 'Place order' | tr -s ' ' | cut -d' ' -f2) | $(grep -m1 -o 'run local:[^ ]*' "$root/g.log") | gate exit $c, $(tail -2 "$root/g.log" | tr '\n' ' ')"
  done
done
