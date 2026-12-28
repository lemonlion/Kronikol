#!/bin/bash
# runfacts.sh <out-prefix> <build> <group> <Class.Method>...   one process, one browser at a time
S="${KRONIKOL_235:?the folder the probes were copied to}"
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off
p=$1 b=$2 g=$3; shift 3
args=(); for m in "$@"; do args+=(-method "Kronikol.Tests.EndToEnd.$m"); done
mkdir -p "$S/out/$p"; cd "$S/bins/$b" && ./Kronikol.Tests.EndToEnd.exe -noLogo -noColor -reporter verbose -parallel none "${args[@]}" > "$S/out/$p/$b-$g.txt" 2>&1
