#!/bin/bash
# Off CI, new library, prototype tool: the merged report imported first, then the shards' own reports.
source "$(dirname "$0")/common.sh"
root=$RV/import-merge-then-shards; rm -rf "$root"; mkdir -p "$root"
mapfile -t A < <(pad "A"); mapfile -t B < <(pad "B")
run $RNEW "$root/s1" --at 2026-12-07T10:00:01Z "${A[@]}" "Place order|fail|100|POST:/orders:Orders"
run $RNEW "$root/s2" --at 2026-12-07T10:00:09Z "${B[@]}" "Refund order|pass|100|POST:/refunds:Payments"
mkdir -p "$root/m" "$root/c1" "$root/c2"
"$KNEW" merge "$root/s1" "$root/s2" -o "$root/m/Combined.html" > "$root/m.log" 2>&1
cp "$root/s1/TestRunReport.krkl" "$root/c1/"; cp "$root/s2/TestRunReport.krkl" "$root/c2/"
L=$root/h.jsonl; "$KNEW" history init --history "$L" > /dev/null 2>&1
echo "### prototype: import the merged report, then each shard's"
"$KNEW" history import "$root/m/Combined.krkl" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-170
"$KNEW" history import "$root/c1" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-170
"$KNEW" history import "$root/c2" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-170
echo "    ledger: $(ids "$L")"
L=$root/h2.jsonl; "$KNEW" history init --history "$L" > /dev/null 2>&1
echo "### prototype: import the merged report, then record the shards' fragments"
"$KNEW" history import "$root/m/Combined.krkl" --history "$L" 2>&1 | grep -E '^(imported|duplicate|not imported)' | cut -c1-170
"$KNEW" history record "$root/s1" "$root/s2" --history "$L" 2>&1 | grep -E '^(recorded|duplicate)' | cut -c1-170
echo "    ledger: $(ids "$L")"
# the next run, everything still failing: how many runs does Place order's history show?
run $RNEW "$root/next" --at 2026-12-08T10:00:01Z "${A[@]}" "Place order|fail|100|POST:/orders:Orders"
"$KNEW" query history "$root/next" --history "$L" 2>&1 | hist
"$KNEW" query history "$root/next" --history "$L" 2>&1 | grep -A1 'Place order' | cut -c1-150
