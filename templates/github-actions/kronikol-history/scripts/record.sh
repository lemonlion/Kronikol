#!/usr/bin/env bash
# The record phase (plans/HISTORY_ACTION_PLAN.md section 4.5). In a job after every test job: this run's
# History.run.json fragments folded into the ledger on the data branch with kronikol history record, and pushed.
#
# Each attempt starts a repository of its own in the job's temporary directory from the branch's tip on the remote;
# the job's checkout is never used, so its version, its persisted credentials and its absence change nothing. Only
# git ls-remote's exit 2 ("no such branch") ever starts the branch, as an orphan with the ledger's header, its
# merge=union attribute and a README; a remote that cannot be read is an error, never an empty ledger. The run's
# lines are appended, committed and pushed, never forced. When the push is refused:
#   - the branch moved: another run's push landed first. Nothing is rebased: the fold is recorded again on the branch
#     as it now is, which kronikol history record makes safe (a run already in the ledger is a duplicate) and which
#     works out what record derives from the ledger against the ledger the line lands in;
#   - the branch did not move, checked after a pause so that a competing push has landed: a ruleset, a hook or a token
#     that cannot write refused it, and that does not go away in a second, so the phase fails at once, naming it.
# With N folds finishing together none loses more than N - 1 times, so eight attempts cover eight at once.
#
# The host takes no file over a size (GitHub: 100 MiB), and refuses the push of a ledger past it, that run's and every
# later one's (#246). So the tool holds the ledger to KRONIKOL_HISTORY_MAX_LEDGER_MB as it records, dropping first what no
# reader looks back to, never the branch the code is on. What goes stays in the branch's history, in the commit the
# summary names. A tool older than that option, pinned with KRONIKOL_HISTORY_VERSION, records without it; close to the
# host's size the prune every released tool has keeps the last 50 runs of each suite, or 25, 12 and so on.
set -euo pipefail
. "$(dirname "$0")/lib.sh"
. "$(dirname "$0")/git.sh"
. "$(dirname "$0")/tool.sh"

branch=${KRONIKOL_HISTORY_BRANCH:?KRONIKOL_HISTORY_BRANCH names the data branch}
attempts=${KRONIKOL_HISTORY_ATTEMPTS:-8}
repo="$KH_TEMP/kronikol-history-record"
fold="$KH_TEMP/kronikol-history-fold"
err="$KH_TEMP/kronikol-history-record.err"
out="$KH_TEMP/kronikol-history-record.out"

outputs() {
  kh_output recorded "$1"
  kh_output duplicates "$2"
  kh_output pushed "$3"
  kh_output commit "$4"
  kh_output ledger-bytes "$5"
  kh_output dropped "${6:-0}"
}

if [ "${KRONIKOL_HISTORY_PULL_REQUEST:-false}" = true ] && [ "${KRONIKOL_HISTORY_RECORD_PULL_REQUESTS:-false}" != true ]; then
  kh_notice "a pull request's run is not recorded; record-pull-requests: true records it, under a stream of its own"
  outputs 0 0 false "" 0
  exit 0
fi

case $attempts in
  '' | *[!0-9]* | 0)
    kh_error "attempts is '$attempts': a positive number of pushes to try"
    exit 1
    ;;
esac

max=${KRONIKOL_HISTORY_MAX_LEDGER_MB:-50}
case $max in
  '' | *[!0-9.]* | *.*.* | .)
    kh_error "max-ledger-mb is '$max': a number of megabytes, or 0 to never drop a run"
    exit 1
    ;;
esac
# With a twentieth to spare, as a size the host refuses would hold nothing.
if [ "${max%%.*}" != "" ] && [ "${max%%.*}" -gt $((KH_FILE_LIMIT / 20 * 19 / 1048576)) ] && [ "$KH_FILE_LIMIT" -ge 1048576 ]; then
  kh_error "max-ledger-mb is '$max': $KH_HOST refuses a push that holds a file over $KH_HOST_LIMIT, so it takes at most $((KH_FILE_LIMIT / 20 * 19 / 1048576))"
  exit 1
fi

if ! git -C "$KH_TEMP" check-ref-format --branch "$branch" > /dev/null 2> "$err"; then
  kh_error "cannot record on '$branch' ($(kh_message "$err")); nothing was recorded"
  exit 1
fi

# The fragments to fold: a directory given, or what the download step fetched. A staged rotation (runs/.incoming-*)
# and .git are left out, so the tool is handed only runs that were whole.
source=${KRONIKOL_HISTORY_PATH:-}
if [ -n "$source" ]; then source=$(kh_posix "$source"); else source="$KH_TEMP/kronikol-history-fragments"; fi
fold=$(kh_new_folder "$fold")
mkdir -p "$fold"
if [ -d "$source" ]; then
  (cd "$source" && find . \( -name .git -o -path '*/runs/.incoming-*' \) -prune -o -type f -name History.run.json -print) |
    while IFS= read -r fragment; do
      mkdir -p "$fold/$(dirname "$fragment")"
      cp "$source/$fragment" "$fold/$fragment"
    done
fi
if [ -z "$(find "$fold" -type f -name History.run.json -print)" ]; then
  kh_notice "no History.run.json to record under ${KRONIKOL_HISTORY_PATH:-the downloaded artifacts}: nothing to record (a test job that stopped before writing its report leaves none)"
  outputs 0 0 false "" 0
  exit 0
fi

# Without a token git would push with whatever else it finds for the server: a .netrc, or a credential in a rewritten URL.
case $KRONIKOL_HISTORY_REMOTE in
  http://* | https://*)
    if [ -z "$KRONIKOL_HISTORY_TOKEN" ]; then
      kh_error "the token is empty, and every push to $KRONIKOL_HISTORY_REMOTE needs one; nothing was recorded. A secret that is not set, or that this event is not given, is empty"
      exit 1
    fi
    ;;
esac

# A repository of the attempt's own. The remote is asked from there and from nowhere else: the job's checkout has a
# configuration of its own, and the machine's can go by where a repository is or by its remote (includeIf, for a proxy),
# which git reads only inside one. HEAD starts unborn, so a first commit is the orphan root and a fetched tip is reset
# onto; and it starts on the data branch, as init -b has it from git 2.28 on. On the machine's own first branch, the
# ledger's commit would get what the machine sets for that one (includeIf onbranch).
start() {
  repo=$(kh_new_folder "$repo")
  if ! git init -q "$repo" 2> "$err" || ! git -C "$repo" remote add origin "$KRONIKOL_HISTORY_REMOTE" 2> "$err"; then
    kh_error "could not start a repository to record in ($(kh_message "$err")); nothing was recorded"
    exit 1
  fi
  git -C "$repo" symbolic-ref HEAD "refs/heads/$branch"
  git -C "$repo" config user.name "github-actions[bot]"
  git -C "$repo" config user.email "41898282+github-actions[bot]@users.noreply.github.com"
}
start

# The ledger never lives on the branch people merge code into.
default=$(git -C "$repo" ls-remote --symref origin HEAD 2> /dev/null | sed -n 's#^ref: refs/heads/\(.*\)[[:space:]]HEAD$#\1#p' || true)
if [ -n "$default" ] && [ "$default" = "$branch" ]; then
  kh_error "branch '$branch' is the repository's default branch; the ledger lives on a data branch of its own (kronikol-history by default)"
  exit 1
fi

kh_tool_prepare

# The branch the code is on never goes whole: from the event, or from the remote when the ledger is in the code's own
# repository, since another's default branch says nothing of this one's.
code=${KRONIKOL_HISTORY_CODE_BRANCH:-}
[ -n "$code" ] || [ "${KRONIKOL_HISTORY_OWN_REPOSITORY:-true}" != true ] || code=$default

hold=() holds=false guard=false
if ! [[ $max =~ ^[0.]*$ ]]; then
  # Into a file: a grep that has found its line closes the pipe on a tool still writing, which then fails for it.
  kh_tool history --help > "$out" 2>&1 || true
  if grep -q -e '--max-size' "$out"; then
    hold=(--max-size "${max}MB") holds=true
    [ -z "$code" ] || hold+=(--keep-branch "$code")
  else
    guard=true
    kh_notice "this Kronikol.Tool is older than max-ledger-mb, so the ledger is not held to $max MB; close to the $KH_HOST_LIMIT $KH_HOST refuses a file at, it keeps the last 50 runs of each suite"
  fi
fi

# The branch's tip on the remote, into TIP: a commit id, or "absent". Anything else stops the phase.
tip() {
  local listed status=0
  listed=$(git -C "$repo" ls-remote --exit-code origin "refs/heads/$branch" 2> "$err") || status=$?
  case $status in
    0) TIP=${listed%%[[:space:]]*} ;;
    2) TIP=absent ;;
    *)
      kh_error "could not read $branch from $KRONIKOL_HISTORY_REMOTE (git ls-remote exit $status: $(kh_message "$err")); nothing was recorded"
      exit 1
      ;;
  esac
}

readme() {
  printf '%s\n' "# Kronikol history ledger" "" \
    "The cross-run history of this repository's test runs, appended to by the record phase of the kronikol-history" \
    "action: an orphan data branch, sharing no history with the code, never merged into another branch." "" \
    "Read it: \`git fetch origin $branch && git show FETCH_HEAD:history.jsonl > history.jsonl\`, then" \
    "\`kronikol history show --history history.jsonl\`."
}

rename_flag=
[ "${KRONIKOL_HISTORY_ACCEPT_RENAMES:-false}" != true ] || rename_flag=--accept-renames

attempt=0
while [ "$attempt" -lt "$attempts" ]; do
  attempt=$((attempt + 1))
  tip
  base=$TIP
  if [ "$base" = absent ]; then
    if ! kh_tool history init --history "$(kh_native "$repo/history.jsonl")" > "$out" 2>&1; then
      kh_verbatim "$out"
      kh_error "kronikol history init could not start the ledger ($(kh_message "$out"))"
      exit 1
    fi
    readme > "$repo/README.md"
  else
    if ! git -C "$repo" fetch -q --depth=1 origin "+refs/heads/$branch:$KH_FETCHED" 2> "$err"; then
      kh_error "could not fetch $branch from $KRONIKOL_HISTORY_REMOTE ($(kh_message "$err")); nothing was recorded"
      exit 1
    fi
    # The branch may have moved since ls-remote: the base is what was fetched.
    base=$(git -C "$repo" rev-parse "$KH_FETCHED")
    git -C "$repo" reset -q --hard "$base"
  fi

  status=0
  kh_tool history record "$(kh_native "$fold")" --history "$(kh_native "$repo/history.jsonl")" $rename_flag ${hold[@]+"${hold[@]}"} > "$out" 2>&1 || status=$?
  kh_verbatim "$out"
  if [ "$status" -ne 0 ]; then
    kh_error "kronikol history record exited $status ($(kh_message "$out")); nothing was pushed"
    exit 1
  fi
  counts=$(sed -n -E 's/^([0-9]+) run\(s\) recorded, ([0-9]+) already there.*/\1 \2/p' "$out" | tail -n 1)
  recorded=${counts%% *}
  duplicates=${counts##* }
  bytes=$(wc -c < "$repo/history.jsonl" | tr -d ' ')

  held=$(sed -n '/^held to /p' "$out" | tail -n 1)
  dropped=$(printf '%s\n' "$held" | sed -n -E 's/^.*[:;] ([0-9]+) runs? dropped: .*$/\1/p')
  dropped=${dropped:-0}

  # On a copy, taken over only when it came out shorter and whole: every released prune empties the file before it writes
  # it again, so one that dies between the two leaves nothing, and that would be what is pushed. Nothing new recorded is
  # nothing to push, and leaves the ledger as it is.
  kept='' window=50 near=$((KH_FILE_LIMIT / 20 * 19))
  while [ "$guard" = true ] && [ "${recorded:-0}" -gt 0 ] && [ "$bytes" -gt "$near" ] && [ "$window" -ge 1 ]; do
    cp "$repo/history.jsonl" "$repo.pruned"
    if ! kh_tool history prune --window "$window" --history "$(kh_native "$repo.pruned")" > "$out.prune" 2>&1 || [ ! -s "$repo.pruned" ]; then
      kh_verbatim "$out.prune"
      kh_warning "the ledger on $branch is $bytes bytes, close to the $KH_HOST_LIMIT $KH_HOST refuses a file at, and kronikol history prune could not shorten it"
      break
    fi
    shorter=$(wc -c < "$repo.pruned" | tr -d ' ')
    if [ "$shorter" -lt "$bytes" ]; then
      mv "$repo.pruned" "$repo/history.jsonl"
      bytes=$shorter kept=$window
    fi
    window=$((window / 2))
  done
  rm -f "$repo.pruned"

  git -C "$repo" add -A
  if git -C "$repo" diff --cached --quiet; then
    echo "Kronikol history: nothing new to record; every run of these fragments is on $branch already"
    outputs "${recorded:-0}" "${duplicates:-0}" false "" "$bytes"
    exit 0
  fi
  if ! git -C "$repo" commit -q --no-verify -m "Record run ${KRONIKOL_HISTORY_RUN:?} (${KRONIKOL_HISTORY_SHA:0:7}) [skip ci]" 2> "$err"; then
    kh_error "git could not commit the ledger: $(kh_message "$err")"
    exit 1
  fi
  if git -C "$repo" push -q --no-verify origin "HEAD:refs/heads/$branch" 2> "$err"; then
    commit=$(git -C "$repo" rev-parse HEAD)
    echo "Kronikol history: pushed $commit to $branch on attempt $attempt"
    outputs "${recorded:-0}" "${duplicates:-0}" true "$commit" "$bytes" "$dropped"
    {
      printf '### Kronikol history: recorded on `%s`\n\n' "$branch"
      printf '%s run(s) recorded, %s already there. The ledger is %s bytes, at commit %s.\n\n' "${recorded:-0}" "${duplicates:-0}" "$bytes" "${commit:0:7}"
      if [ -n "$held" ]; then
        printf 'The ledger was over its size: %s.' "$held"
        if [ "$dropped" -gt 0 ] && [ "$base" != absent ]; then
          printf ' What was dropped is in commit %s: `git show %s:history.jsonl`.' "${base:0:7}" "$base"
        elif [ "$dropped" -gt 0 ]; then
          printf " This was the branch's first record, so only the run's own fragments hold what was dropped."
        fi
        printf '\n\n'
      fi
      printf '````text\n'
      grep -E '^(recorded|duplicate|dropped|not recorded) ' "$out" || true
      printf '````\n\n'
      sed -n -E 's/^recorded   [^ ]+  (.*)  [0-9]+ scenarios.*/\1/p' "$out" | sort -u | while IFS= read -r suite; do
        [ "$suite" != "(no suite)" ] || continue
        printf '#### suite %s\n\n````text\n' "$suite"
        kh_tool history show --history "$(kh_native "$repo/history.jsonl")" --suite "$suite" 2>&1 || true
        printf '````\n\n'
      done
    } | kh_summary
    warn=${KRONIKOL_HISTORY_WARN_LEDGER_MB:-50}
    if [ "$guard" = true ]; then
      next="close to it this phase keeps the last 50 runs of each suite and drops the rest"
    elif [ "$holds" = true ]; then
      next="max-ledger-mb is $max"
    else
      next="max-ledger-mb holds the ledger to a size, dropping first what no run looks back to"
    fi
    if [ -n "$kept" ]; then
      stays="$kept runs"
      [ "$kept" -gt 1 ] || stays=run
      rest="commit $base still holds the rest"
      [ "$base" != absent ] || rest="this was the branch's first record, so only the run's own fragments hold the rest"
      kh_warning "the ledger on $branch came close to the $KH_HOST_LIMIT $KH_HOST refuses a file at, so it keeps the last $stays of each suite, $bytes bytes; $rest"
    elif [ "$(kh_megabytes "$warn")" -gt 0 ] && [ "$bytes" -ge "$(kh_megabytes "$warn")" ]; then
      kh_warning "the ledger on $branch is $bytes bytes, past the $warn MB this warns from: every read fetches it whole and every test run reads it. $KH_HOST refuses a push that holds a file over $KH_HOST_LIMIT, $((KH_FILE_LIMIT - bytes)) bytes from here; $next"
    fi
    exit 0
  fi

  # Refused. A competing push that still held the ref's lock lands during the pause, so a branch that has not moved
  # after it means the refusal was not a race.
  cp "$err" "$err.push"
  sleep "0.$(((RANDOM % 9) + 1))"
  tip
  if [ "$TIP" = "$base" ]; then
    kh_error "$KRONIKOL_HISTORY_REMOTE refused the push and $branch did not move, so this was not a lost race: $(kh_message "$err.push")"
    exit 1
  fi
  echo "Kronikol history: push $attempt lost the race to another run; recording again on $branch as it is now"
  start
done

kh_error "could not push the ledger to $branch after $attempts attempts, each lost to another run's push: record again, which is safe"
exit 1
