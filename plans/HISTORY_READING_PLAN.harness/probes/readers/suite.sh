#!/usr/bin/env bash
# suite.sh <tree> [name...]: the repository's own tests against a tree's Kronikol.dll and Kronikol.Tool.dll, in parts, three side by side
S=${S:?the folder that holds base, r1, proto and probe-src}; T=$1; shift; O=$S/out/suite-$T; mkdir -p $O
B=$S/full/tests/Kronikol.Tests/bin/Release/net10.0
[ -n "$NOSWAP" ] || for f in Kronikol Kronikol.Tool; do cp $S/$T/probe/bin/Release/net10.0/$f.dll $B/$f.dll; done
export S O B KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off; unset GITHUB_ACTIONS
one() { # name parts part regex not
  cd $B; if [ $1 = action ]; then
    c=$(./Kronikol.Tests.exe -list methods -class Kronikol.Tests.Templates.HistoryActionRecordTests 2>/dev/null | tr -d '\r' | grep "^Kronikol" | sort -u | awk -v p=$3 'NR%6==p%6 {printf "-method %s ", $0}')
    timeout 900 ./Kronikol.Tests.exe $c -maxThreads 2 -noLogo -noColor > $O/$1-$3.txt 2>&1; return; fi
  c=$(grep -E "$4" $S/out/all-classes.txt | grep -Ev "${5:-^\$}" | awk -v k=$2 -v p=$3 'NR%k==p%k {printf "-class %s ", $0}')
  [ -z "$c" ] && return; timeout 580 ./Kronikol.Tests.exe $c -maxThreads 4 -noLogo -noColor > $O/$1-$3.txt 2>&1; }
export -f one
{ for p in 1 2 3; do echo "history 3 $p ^Kronikol\\.Tests\\.History\\."; done
  for p in 1 2 3; do echo "merge 3 $p ^Kronikol\\.Tests\\.Reports\\.Merge\\."; done
  for p in $(seq 1 8); do echo "tool 8 $p ^Kronikol\\.Tests\\.Tool\\."; done
  for p in $(seq 1 12); do echo "reports 12 $p ^Kronikol\\.Tests\\.Reports\\. ^Kronikol\\.Tests\\.Reports\\.Merge\\."; done
  for p in $(seq 1 32); do echo "rest 32 $p ^Kronikol\\.Tests\\. ^Kronikol\\.Tests\\.((Reports|Tool|History)\\.|Templates\\.HistoryActionRecordTests)"; done
  # the history action's record facts drive git and the tool in dozens of processes each: dealt out by method
  for p in $(seq 1 6); do echo "action 6 $p"; done; } > $O/jobs.txt
[ $# -gt 0 ] && { grep -E "^($(IFS='|'; echo "$*")) " $O/jobs.txt > $O/j2; mv $O/j2 $O/jobs.txt; }
while read -r l; do printf '%s\0' "$l"; done < $O/jobs.txt | xargs -0 -P 3 -I{} bash -c 'set -f; one $1' _ {}
