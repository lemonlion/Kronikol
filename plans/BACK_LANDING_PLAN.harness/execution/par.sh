#!/bin/bash
# par.sh <out name> <how many at once> <Class.Method pattern>...   each method in a process of its own, several at once;
# prints a line for each row and a sum. From the worktree's Debug build (or BIN=<folder>).
S="${KRONIKOL_235:?the folder the probes were copied to}"
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off
o="$S/out/exec/$1"; n=$2; shift 2
rm -rf "$o"; mkdir -p "$o"; cd "${BIN:-C:/Code/Kronikol-235/tests/Kronikol.Tests.EndToEnd/bin/Debug/net10.0}" || exit 9
i=0; for m in "$@"; do i=$((i+1)); printf '%s\0%s\0' "$i" "$m"; done |
  xargs -0 -n 2 -P "$n" bash -c './Kronikol.Tests.EndToEnd.exe -noLogo -noColor -reporter verbose -parallel none -method "Kronikol.Tests.EndToEnd.$2" > "$0/$1.txt" 2>&1' "$o"
cat "$o"/*.txt | awk '
  /\[STARTING\]/ { name=$0; sub(/ \[STARTING\].*/,"",name); sub(/.*Kronikol\.Tests\.EndToEnd\./,"",name); failed=""; next }
  /\[FAIL\]/ { failed="FAIL"; next }
  /\[SKIP\]/ { failed="SKIP"; next }
  /Actual:|Expected:|Range:|premise|Timeout|Exception|Look at the network/ { if (failed=="FAIL" && length(why)<220) { line=$0; gsub(/^ +/,"",line); why=why " " line } }
  /\[FINISHED\]/ { t=$0; sub(/.*Time: /,"",t); f=(failed==""?"pass":failed); c[f]++; printf "%-5s %s  %s%s\n", f, substr(name,1,170), t, why; why=""; failed="" }
  END { printf "== pass %d, FAIL %d, SKIP %d\n", c["pass"], c["FAIL"], c["SKIP"] }'
