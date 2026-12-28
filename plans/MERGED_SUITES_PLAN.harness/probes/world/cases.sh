#!/usr/bin/env bash
# cases.sh <tree> [case...]: each case in a process of its own, six at a time; results in results/<tree>/<case>.txt
S=$(cd "$(dirname "$0")" && pwd); t=$1; shift; exe="$S/trees/$t/probe/bin/Release/net10.0/Kronikol.Tests.exe"; mkdir -p "$S/results/$t"
[ $# -gt 0 ] || set -- names standing quarantine remerge one-more null-suites one-null outline fields shards import
printf '%s\n' "$@" | xargs -P 4 -I{} bash -c '"$0" "$1" > "$2/$1.txt" 2>&1' "$exe" {} "$S/results/$t"
for c in "$@"; do cat "$S/results/$t/$c.txt"; done
