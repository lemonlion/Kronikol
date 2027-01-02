#!/usr/bin/env bash
# Builds the facts and runs them, never an older build: run.sh <file for the output> <its first line> [more arguments for the runner]
set -u
cd "$(dirname "$0")"
out="$1"; title="$2"; shift 2
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off
log="$(mktemp)"
if ! dotnet build facts.csproj -c Debug -v q -clp:ErrorsOnly -m:3 ${BUILD_ARGS:-} > "$log" 2>&1; then
  { echo "BUILD FAILED"; grep -E "error" "$log" | sort -u | head -20; } | tee "$out"; exit 1
fi
./bin/Debug/net10.0/Kronikol.Tests.exe -noColor "$@" > "$log" 2>&1
# The runs the facts write print lines of their own, with this machine's paths in them: what is kept is each failure and the summary.
{ echo "$title"; echo; awk '/\[FAIL\]/{on=1} /TEST EXECUTION SUMMARY/{on=1} /^(Report diagnostics|Warning|Kronikol:|  (agents|no tool|history):)/{next} on' "$log" \
  | grep -vE "^\s+at |Stack Trace|^\s*$" | sed -E 's#[A-Za-z]:[\\/]Users[\\/][^\\/]+#<home>#g' | cut -c1-420; } > "$out"
tail -2 "$out"
