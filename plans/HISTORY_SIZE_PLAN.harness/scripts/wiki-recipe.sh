#!/usr/bin/env bash
# The wiki's hand-written record step (Cross-Run-History, "Without the action"), its run: block taken from the page byte for byte, on: a
# first run, a later run, that run again, a ledger the origin refuses, and the same with a prune that empties its file and is killed.
#
# usage: wiki-recipe.sh PAGE.md LEDGER WORKDIR TOOL.dll      (LEDGER: Kronikol's own, about 4 MB)
# The origin refuses a file over LIMIT bytes, as github.com does one over 100 MiB. The page's threshold, 95 MiB written as 99614720, is
# replaced by one below LIMIT for the last two; nothing else of the block is touched.
set -euo pipefail
page=$1 ledger=$2 work=$3 tool=$4
here=$(cd "$(dirname "$0")" && pwd)
rm -rf "$work"; mkdir -p "$work/bin"; work=$(cd "$work" && pwd)
python "$here/../../HISTORY_ACTION_PLAN.harness/extract_recipe.py" "$page" "Record the run on kronikol-history" | tr -d '\r' > "$work/block.sh"
grep -c 99614720 "$work/block.sh" | sed 's/^/the page names the threshold on lines: /'
size=$(wc -c < "$ledger" | tr -d ' ') LIMIT=$(($(wc -c < "$ledger") + 1000))
sed "s/99614720/$((LIMIT / 20 * 19))/" "$work/block.sh" > "$work/block-small.sh"
printf '#!/usr/bin/env bash\nif [ -n "${KILLED:-}" ] && [ "$1 $2" = "history prune" ]; then : > "$6"; exit 137; fi\nexec dotnet "%s" "$@"\n' "$tool" > "$work/bin/kronikol"
chmod +x "$work/bin/kronikol"
export PATH="$work/bin:$PATH" GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null
unset KRONIKOL_HISTORY

origin() { # a bare repository holding main, and the ledger given on the data branch
  rm -rf "$work/origin.git" "$work/seed"
  git init -q --bare -b main "$work/origin.git"
  git init -q -b kronikol-history "$work/seed"
  if [ -n "${1:-}" ]; then
    cp "$1" "$work/seed/history.jsonl"
    git -C "$work/seed" -c core.autocrlf=false add -A
    git -C "$work/seed" -c user.name=t -c user.email=t@example.com commit -qm seed
    git -C "$work/seed" push -q "file://$work/origin.git" HEAD:refs/heads/kronikol-history
  fi
  cat > "$work/origin.git/hooks/pre-receive" <<HOOK
#!/bin/sh
while read -r old new ref; do
  range=\$new; [ "\$old" = 0000000000000000000000000000000000000000 ] || range="\$old..\$new"
  big=\$(git rev-list --objects "\$range" | cut -d' ' -f1 | git cat-file --batch-check='%(objecttype) %(objectsize)' | awk '\$1 == "blob" && \$2 > $LIMIT { print \$2; exit }')
  if [ -n "\$big" ]; then echo "error: File history.jsonl is \$big bytes; this exceeds the file size limit of $LIMIT bytes" >&2; exit 1; fi
done
HOOK
  chmod +x "$work/origin.git/hooks/pre-receive"
}

fragment() { # the first suite's last run of the ledger again, as run $1
  mkdir -p "$work/frag/Reports"
  python - "$ledger" "$work/frag/Reports/History.run.json" "$1" <<'PY'
import json, sys
last, rosters, shapes = {}, {}, {}
for l in open(sys.argv[1], "rb"):
    o = json.loads(l)
    if o["t"] == "roster": rosters[o["hash"]] = o
    elif o["t"] == "shapes": shapes[o["hash"]] = o
    elif o["t"] == "run": last[o["suite"]] = o
run = {**next(iter(last.values())), "id": f"gh:{sys.argv[3]}:1", "at": "2026-12-28T00:00:00Z", "partial": None}
json.dump({"historyFormatVersion": 1, "generator": "5.35.2", "roster": rosters[run["roster"]], "run": run,
           **({"shapes": shapes[run["shapes"]]} if run.get("shapes") else {})}, open(sys.argv[2], "w"))
PY
}

record() { # $1 the block, $2 the run id: as a step with shell: bash runs it
  local status=0
  rm -rf "$work/temp"; mkdir -p "$work/temp"
  fragment "$2"
  RUNNER_TEMP="$work/temp" TOKEN= SERVER="file://$work" REMOTE="file://$work/origin.git" FRAGMENTS="$work/frag" GITHUB_RUN_ID=$2 GITHUB_RUN_ATTEMPT=1 \
    GITHUB_SHA=0123456789abcdef0123456789abcdef01234567 bash --noprofile --norc -eo pipefail "$1" > "$work/log.txt" 2>&1 || status=$?
  local held; held=$(git -C "$work/origin.git" show kronikol-history:history.jsonl 2> /dev/null | grep -c '"t":"run"' || true)
  echo "  exit $status; the branch holds ${held:-0} run(s) in $(git -C "$work/origin.git" cat-file -s kronikol-history:history.jsonl 2> /dev/null || echo 0) bytes, $(git -C "$work/origin.git" rev-list --count kronikol-history 2> /dev/null || echo 0) commit(s)"
  grep -E '^::error|^remote: error' "$work/log.txt" | cut -c1-160 | sed 's/^/  /' || true
}

echo "a first run, no branch yet"; origin; record "$work/block.sh" 101
echo "a later run"; record "$work/block.sh" 102
echo "that run again"; record "$work/block.sh" 102
echo "a ledger of $size bytes the next run takes past the origin's limit of $LIMIT, with the page as it was"; origin "$ledger"
sed '/^ *keep=50 /,/^ *done$/d' "$work/block-small.sh" > "$work/block-before.sh"
if grep -q 'history prune' "$work/block-before.sh"; then echo "the loop was not taken out"; exit 1; fi
record "$work/block-before.sh" 103
echo "the same with the page as it is"; record "$work/block-small.sh" 103
echo "the same with a prune that empties its file and is killed"; origin "$ledger"; KILLED=1 record "$work/block-small.sh" 103
rm -rf "$work"
