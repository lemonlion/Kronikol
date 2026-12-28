#!/bin/bash
# An old library's report of ONE shard of a run recorded as two (HistoryRunId), read by the prototype's tool.
source "$(dirname "$0")/common.sh"
lib=${1:-old}; R=$ROLD; [ "$lib" = new ] && R=$RNEW
root=$RV/one-shard-of-several-$lib; rm -rf "$root"; mkdir -p "$root"
mapfile -t A < <(pad "A"); mapfile -t B < <(pad "B"); mapfile -t C < <(pad "C")
L=$root/h.jsonl; "$KNEW" history init --history "$L" > /dev/null 2>&1
one() { local n=$1 s=$2; shift 2; run $R "$root/run$n/s$s" --run-id gitlab:$((9000+n)):1 --at $(printf '2026-12-%02dT10:00:%02dZ' $n $s) "$@"; }
for n in 1 2 3; do
  one $n 1 "${A[@]}" "Place order|pass|100|POST:/orders:Orders" & one $n 2 "${B[@]}" "Refund order|pass|100|POST:/refunds:Payments"; wait
  one $n 3 "${C[@]}"
  "$KNEW" history record "$root/run$n" --history "$L" > /dev/null 2>&1
done
one 7 1 "${A[@]}" "Place order|fail|100|POST:/orders:Orders" & one 7 2 "${B[@]}" "Refund order|pass|100|POST:/refunds:Payments"; wait
one 7 3 "${C[@]}"
cp "$L" "$root/before.jsonl"
"$KNEW" history record "$root/run7" --history "$L" 2>&1 | grep -E '^recorded' | cut -c1-120
mkdir -p "$root/copy" "$root/m2" "$root/m3"
cp "$root/run7/s1/TestRunReport.krkl" "$root/copy/"
gate() { "$KNEW" history gate "$1" --history "$2" > "$root/g.log" 2>&1; local c=$?; printf '%-52s exit %s, %s | %s\n' "$3" "$c" "$(tail -1 "$root/g.log")" "$(hist < "$root/g.log")"; }
echo "### $lib library, prototype tool"
gate "$root/copy" "$root/before.jsonl" "one shard's report alone, before the record"
gate "$root/copy" "$L" "one shard's report alone, after it"
"$KNEW" merge "$root/run7/s1/TestRunReport.krkl" "$root/run7/s2/TestRunReport.krkl" -o "$root/m2/Combined.html" > "$root/m2.log" 2>&1
"$KNEW" merge "$root/run7" -o "$root/m3/Combined.html" > "$root/m3.log" 2>&1
gate "$root/m2/Combined.krkl" "$root/before.jsonl" "a merge of two of the three shards, before"
gate "$root/m2/Combined.krkl" "$L" "a merge of two of the three shards, after"
gate "$root/m3/Combined.krkl" "$L" "a merge of all three, after"
echo "query history on the one shard: $("$KNEW" query history "$root/copy" --history "$L" 2>&1 | hist)"
