#!/usr/bin/env bash
# more.sh: the second batch of cases on both trees, three at a time
S=$(cd "$(dirname "$0")" && pwd); W=$(cygpath -m "$S")
export OLD_MERGE="$W/old-merge"; mkdir -p "$OLD_MERGE"
exe() { echo "$S/trees/$1/probe/bin/Release/net10.0/Kronikol.Tests.exe"; }
"$(exe base)" write-old-merge > "$S/results/base/write-old-merge.txt" 2>&1
one() { t=$1; c=$2; KEEP="$W/nine-$t" "$(exe $t)" "$c" > "$S/results/$t/$c.txt" 2>&1; }
export -f one exe; export S W
for c in parties nine off-ci after-record behaviour old-merge; do for t in base proto; do echo "$t $c"; done; done | xargs -P 3 -L 1 bash -c 'one $0 $1'
echo finished
