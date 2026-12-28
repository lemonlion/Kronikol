#!/usr/bin/env bash
# Every mutation against the test classes the change touches, and against the comparison of unchanged/ on its first two seeds.
# usage: run.sh <Kronikol.Tests' output folder> <compiled unchanged> <its work folder after unchanged.sh> <work folder> <mutated Kronikol.dll> [mutation ...]
# "none" is the control: the same build with no mutation on, which must pass both. AT_ONCE says how many run side by side (4).
set -u
here=$(cd "$(dirname "$0")" && pwd); tests=$1; unchanged=$2; compared=$3; work=$4; dll=$5; shift 5
[ $# -eq 0 ] && set -- none $(seq -f 'M%g' 1 26)
mkdir -p "$work"; for seed in 1 2; do head -${CAPTURES:-600} "$compared/before-$seed.jsonl"; done > "$work/before.jsonl"
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off
one() {
  export KR_MUT=$1
  rm -rf "${work:?}/t-$1" "$work/c-$1"; cp -r "$tests" "$work/t-$1"; cp -r "$unchanged" "$work/c-$1"; cp "$dll" "$work/t-$1/Kronikol.dll"; cp "$dll" "$work/c-$1/Kronikol.dll"
  "$work/t-$1/Kronikol.Tests.exe" -class Kronikol.Tests.Ingestion.AttributionCountsTests -class Kronikol.Tests.Ingestion.IngestAttributionTests \
    -class Kronikol.Tests.Ingestion.IngestAttemptTests -class Kronikol.Tests.Ingestion.MergeBeforeDropTests -maxThreads 2 -noColor > "$work/$1-facts.log" 2>&1
  for seed in 1 2; do
    dotnet "$work/c-$1/unchanged.dll" "$(cygpath -m "$work")/$1-$seed.jsonl" $seed ${CAPTURES:-600} > "$work/$1-$seed.log" 2>&1
  done
  cat "$work/$1"-[12].jsonl > "$work/$1.jsonl"
  python "$here/../unchanged/compare.py" "$(cygpath -m "$work")/before.jsonl" "$(cygpath -m "$work")/$1.jsonl" > "$work/$1-compared.txt" 2>&1
  rm -rf "${work:?}/t-$1" "$work/c-$1" "$work/$1"-[12].jsonl "$work/$1.jsonl"
  total=$(grep -oE 'Total: [0-9]+, Errors: [0-9]+, Failed: [0-9]+' "$work/$1-facts.log" || echo "NO TOTAL: it did not run")
  odd=$(grep -E 'UNEXPLAINED|disagree' "$work/$1-compared.txt" | awk '{print $1}' | paste -sd+ | sed 's/+/ unexplained, /; s/$/ disagree/')
  red=$(grep -E '\[FAIL\]' "$work/$1-facts.log" | sed 's/^ *Kronikol.Tests.Ingestion.//; s/ \[FAIL\]//; s/(.*//' | sort -u)
  echo "$1: tests $total; comparison ${odd:-DID NOT RUN}; $(echo "$red" | grep -c .) facts red, such as $(echo "$red" | head -1)"
}
n=0
for m in "$@"; do one "$m" & n=$((n + 1)); [ $((n % ${AT_ONCE:-4})) -eq 0 ] && wait; done
wait
