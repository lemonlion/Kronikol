#!/bin/bash
# An import of a sharded run's shard reports, each copied without its fragment: old tool and prototype, HistoryRunId gitlab.
source "$(dirname "$0")/common.sh"
root=$RV/import-shards; rm -rf "$root"; mkdir -p "$root"
mapfile -t A < <(pad "A"); mapfile -t B < <(pad "B")
for lib in old new; do
  R=$ROLD; [ $lib = new ] && R=$RNEW
  run $R "$root/$lib-s1" --run-id gitlab:9007:1 --at 2026-12-07T10:00:01Z "${A[@]}" "Place order|fail|100|POST:/orders:Orders"
  run $R "$root/$lib-s2" --run-id gitlab:9007:1 --at 2026-12-07T10:00:09Z "${B[@]}" "Refund order|fail|100|POST:/refunds:Payments"
  mkdir -p "$root/$lib-copy/shard1" "$root/$lib-copy/shard2"
  cp "$root/$lib-s1/TestRunReport.krkl" "$root/$lib-copy/shard1/"; cp "$root/$lib-s2/TestRunReport.krkl" "$root/$lib-copy/shard2/"
done
for pair in "old KOLD" "new KNEW" "old KNEW" "new KOLD"; do
  set -- $pair; lib=$1; K=${!2}
  L=$root/$lib-$2.jsonl; rm -f "$L"
  "$K" history init --history "$L" > /dev/null 2>&1
  echo "### library $lib, tool $2: history import <two shard reports, no fragments>"
  "$K" history import "$root/$lib-copy" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-150
  echo "    ledger: $(ids "$L")"
done
