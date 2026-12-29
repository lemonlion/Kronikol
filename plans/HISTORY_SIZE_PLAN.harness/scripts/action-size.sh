#!/usr/bin/env bash
# A large ledger recorded through the action's own record.sh, against an origin that refuses a file over 100 MiB as GitHub does, held to
# max-ledger-mb's default. usage: action-size.sh LEDGER WORKDIR TOOL.dll FRAGMENTS
set -euo pipefail
ledger=$1 work=$2 tool=$3 fragments=$4
here=$(cd "$(dirname "$0")" && pwd)
record="$here/../../../templates/github-actions/kronikol-history/scripts/record.sh"
rm -rf "$work"; mkdir -p "$work"; work=$(cd "$work" && pwd)
git init -q --bare -b main "$work/origin.git"
cat > "$work/origin.git/hooks/pre-receive" <<'HOOK'
#!/bin/sh
limit=104857600
while read -r old new ref; do
  range=$new; [ "$old" = 0000000000000000000000000000000000000000 ] || range="$old..$new"
  big=$(git rev-list --objects "$range" | cut -d' ' -f1 | git cat-file --batch-check='%(objecttype) %(objectsize)' | sed -n 's/^blob //p' | sort -n | tail -n 1)
  if [ "${big:-0}" -gt "$limit" ]; then echo "error: File history.jsonl is $big bytes; this exceeds the file size limit of $limit bytes" >&2; exit 1; fi
done
HOOK
chmod +x "$work/origin.git/hooks/pre-receive"
git init -q -b kronikol-history "$work/seed"
cp "$ledger" "$work/seed/history.jsonl"
printf 'history.jsonl merge=union text eol=lf\n' > "$work/seed/.gitattributes"
git -C "$work/seed" -c core.autocrlf=false add -A
git -C "$work/seed" -c user.name=t -c user.email=t@example.com commit -qm seed
git -C "$work/seed" push -q "file://$work/origin.git" HEAD:refs/heads/kronikol-history
echo "the branch holds $(wc -c < "$ledger" | tr -d ' ') bytes, $(grep -c '^{"t":"run"' "$ledger") runs"
: > "$work/out.txt"; mkdir -p "$work/tmp"
status=0 started=$SECONDS
KRONIKOL_HISTORY_FORGE=github KRONIKOL_HISTORY_TEMP="$work/tmp" KRONIKOL_HISTORY_REMOTE="file://$work/origin.git" KRONIKOL_HISTORY_BRANCH=kronikol-history \
  KRONIKOL_HISTORY_TOKEN= KRONIKOL_HISTORY_AUTH=basic KRONIKOL_HISTORY_PATH="$fragments" KRONIKOL_HISTORY_RUN=19000000001:1 KRONIKOL_HISTORY_SHA=0123456789abcdef \
  KRONIKOL_HISTORY_TOOL_COMMAND="dotnet $tool" GITHUB_OUTPUT="$work/out.txt" GITHUB_STEP_SUMMARY="$work/summary.md" bash "$record" > "$work/log.txt" 2>&1 || status=$?
grep -v 'stop-commands\|^::kh' "$work/log.txt" | sed -e "s#$work#<work>#g" -e 's#[A-Z]:[^ ]*history.jsonl#history.jsonl#g' | cut -c1-330
echo "exit $status in $((SECONDS - started)) s"
sed -n '/^The ledger was over/p' "$work/summary.md"
git -C "$work/origin.git" show kronikol-history:history.jsonl > "$work/after.jsonl"
echo "the branch now holds $(wc -c < "$work/after.jsonl" | tr -d ' ') bytes, $(grep -c '^{"t":"run"' "$work/after.jsonl") runs"
dotnet "$tool" history verify --history "$work/after.jsonl" | sed 's#[A-Z]:[^ ]*after.jsonl#it#'
rm -rf "$work"
