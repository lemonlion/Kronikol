#!/bin/bash
# show.sh <out-prefix>: each fact's outcome, with what it measured where it failed
S="${KRONIKOL_235:?the folder the probes were copied to}"
for f in "$S/out/$1"/*.txt; do echo "== $(basename "$f" .txt)"; awk '
  /\[STARTING\]/ { name=$0; sub(/ \[STARTING\].*/,"",name); sub(/.*Kronikol\.Tests\.EndToEnd\./,"",name); failed=""; next }
  /\[FAIL\]/ { failed="FAIL"; next }
  /\[SKIP\]/ { failed="SKIP"; next }
  /Actual:|Expected:|premise|Timeout|Exception/ { if (failed=="FAIL" && length(why)<160) { line=$0; gsub(/^ +/,"",line); why=why " " line } }
  /\[FINISHED\]/ { t=$0; sub(/.*Time: /,"",t); printf "  %-5s %s  %s%s\n", (failed==""?"pass":failed), substr(name,1,150), t, why; why=""; failed="" }
  /Total:/ { print "  " $0 }' "$f"; done
