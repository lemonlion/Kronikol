#!/usr/bin/env bash
# Runs the compiled probe against each Kronikol.dll given as <label>=<path>, four at a time, one output folder each.
# usage: run-versions.sh <compiled probe folder> <work folder> <results folder> <label>=<dll> ...
set -u
probe=$1; work=$2; results=$3; shift 3
mkdir -p "$work" "$results"
one() {
  label=${1%%=*}; dll=${1#*=}
  rm -rf "${work:?}/$label"; mkdir -p "$work/$label/out"
  cp -r "$probe" "$work/$label/bin" && cp "$dll" "$work/$label/bin/Kronikol.dll"
  dotnet "$work/$label/bin/probe.dll" "$(cygpath -m "$work/$label/out")" ${MODE:-table} > "$results/probe-$label.txt" 2>&1
  echo "$label exit $?"
}
n=0
for pair in "$@"; do
  one "$pair" &
  n=$((n + 1)); [ $((n % 4)) -eq 0 ] && wait
done
wait
