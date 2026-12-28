#!/usr/bin/env bash
# What stops the action's git other than its version, and what an old one does with a machine's settings.
# Usage: edges.sh <scripts directory> <fresh work directory> <gits> [case...]
#   <gits> holds <version>/bin/git, for the two cases that need an old one (2.30.2). Every other case uses PATH's git, or
#   the one GIT_VERSION names there.
set -uo pipefail
. "$(dirname "$0")/common.sh"
scripts=$(cd "$1" && pwd) work=$2 gits=$(cd "$3" && pwd)
shift 3
git_dir=-
[ -z "${GIT_VERSION:-}" ] || git_dir="$gits/$GIT_VERSION/bin"
[ $# -gt 0 ] || set -- no-git broken-config broken-environment askpass scoped-helper wrong-token narrower-header url-credentials netrc other-server renamed by-place empty-token curl-trace old-checkout broken-checkout old-hooks gate-after
world "$work"

line() { printf '%s\n    exit %s, %s; server saw %s; helper %s%s\n    %s\n' "$1" "$STATUS" "$(did)" "$(seen)" "$(asked)" "${2:-}" "$(said)"; }

for case in "$@"; do
  case $case in
    no-git)
      # Every program of this machine but git.
      mkdir -p "$W/no-git"
      find /usr/bin /bin -mindepth 1 -maxdepth 1 ! -name git ! -name 'git-*' -print0 2> /dev/null | xargs -0 ln -sf -t "$W/no-git"
      for p in read record; do
        job "$case-$p" private
        phase $p "$scripts" "$git_dir" PATH="$W/no-git"
        line "$p on a machine with no git"
      done
      ;;
    broken-config)
      for p in read record; do
        job "$case-$p" private
        echo 'this is not a git configuration' > "$JOB/home/.gitconfig"
        phase $p "$scripts" "$git_dir"
        line "$p on a machine whose own git configuration does not parse"
      done
      ;;
    broken-environment)
      for p in read record; do
        job "$case-$p" private
        phase $p "$scripts" "$git_dir" GIT_CONFIG_COUNT=1
        line "$p in a job that sets GIT_CONFIG_COUNT=1 and no key"
      done
      ;;
    askpass)
      # An askpass program is asked before GIT_TERMINAL_PROMPT=0 is looked at. This one answers with nothing useful,
      # at once; a real one opens a window and waits.
      for how in core.askPass GIT_ASKPASS SSH_ASKPASS core.askPass-and-no-token; do
        for p in read record; do
          job "$case-$how-$p" private
          token=a-wrong-token said_token="a wrong token"
          [ "$how" != core.askPass-and-no-token ] || token='' said_token="no token"
          printf '#!/bin/sh\necho "askpass" >> "%s"\necho nobody\n' "$JOB/asked" > "$JOB/home/askpass"
          chmod +x "$JOB/home/askpass"
          extra=
          if [ "${how%-and*}" = core.askPass ]; then printf '[core]\n\taskPass = %s\n' "$(native "$JOB/home/askpass")" > "$JOB/home/.gitconfig"; else extra="$how=$JOB/home/askpass"; fi
          phase $p "$scripts" "$git_dir" KRONIKOL_HISTORY_TOKEN=$token ${extra:+"$extra"}
          line "$p with $said_token on a machine with ${how%-and*}"
        done
      done
      ;;
    scoped-helper)
      # As `gh auth setup-git` writes it: a helper for one server.
      for p in read record; do
        job "$case-$p" private
        machine_helper "$SERVER"
        phase $p "$scripts" "$git_dir" KRONIKOL_HISTORY_TOKEN=a-wrong-token
        line "$p with a wrong token on a machine with a helper for this server alone"
      done
      ;;
    wrong-token)
      for p in read record; do
        job "$case-$p" private
        phase $p "$scripts" "$git_dir" KRONIKOL_HISTORY_TOKEN=a-wrong-token
        line "$p with a wrong token, on a git that sends it"
      done
      ;;
    narrower-header)
      # The scripts empty and set the header for the server; git prefers the one for the longer URL.
      for p in read record; do
        job "$case-$p" private
        git config --file "$JOB/home/.gitconfig" "http.$SERVER/$NAME/.extraheader" "AUTHORIZATION: basic $(printf %s "$MACHINE" | base64)"
        phase $p "$scripts" "$git_dir"
        line "$p on a machine with a header of its own for a narrower URL"
      done
      ;;
    url-credentials)
      # As CI jobs do for private modules: git config --global url."https://TOKEN@host/".insteadOf "https://host/".
      for p in read record; do
        job "$case-$p" private
        git config --file "$JOB/home/.gitconfig" "url.http://$MACHINE@${SERVER#http://}/.insteadOf" "$SERVER/"
        phase $p "$scripts" "$git_dir"
        line "$p on a machine that rewrites the server's URLs to ones holding a credential"
      done
      ;;
    netrc)
      # curl reads it, and answers with it before git asks any helper.
      for p in read record; do
        job "$case-$p" private
        for f in .netrc _netrc; do printf 'machine 127.0.0.1 login %s password %s\n' "${MACHINE%%:*}" "${MACHINE#*:}" > "$JOB/home/$f"; done
        phase $p "$scripts" "$git_dir"
        line "$p on a machine whose .netrc has a credential for the server"
      done
      ;;
    other-server)
      # A mirror, say. The same origin under another name, which no header or helper is meant for.
      for p in read record; do
        job "$case-$p" private
        git config --file "$JOB/home/.gitconfig" "url.${SERVER/127.0.0.1/localhost}/.insteadOf" "$SERVER/"
        phase $p "$scripts" "$git_dir"
        line "$p on a machine that rewrites the server's URLs to another server's"
      done
      ;;
    renamed)
      for p in read record; do
        job "$case-$p" private
        REMOTE="$SERVER/moved/$NAME/$REPO.git"
        phase $p "$scripts" "$git_dir"
        line "$p on a repository the server redirects to its new name"
      done
      ;;
    by-place)
      # A machine that sets its proxy by where a repository is, for the runner's folder. A rewrite stands in for the
      # proxy: without it the server has no such repository.
      for from in checkout none; do
        for p in read record; do
          job "$case-$from-$p" private
          at="a job with no checkout"
          if [ "$from" = checkout ]; then at="a checkout there"; git init -q "$JOB/workspace"; fi
          git config --file "$JOB/by-place.gitconfig" "url.$SERVER/$NAME/.insteadOf" "$SERVER/by-place/"
          git config --file "$JOB/home/.gitconfig" "includeIf.gitdir:$(native "$JOB")/.path" "$(native "$JOB/by-place.gitconfig")"
          REMOTE="$SERVER/by-place/$REPO.git"
          phase $p "$scripts" "$git_dir"
          line "$p on a machine that configures git for the runner's folder alone, from $at"
        done
      done
      ;;
    empty-token)
      # As a secret that is not set gives it, on a machine with a credential for the server where curl finds one.
      for p in read record; do
        job "$case-$p" private
        for f in .netrc _netrc; do printf 'machine 127.0.0.1 login %s password %s\n' "${MACHINE%%:*}" "${MACHINE#*:}" > "$JOB/home/$f"; done
        phase $p "$scripts" "$git_dir" KRONIKOL_HISTORY_TOKEN=
        line "$p with an empty token on a machine whose .netrc has a credential for the server"
      done
      ;;
    curl-trace)
      # What a job that debugs its git leaves behind.
      for p in read record; do
        job "$case-$p" private
        phase $p "$scripts" "$git_dir" GIT_TRACE_CURL=1
        line "$p in a job that sets GIT_TRACE_CURL=1" \
          "; files of the job's temporary directory with the header in: $(grep -rl "$(printf 'x-access-token:%s' "$TOKEN" | base64)" "$JOB/temp" 2> /dev/null | wc -l | tr -d ' ')"
      done
      ;;
    old-checkout)
      # The workspace is a checkout holding the job's token, as actions/checkout v5 and earlier leave it.
      for p in read record; do
        job "$case-$p" private
        git init -q "$JOB/workspace"
        git -C "$JOB/workspace" config "http.$SERVER/.extraheader" "AUTHORIZATION: basic $(printf 'x-access-token:%s' "$TOKEN" | base64)"
        phase $p "$scripts" "$gits/2.30.2/bin"
        line "$p on 2.30.2, run from a checkout that persisted the job's token"
      done
      ;;
    broken-checkout)
      job "$case-record" private
      git init -q "$JOB/workspace"
      echo 'this is not a git configuration' >> "$JOB/workspace/.git/config"
      phase record "$scripts" "$git_dir"
      line "record from a checkout whose own configuration does not parse"
      ;;
    old-hooks)
      # What README.md's "What git is told" says never happens, on a machine that has all of it.
      job "$case-record" private
      machine_helper
      mkdir -p "$JOB/hooks"
      for hook in pre-commit prepare-commit-msg commit-msg post-commit reference-transaction pre-push; do
        printf '#!/bin/sh\necho %s >> "%s"\n' "$hook" "$JOB/hooks-ran" > "$JOB/hooks/$hook"
        chmod +x "$JOB/hooks/$hook"
      done
      git config --file "$JOB/home/.gitconfig" core.hooksPath "$JOB/hooks"
      git config --file "$JOB/home/.gitconfig" core.autocrlf true
      phase record "$scripts" "$gits/2.30.2/bin"
      line "record on 2.30.2, on a machine with a helper, hooks and core.autocrlf" \
        "; hooks that ran: $(sort -u "$JOB/hooks-ran" 2> /dev/null | tr '\n' ' '); CRs in the ledger the tool wrote to: $(tr -cd '\r' < "$JOB/temp/kronikol-history-record/history.jsonl" 2> /dev/null | wc -c), in the one pushed: $(git -C "$BARE" show kronikol-history:history.jsonl | tr -cd '\r' | wc -c)"
      ;;
    gate-after)
      # The gate after a read that could not read a ledger that is there.
      job "$case-gate" private
      phase gate "$scripts" "$git_dir" KRONIKOL_HISTORY_REPORTS=Reports KRONIKOL_HISTORY_TEST_OUTCOME=success
      printf 'gate after a read that failed, the ledger being there\n    exit %s, %s\n    %s\n' "$STATUS" "$(tail -n 2 "$JOB/output" | head -n 1)" "$(said)"
      ;;
    *) echo "no case $case" >&2; exit 2 ;;
  esac
done
