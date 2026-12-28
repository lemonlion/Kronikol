# Sourced by the scripts of this harness: an origin over HTTP and one phase of the action run against it.
#
# world <fresh directory>    an origin with a private and a public repository per job, a stand-in tool, the machine's
#                            identity in MACHINE and the job's token in TOKEN. Served by this shell's own git.
# job <name> <repository>    a job of its own (home, temp, workspace, fragments) and its copy of the repository:
#                            private or public. Sets JOB, REMOTE and BARE.
# phase <read|record|gate> <scripts directory> <directory of the git to test, or -> [NAME=value...]
#                            the script run as its step runs it, with an environment built for it. Sets STATUS.
# said, seen, asked, did     what the phase said, whose credential the server saw, what the machine's helper was asked,
#                            and what came of it.
H=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
TOKEN=the-jobs-own-token
MACHINE=machine-user:machine-secret
native() { if command -v cygpath > /dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

world() {
  W=$1
  [ ! -e "$W" ] || { echo "$W is there already: name a fresh directory" >&2; exit 2; }
  mkdir -p "$W/root" "$W/jobs" "$W/bin"
  # The tool: enough of kronikol history for record.sh, whose git is what is measured.
  cat > "$W/bin/kronikol" <<'EOF'
#!/usr/bin/env bash
phase=$2 ledger=
while [ $# -gt 0 ]; do case $1 in --history) ledger=$2 ;; esac; shift; done
case $phase in
  init) printf '{"t":"header","historyFormatVersion":1}\n' > "$ledger"; printf 'history.jsonl merge=union\n' > "$(dirname "$ledger")/.gitattributes" ;;
  record) printf '{"t":"run","id":"gh:%s"}\n' "$KRONIKOL_HISTORY_RUN" >> "$ledger"; echo "1 run(s) recorded, 0 already there" ;;
esac
echo "$phase" >> "$KH_TOOL_LOG"
EOF
  chmod +x "$W/bin/kronikol"

  export GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null
  SEED="$W/seed"
  seed_commit() { git -C "$SEED" -c core.autocrlf=false add -A && git -C "$SEED" -c user.name=seed -c user.email=seed@example.com commit -q -m "$1"; }
  # Not init -b, which git has from 2.28: in an image whose own git is the old one, it makes the origin too.
  git init -q "$SEED" && git -C "$SEED" symbolic-ref HEAD refs/heads/kronikol-history
  printf '{"t":"header","historyFormatVersion":1}\n{"t":"run","id":"gh:1:1"}\n' > "$SEED/history.jsonl"
  printf '{"entries":[]}\n' > "$SEED/quarantine.json"
  seed_commit ledger
  git -C "$SEED" checkout -q --orphan main
  git -C "$SEED" rm -q -r --cached .
  rm -f "$SEED/history.jsonl" "$SEED/quarantine.json"
  echo '# app' > "$SEED/README.md"
  seed_commit code
  [ "$(git -C "$SEED" for-each-ref --format='%(refname:short)' | tr '\n' ' ')" = "kronikol-history main " ] || { echo "the origin was not made" >&2; exit 2; }

  GITHTTP_TOKEN=$TOKEN GITHTTP_MACHINE=$MACHINE "$(command -v python || command -v python3)" "$(native "$H/origin.py")" \
    "$(native "$W/root")" "$(native "$W/port")" "$(native "$W/log")" &
  SERVER_PID=$!
  trap 'kill $SERVER_PID 2> /dev/null' EXIT
  local n
  for n in $(seq 1800); do [ -s "$W/port" ] && break; sleep 0.1; done
  [ -s "$W/port" ] || { echo "the origin did not start" >&2; exit 2; }
  SERVER="http://127.0.0.1:$(cat "$W/port")"
}

job() {
  NAME=$1 REPO=$2
  JOB="$W/jobs/$NAME"
  BARE="$W/root/$NAME/$REPO.git"
  REMOTE="$SERVER/$NAME/$REPO.git"
  mkdir -p "$JOB/home" "$JOB/temp" "$JOB/workspace" "$JOB/fragments/Reports" "$W/root/$NAME"
  git clone -q --bare "$SEED" "$BARE"
  git -C "$BARE" config http.receivepack true
  git -C "$BARE" config uploadpack.allowFilter true
  git -C "$BARE" config uploadpack.allowAnySHA1InWant true
  echo '{}' > "$JOB/fragments/Reports/History.run.json"
  : > "$JOB/home/.gitconfig"
  : > "$JOB/tool"
}

# A credential helper holding the machine's identity, which writes down what it is asked. $1: a URL to scope it to.
machine_helper() {
  printf '[credential%s]\n\thelper = "!f() { echo $1 >> \\"%s\\"; test $1 = get && echo username=%s && echo password=%s; }; f"\n' \
    "${1:+ \"$1\"}" "$(native "$JOB/asked")" "${MACHINE%%:*}" "${MACHINE#*:}" >> "$JOB/home/.gitconfig"
}

phase() {
  PHASE=$1
  local scripts=$2 git_dir=$3
  shift 3
  STATUS=0
  case $git_dir in - | /*) ;; *) echo "phase: $git_dir is not absolute" >&2; exit 2 ;; esac
  (
    cd "$JOB/workspace" || exit
    env -i HOME="$JOB/home" SYSTEMROOT="${SYSTEMROOT:-}" TMP="$JOB/temp" TEMP="$JOB/temp" GIT_CONFIG_NOSYSTEM=1 GIT_HTTP_USER_AGENT=git/the-harness \
      PATH="$([ "$git_dir" = - ] || printf '%s:' "$git_dir")$PATH" KH_TOOL_LOG="$JOB/tool" \
      GITHUB_OUTPUT="$JOB/output" GITHUB_ENV="$JOB/env" GITHUB_STEP_SUMMARY="$JOB/summary" \
      KRONIKOL_HISTORY_FORGE=github KRONIKOL_HISTORY_TEMP="$JOB/temp" KRONIKOL_HISTORY_REMOTE="$REMOTE" \
      KRONIKOL_HISTORY_BRANCH=kronikol-history KRONIKOL_HISTORY_TOKEN=$TOKEN KRONIKOL_HISTORY_AUTH=basic \
      KRONIKOL_HISTORY_PATH="$JOB/fragments" KRONIKOL_HISTORY_RUN=2:1 KRONIKOL_HISTORY_SHA=0123456789abcdef KRONIKOL_HISTORY_ATTEMPTS=2 \
      KRONIKOL_HISTORY_TOOL_COMMAND="$W/bin/kronikol" "$@" \
      bash "$scripts/$PHASE.sh" > "$JOB/log" 2>&1
  ) || STATUS=$?
}

said() {
  local text
  text=$(grep -E '^::(warning|error|notice)::' "$JOB/log" | sed -e "s#$REMOTE#<remote>#g" -e "s#$SERVER#<server>#g" -e "s#$JOB#<job>#g" -e "s#$H#<harness>#g" -e 's/%0A/ /g' | tr '\n' ' ')
  printf '%s' "${text:-(nothing)}"
}
seen() {
  local text
  text=$(grep -F "/$NAME/" "$W/log" 2> /dev/null | awk '{ n[$4]++ } END { for (w in n) printf "%s%s x%d", (c++ ? ", " : ""), w, n[w] }')
  printf '%s' "${text:-no request}"
}
asked() {
  local text
  text=$(sort "$JOB/asked" 2> /dev/null | uniq -c | awk '{ printf "%s%s x%d", (c++ ? ", " : ""), $2, $1 }')
  printf '%s' "${text:-not asked}"
}
did() {
  if [ "$PHASE" = read ]; then
    printf 'found %s' "$(grep -A1 '^found<<' "$JOB/output" 2> /dev/null | tail -n 1)"
  else
    printf '%s recorded' "$(git -C "$BARE" show kronikol-history:history.jsonl | grep -c '"gh:2:1"')"
  fi
}
