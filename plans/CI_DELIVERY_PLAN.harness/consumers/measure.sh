#!/usr/bin/env bash
# measure.sh <project> <label> <fail 0|1> <ado|gh> -- <command...> : what a run of the released Kronikol gets to the caller
p=$1; label=$2; fail=$3; ci=$4; shift 5
o="$OUT/$p.$label.$fail.$ci"; mkdir -p "$o.tmp"; w=$(cygpath -w "$o.tmp" 2>/dev/null || echo "$o.tmp"); root=$(cygpath -w "$K" 2>/dev/null || echo "$K")
if [ "$ci" = ado ]; then vars=(TF_BUILD=True BUILD_BUILDID=5000 AGENT_TEMPDIRECTORY="$root\\agenttemp" BUILD_BUILDNUMBER=20261227.1 BUILD_SOURCEBRANCH=refs/heads/main BUILD_SOURCESDIRECTORY="$root" SYSTEM_TEAMPROJECT=Shop SYSTEM_TEAMFOUNDATIONSERVERURI=https://dev.azure.com/acme/)
else : > "$o.summary"; : > "$o.output"; vars=(GITHUB_ACTIONS=true GITHUB_RUN_ID=77 GITHUB_RUN_ATTEMPT=1 GITHUB_REPOSITORY=acme/shop GITHUB_SERVER_URL=https://github.com GITHUB_WORKSPACE="$root" GITHUB_STEP_SUMMARY="$o.summary" GITHUB_OUTPUT="$o.output"); fi
( cd "$K/$p" && env -u GITHUB_ACTIONS TMP="$w" TEMP="$w" PROBE_FAIL=$fail PROBE_SUMMARY=${SUMMARY:-1} PROBE_UPLOAD=${UPLOAD:-1} "${vars[@]}" "$@" > "$o.out" 2> "$o.err" < /dev/null; echo $? > "$o.code" )
c() { cat "$o.out" "$o.err" | grep -c -- "$1"; }
printf '%-5s %-14s %-4s fail=%s exit=%s | summary cmd %s, upload cmds %s, notice %s, pointer %s | summary files written %s\n' "$p" "$label" "$ci" "$fail" "$(cat "$o.code")" "$(c '##vso\[task\.\(uploadsummary\|addattachment\)')" "$(c '##vso\[artifact.upload')" "$(c '::notice ')" "$(c 'Kronikol: reports written')" "$(ls "$o.tmp" 2>/dev/null | grep -c 'ci-summary')"
