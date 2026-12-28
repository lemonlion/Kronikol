#!/bin/bash
# One project built for two frameworks: two runs with ids of their own, the same scenarios and results, ended in the same second.
# Import of the two reports folders (each with its History.run.json), and of the two data files alone.
source "$(dirname "$0")/common.sh"
for lib in old new; do
  R=$ROLD; [ $lib = new ] && R=$RNEW
  root=$RV/two-frameworks-$lib; rm -rf "$root"; mkdir -p "$root/alone/net8.0" "$root/alone/net10.0"
  for t in net8.0 net10.0; do
    run $R "$root/full/$t/Reports" --run-id "build:77:$t" --at 2026-12-07T10:00:00Z "Place order|pass|100|POST:/orders:Orders" "Menu|pass|100|GET:/menu:Menu"
    cp "$root/full/$t/Reports/TestRunReport.krkl" "$root/alone/$t/"
  done
  for shape in full alone; do for k in "5.35.2 $KOLD" "prototype $K3"; do set -- $k
    L=$root/$shape-$1.jsonl; "$2" history init --history "$L" > /dev/null 2>&1
    echo "library $lib, $([ $shape = full ] && echo "folders with their fragments" || echo "the data files alone      "), tool $1:"
    "$2" history import "$root/$shape" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-110 | sed 's/^/    /'
  done; done
done
