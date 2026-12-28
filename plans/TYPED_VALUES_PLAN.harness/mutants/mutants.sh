#!/bin/bash
# Runs every mutant of a built engine against the facts, J (5) at a time; a run ends at its first failure, as one is all a break needs. usage: mutants.sh <folder of the built facts with the mutated engine> <count> <class>...   (a class outside Tool with its folder: Ingestion.TornLineToleranceTests)
D=$1; N=$2; shift 2; export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off; args=(); for c in "$@"; do case $c in *.*) args+=(-class "Kronikol.Tests.$c");; *) args+=(-class "Kronikol.Tests.Tool.$c");; esac; done
cd "$D" && mkdir -p out
run() { MUTANT=$1 ./Kronikol.Tests.exe "${args[@]}" -maxThreads 2 -stopOnFail > out/$1.txt 2>&1; echo "$1 $(grep -c '\[FAIL\]' out/$1.txt) $(grep -oE 'Total: [0-9]+' out/$1.txt | tail -1)"; }
export -f run
for n in $(seq 0 $N); do while [ "$(jobs -rp | wc -l)" -ge ${J:-5} ]; do wait -n; done; run $n > out/$n.sum & done; wait
for n in $(seq 0 $N); do cat out/$n.sum; done | awk '$1 == 0 {print "no break on:", $2, "failed of", $4} $1 != 0 && $2 > 0 {k++} $1 != 0 && $2 == 0 {print "SURVIVED", $1} END {print k, "caught"}'
