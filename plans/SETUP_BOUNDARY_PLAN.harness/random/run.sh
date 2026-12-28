#!/bin/bash
# usage: bash run.sh <work dir> <results dir> <published version> <new Kronikol.dll> [seed ...]
# Builds the random worlds on the published package, runs them on it and on a copy that has the new Kronikol.dll in its place, and compares the two.
# The work dir must not be under Temp, where something deletes the packages' old-dated files.
set -u
here=$(cd "$(dirname "$0")" && pwd); work=$1; out=$2; version=$3; dll=$4; shift 4; seeds=${*:-196}
mkdir -p "$work" "$out"; src="$work/random-src"; rm -rf "$src" "$work/random-old" "$work/random-new"
mkdir -p "$src"; cp "$here"/../probes/Directory.* "$here"/*.csproj "$here"/*.cs "$src"/
( cd "$src" && dotnet build -p:KronikolVersion="$version" -p:NuGetAudit=false -p:UseSharedCompilation=false -nodeReuse:false -o "$work/random-old" -v:q -clp:ErrorsOnly ) || exit 1
cp -r "$work/random-old" "$work/random-new"; cp "$dll" "$work/random-new/Kronikol.dll"
one() { ( cd "$work/random-$1" && KRONIKOL_HISTORY=off dotnet Kronikol.Tests.dll "$2" "$3" "$4" ) > "$work/$2-$1-$4.jsonl" 2> "$work/$2-$1-$4.err"; }
: > "$out/random.txt"
for seed in $seeds; do
  for side in old new; do for lane in "adapter 3000" "fetcher 3000" "drawing 2000" "ingest 2500"; do set -- $lane; one $side $1 $2 "$seed" & done; done; wait
  { echo "# $version, and the same with another Kronikol.dll in its place, seed $seed"
    for lane in adapter fetcher drawing ingest; do python -I "$here/compare.py" $lane "$work/$lane-old-$seed.jsonl" "$work/$lane-new-$seed.jsonl"; done; echo; } | tee -a "$out/random.txt"
done
