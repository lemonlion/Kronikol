#!/usr/bin/env bash
# run.sh <mode: default|assembly> <run number> <break: 0|1> <svc>   one project of one CI run, from a copy of its test output; reports in out/<mode>/<n>/<svc>
mode=$1; n=$2; brk=$3; svc=$4; here=$(cd "$(dirname "$0")" && pwd); work="$here/work/$mode-$n-$svc"
export GITHUB_ACTIONS=true GITHUB_RUN_ID=$((9000+n)) GITHUB_RUN_ATTEMPT=1 GITHUB_RUN_NUMBER=$n GITHUB_REF_NAME=main GITHUB_SHA=abc$n GITHUB_REPOSITORY=x/y GITHUB_SERVER_URL=https://github.example
export PROBE_SUITE_NAME=$mode PROBE_BREAK=$brk; unset GITHUB_STEP_SUMMARY GITHUB_OUTPUT
rm -rf "$work" "$here/out/$mode/$n/$svc"; mkdir -p "$here/work" "$here/out/$mode/$n/$svc"; cp -r "$here/$svc.Api.Tests/bin/Debug/net10.0" "$work"; rm -rf "$work/Reports"
dotnet vstest "$work/$svc.Api.Tests.dll" > "$here/out/$mode-$n-$svc.log" 2>&1
cp -r "$work/Reports/." "$here/out/$mode/$n/$svc/"; rm -rf "$work"
