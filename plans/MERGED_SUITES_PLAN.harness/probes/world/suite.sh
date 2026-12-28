#!/usr/bin/env bash
# suite.sh <parts>: the repository's core tests on the prototype, in parts, each from its own copy of the output; names of what fails in suite/
S=$(cd "$(dirname "$0")" && pwd); B="$S/trees/full/tests/Kronikol.Tests/bin/Debug"; N=${1:-3}; O="$S/suite"; rm -rf "$O"; mkdir -p "$O"
[ -f "$B/net10.0/Kronikol.Tests.exe" ] || { echo "the tests are not built"; exit 1; }
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off
"$B/net10.0/Kronikol.Tests.exe" -list classes 2>/dev/null | tr -d '\r' | grep "^ *Kronikol.Tests" | sed 's/^ *//' | sort -u > "$O/classes.txt"
wc -l < "$O/classes.txt"
for i in $(seq 0 $((N-1))); do awk -v n=$N -v i=$i 'NR % n == i' "$O/classes.txt" > "$O/part$i.classes"; rm -rf "$B/part$i"; cp -r "$B/net10.0" "$B/part$i"; done
run() { i=$1; args=(); while read -r c; do args+=(-class "$c"); done < "$O/part$i.classes"; "$B/part$i/Kronikol.Tests.exe" "${args[@]}" -maxThreads 3 > "$O/part$i.txt" 2>&1; rm -rf "$B/part$i"; }
export -f run; export B O; seq 0 $((N-1)) | xargs -P $N -I{} bash -c 'run {}'
grep -h "Total:" "$O"/part*.txt; echo "--- failing"; grep -h "\[FAIL\]" "$O"/part*.txt | sed 's/^ *//; s/ *\[FAIL\]//' | sort -u
echo "suite.sh finished"
