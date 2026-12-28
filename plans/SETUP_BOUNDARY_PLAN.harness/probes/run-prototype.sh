#!/bin/bash
# usage: bash run-prototype.sh <work dir> <results dir> <version already built by run.sh> <Kronikol.dll of the prototype> <label>
# The prototype changes Kronikol.dll alone and no public member, so it goes in place of the published one in that build. The two
# modes and the fetcher probe run at the same time, each in a copy of its own.
set -u
here=$(cd "$(dirname "$0")" && pwd); work=$1; out=$2; base=$3; dll=$4; label=$5
one() {
  dir="$work/$label-$1"; rm -rf "$dir"; mkdir -p "$dir"; cp -r "$work/$base/reqnroll-xunit2/bin/Debug/net10.0/." "$dir"/
  cp "$dll" "$dir/Kronikol.dll"; rm -rf "$dir/Reports"; cd "$dir" || exit
  env "$2" KRONIKOL_HISTORY=off dotnet vstest Probe.Reqnroll.dll > run.log 2>&1
  { echo "# $label ($base with the prototype's Kronikol.dll), $1"; grep -E "Total tests|Passed:|Failed:" run.log | tr -s ' ' | tr '\n' ' '; echo
    python -I "$here/read_partitions.py" --arrows "$(find . -name TestRunReport.json | head -1)"; } > "$out/$label-$1.txt" 2>&1
  echo "$label $1: $(sed -n 3p "$out/$label-$1.txt")"
}
one plain X=0 & one workaround PROBE_WORKAROUND=1 &
( dir="$work/$label-fetcher"; rm -rf "$dir"; cp -r "$work/fetcher-$base/fetcher/bin/Debug/net10.0" "$dir"; cp "$dll" "$dir/Kronikol.dll"; cd "$dir" && dotnet Probe.Fetcher.dll > "$out/fetcher-$label.txt" 2>&1 ) &
wait; cat "$out/fetcher-$label.txt"
