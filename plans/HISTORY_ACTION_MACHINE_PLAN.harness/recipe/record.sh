basic=$(printf 'x-access-token:%s' "$TOKEN" | base64 | tr -d '\r\n')
echo "::add-mask::$basic"
export GIT_TERMINAL_PROMPT=0 GCM_INTERACTIVE=Never GIT_CONFIG_COUNT=8 \
  GIT_CONFIG_KEY_0=credential.helper GIT_CONFIG_VALUE_0= \
  GIT_CONFIG_KEY_1=core.autocrlf GIT_CONFIG_VALUE_1=false \
  GIT_CONFIG_KEY_2=core.hooksPath GIT_CONFIG_VALUE_2="$RUNNER_TEMP/kronikol-history-no-hooks" \
  GIT_CONFIG_KEY_3="credential.$SERVER/.helper" GIT_CONFIG_VALUE_3='!f() { test "$1" != get || { echo username=x-access-token; echo "password=$TOKEN"; }; }; f' \
  GIT_CONFIG_KEY_4="http.$SERVER/.extraheader" GIT_CONFIG_VALUE_4= \
  GIT_CONFIG_KEY_5="http.$REMOTE.extraheader" GIT_CONFIG_VALUE_5= \
  GIT_CONFIG_KEY_6="http.$SERVER/.extraheader" GIT_CONFIG_VALUE_6="Authorization: basic $basic" \
  GIT_CONFIG_KEY_7="http.$REMOTE.extraheader" GIT_CONFIG_VALUE_7="Authorization: basic $basic"
if [ "$(git -C "$RUNNER_TEMP" config "http.$REMOTE.extraheader")" != "Authorization: basic $basic" ]; then
  echo "::error::this step needs git 2.31 or later, which reads the settings above, and this is $(git version)"; exit 1
fi
if [ -z "$(find "$FRAGMENTS" -name History.run.json 2> /dev/null)" ]; then echo "No History.run.json to record"; exit 0; fi
repo="$RUNNER_TEMP/kronikol-history-record"
for attempt in 1 2 3 4 5 6 7 8; do
  rm -rf "$repo"; git init -q -b kronikol-history "$repo"; git -C "$repo" remote add origin "$REMOTE"
  git -C "$repo" config user.name "github-actions[bot]"
  git -C "$repo" config user.email "41898282+github-actions[bot]@users.noreply.github.com"
  status=0; tip=$(git -C "$repo" ls-remote --exit-code origin refs/heads/kronikol-history) || status=$?
  if [ $status != 0 ] && [ $status != 2 ]; then echo "::error::could not read kronikol-history (git ls-remote exit $status)"; exit 1; fi
  if [ $status = 2 ]; then
    kronikol history init --history "$repo/history.jsonl"   # the first run: the header and merge=union
  else
    git -C "$repo" fetch -q --depth=1 origin refs/heads/kronikol-history
    git -C "$repo" reset -q --hard FETCH_HEAD
    tip=$(git -C "$repo" rev-parse HEAD)
  fi
  kronikol history record "$FRAGMENTS" --history "$repo/history.jsonl"
  keep=50   # GitHub refuses a file over 100 MiB: within 5 MiB of it, keep the last runs of each suite
  while [ "$(wc -c < "$repo/history.jsonl")" -gt 99614720 ] && [ $keep -ge 1 ]; do
    cp "$repo/history.jsonl" "$repo.pruned"   # a copy: a prune that is killed partway leaves an empty file
    if ! kronikol history prune --window $keep --history "$repo.pruned" || [ ! -s "$repo.pruned" ]; then break; fi
    mv "$repo.pruned" "$repo/history.jsonl"; keep=$((keep / 2))
  done
  git -C "$repo" add -A
  if git -C "$repo" diff --cached --quiet; then exit 0; fi   # every run here is on the branch already
  git -C "$repo" commit -q --no-verify -m "Record run $GITHUB_RUN_ID:$GITHUB_RUN_ATTEMPT (${GITHUB_SHA::7}) [skip ci]"
  if git -C "$repo" push -q --no-verify origin HEAD:refs/heads/kronikol-history; then exit 0; fi
  sleep "0.$((RANDOM % 9 + 1))"   # a competing push lands; a branch that has not moved means no race
  now=$(git -C "$repo" ls-remote origin refs/heads/kronikol-history)
  if [ "${now%%[[:space:]]*}" = "${tip%%[[:space:]]*}" ]; then
    echo "::error::the push was refused and kronikol-history did not move, so this was not a lost race"; exit 1
  fi
  echo "Push $attempt lost the race to another run; recording again on the branch as it is now"
done
echo "::error::every push lost a race to another run; re-run this job, which is safe"; exit 1
