#!/bin/bash
# Every probe, every flavour, a few at a time: $1 names the results. ONLY picks flavours, and leaves the results of the
# others as they are; REUSE=1 keeps the test runs of the last time, for a change to the tool alone.
#   K=... R=... SW=... [REUSE=1] [ONLY=pattern] all.sh <label> [parallel]
here=$(cd "$(dirname "$0")" && pwd); label=$1; at_once=${2:-6}
out=$SW/out-$label; mkdir -p "$out"
export K R SW="$SW/w-$label" here out; mkdir -p "$SW"
one() { # script, arguments...
  local name=${1%.sh}; local script=$1; shift
  "$here/$script" "$@" > "$out/$name-$(echo "$*" | tr ' ' -).txt" 2>&1
}
export -f one
{
  for f in gh ado gitlab local gh-custom; do echo "every-verdict.sh $f"; done
  for f in gh gitlab local local-auto; do echo "shards.sh $f"; done
  for f in "broken-first fail" "steady-first fail" "all fail" "broken-first pass" "steady-first pass"; do echo "rerun-failed-jobs.sh $f"; done
} | grep -E "${ONLY:-.}" | xargs -P "$at_once" -I{} bash -c 'one {}'
echo "$label: $(cat "$out"/*.txt | grep -c '^#####') flavours in $out; runs that failed: $(cat "$out"/*.txt | grep -c 'FAILED$')"
