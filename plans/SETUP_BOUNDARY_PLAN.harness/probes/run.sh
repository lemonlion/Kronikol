#!/bin/bash
# usage: bash run.sh <work dir> <results dir> <version> ...
# Every version at the same time, each in a copy of its own. A version builds once, then runs three times on that build:
# plain, with the reporter's workaround (PROBE_WORKAROUND=1), and with SeparateSetup off (PROBE_SEPARATE=0).
# KRONIKOL_FEED=<folder> adds a local feed, for a prototype's packages.
set -u
here=$(cd "$(dirname "$0")" && pwd); work=$1; out=$2; shift 2
mkdir -p "$work" "$out"
one() {
  version=$1; dir="$work/$version"; rm -rf "$dir"; mkdir -p "$dir"
  cp -r "$here"/service "$here"/reqnroll-xunit2 "$here"/Directory.* "$dir"/
  cd "$dir/reqnroll-xunit2" || exit
  dotnet build -p:KronikolVersion=$version -p:NuGetAudit=false ${KRONIKOL_FEED:+-p:RestoreAdditionalProjectSources=$KRONIKOL_FEED} -m:2 -p:UseSharedCompilation=false --nologo -v:q > ../build.log 2>&1 || { echo "$version: build failed"; grep -m3 "error" ../build.log; return; }
  taken=$(grep -o '"Kronikol[^"/]*/[0-9][^"]*"' obj/project.assets.json | sort -u | tr '\n' ' ')
  for run in plain workaround separate-off; do
    case $run in plain) set -- X=0;; workaround) set -- PROBE_WORKAROUND=1;; *) set -- PROBE_SEPARATE=0;; esac
    rm -rf bin/Debug/net10.0/Reports
    env "$@" KRONIKOL_HISTORY=off dotnet test --no-build --nologo > "../$run.log" 2>&1
    json=$(find bin -name TestRunReport.json | head -1)
    { echo "# $version, $run. restored: $taken"; grep -E "Passed!|Failed!" "../$run.log" | sed -E 's/, Duration.*//'
      [ -n "$json" ] && python -I "$here/read_partitions.py" --arrows "$json"; } > "$out/$version-$run.txt" 2>&1
    echo "$version $run: $(sed -n 3p "$out/$version-$run.txt")"
  done
}
for version in "$@"; do ( one "$version" ) & done
wait
