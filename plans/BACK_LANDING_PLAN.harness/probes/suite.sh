#!/bin/bash
# suite.sh <out> <parts>: the whole end-to-end suite in parts, from the worktree's own test build
S="${KRONIKOL_235:?the folder the probes were copied to}"; export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off
O="$S/out/$1"; N=$2; mkdir -p "$O"; cd C:/Code/Kronikol-235/tests/Kronikol.Tests.EndToEnd/bin/Debug/net10.0
./Kronikol.Tests.EndToEnd.exe -list classes -noLogo 2>/dev/null | tr -d '\r' | grep "^ *Kronikol" | sed 's/^ *//' | grep -v Probe235 > "$O/classes.txt"
for i in $(seq 0 $((N-1))); do
  args=(); while read -r c; do args+=(-class "$c"); done < <(awk -v n=$N -v i=$i 'NR % n == i' "$O/classes.txt")
  ./Kronikol.Tests.EndToEnd.exe -noLogo -noColor -reporter verbose -maxThreads 2 "${args[@]}" > "$O/g$i.txt" 2>&1 &
done; wait; grep -h "Total:" "$O"/g*.txt
