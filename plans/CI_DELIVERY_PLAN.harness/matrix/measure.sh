#!/usr/bin/env bash
# measure.sh <project> <label> <fail 0|1> -- <command...>  : one line saying which run-end writes reached the caller
# OUT is a new folder for each run of the matrix, so nothing left by an earlier one can be counted.
p=$1; label=$2; fail=$3; shift 4
o="$OUT/$p.$label.$fail"
( cd "$M/$p" && env TF_BUILD=True PROBE_FAIL=$fail PROBE_MARKER="$o.marker" "$@" > "$o.out" 2> "$o.err" < /dev/null; echo $? > "$o.code" )
seen=""; for s in out err; do for t in console-out console-err raw-out raw-err delivered; do grep -q "$t" "$o.$s" && seen="$seen $t>$s"; done; done
printf '%-4s %-22s fail=%s exit=%s hook-ran=%s reached:%s\n' "$p" "$label" "$fail" "$(cat "$o.code")" "$([ -f "$o.marker" ] && wc -l < "$o.marker" | tr -d ' ' || echo 0)" "${seen:- nothing}"
