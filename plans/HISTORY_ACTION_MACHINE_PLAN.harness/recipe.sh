#!/usr/bin/env bash
# The wiki's manual recipe (Cross-Run-History.md, "Without the action"), its two run: blocks as they stand, on the gits
# and the machines matrix.sh and edges.sh put the action on.
# Usage: recipe.sh <read block> <record block> <work directory> <gits> [version...]
#   The blocks come from HISTORY_ACTION_PLAN.harness (extract_recipe.py says whether the page still agrees with them).
set -uo pipefail
. "$(dirname "$0")/common.sh"
declare -A block=([read]=$(cd "$(dirname "$1")" && pwd)/$(basename "$1") [record]=$(cd "$(dirname "$2")" && pwd)/$(basename "$2"))
gits=$(cd "$4" && pwd)
world "$3"
shift 4
[ $# -gt 0 ] || set -- 2.30.2 2.31.0 2.56.1

# The step as a runner runs it: shell: bash, and what the page's env: sets.
step() {
  PHASE=$1
  local version=$2
  shift 2
  STATUS=0
  (
    cd "$JOB/workspace" || exit
    env -i HOME="$JOB/home" GIT_CONFIG_NOSYSTEM=1 GIT_HTTP_USER_AGENT=git/the-harness PATH="$gits/$version/bin:$W/bin:$PATH" KH_TOOL_LOG="$JOB/tool" KRONIKOL_HISTORY_RUN=2:1 \
      TOKEN="$TOKEN" SERVER="$SERVER" REMOTE="$REMOTE" FRAGMENTS="$JOB/fragments" RUNNER_TEMP="$JOB/temp" \
      GITHUB_ENV="$JOB/env" GITHUB_RUN_ID=2 GITHUB_RUN_ATTEMPT=1 GITHUB_SHA=0123456789abcdef "$@" \
      bash --noprofile --norc -eo pipefail "${block[$PHASE]}" > "$JOB/log" 2>&1
  ) || STATUS=$?
  local did
  if [ "$PHASE" = read ]; then
    if grep -q KRONIKOL_HISTORY "$JOB/env" 2> /dev/null; then did="ledger named"; else did="no ledger"; fi
  else
    did="$(git -C "$BARE" show kronikol-history:history.jsonl | grep -c '"gh:2:1"') recorded"
  fi
  printf '    %s: exit %s, %s; server saw %s; machine asked: %s\n        %s\n' "$PHASE" "$STATUS" "$did" "$(seen)" "$(asked)" \
    "$(grep -v '^::add-mask' "$JOB/log" | sed -e "s#$REMOTE#<remote>#g" -e "s#$SERVER#<server>#g" | tr '\n' ' ' | cut -c1-300)"
}

for version in "$@"; do
  for machine in plain helper narrower-header rewrite askpass trace; do
    echo "$version, $machine"
    for p in read record; do
      job "$version-$machine-$p" private
      extra=
      case $machine in
        helper) machine_helper ;;
        narrower-header) git config --file "$JOB/home/.gitconfig" "http.$SERVER/$NAME/.extraheader" "AUTHORIZATION: basic $(printf %s "$MACHINE" | base64)" ;;
        rewrite)
          # A URL rewritten to another on this server, and a .netrc, which answers wherever no header is sent.
          REMOTE="$SERVER/renamed/$NAME/$REPO.git"
          git config --file "$JOB/home/.gitconfig" "url.$SERVER/.insteadOf" "$SERVER/renamed/"
          printf 'machine 127.0.0.1 login %s password %s\n' "${MACHINE%%:*}" "${MACHINE#*:}" > "$JOB/home/.netrc"
          ;;
        askpass)
          printf '#!/bin/sh\necho askpass >> "%s"\necho nobody\n' "$JOB/asked" > "$JOB/home/askpass"
          chmod +x "$JOB/home/askpass"
          printf '[core]\n\taskPass = %s\n' "$JOB/home/askpass" > "$JOB/home/.gitconfig"
          extra=TOKEN=a-wrong-token
          ;;
        trace) extra=GIT_TRACE_CURL=$JOB/temp/trace ;; # what a job that debugs its git asks for
      esac
      step $p "$version" ${extra:+"$extra"}
      [ "$machine" != trace ] || echo "        lines of the trace with the job's token in: $(cat "$JOB/temp/trace" 2> /dev/null | grep -c "$(printf 'x-access-token:%s' "$TOKEN" | base64)")"
    done
  done
done
echo "requests with more than one Authorization header: $(grep -c 'auth-headers=[2-9]' "$W/log")"
