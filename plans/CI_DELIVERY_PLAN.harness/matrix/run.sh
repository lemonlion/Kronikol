#!/usr/bin/env bash
# run.sh <work-folder> <label> [dotnet]   Runs the matrix make.sh built. One line per run says which of the run-end writes
# reached the caller, and on which stream: console-* went through Console, raw-* past it, "delivered" through the logger.
# ProbeLogger=true registers the logger as a package's targets would; without it the logger is not there.
set -u
work=$1; label=$2; dotnet=${3:-dotnet}; export M="$work" OUT="$work/out-$(date +%Y%m%d-%H%M%S)"; mkdir -p "$OUT"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1; X="$work/measure.sh"; T="$dotnet test -c Release --no-build"
vs() { for f in 0 1; do bash "$X" $1 "$label" $f -- $T; bash "$X" $1 "$label,v-normal" $f -- $T --verbosity normal; done; bash "$X" $1 "$label,capture-off" 1 -- env VSTEST_DISABLE_STANDARD_OUTPUT_CAPTURING=1 $T; bash "$X" $1 "$label,trx" 1 -- $T --logger trx --results-directory "$OUT/trx-$1"; }
mt() { for f in 0 1; do bash "$X" $1 "$label" $f -- $T; bash "$X" $1 "$label,dotnet-run" $f -- "$dotnet" run -c Release --no-build; done; bash "$X" $1 "$label,detailed" 0 -- $T --output Detailed; }
(vs x2) & (vs x3) & (vs nu) & (vs ms) & wait; (mt x3m) & (mt num) & (mt msm) & (mt tu) & wait
