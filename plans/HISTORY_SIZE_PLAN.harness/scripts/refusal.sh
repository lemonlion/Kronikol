#!/usr/bin/env bash
# A ledger at its host's file limit, recorded with the action's own record.sh against an origin that refuses a larger file, as
# GitHub does: with today's tool, and with the plan's size limit (the probe's prototype) run on the ledger after record.
#
# usage: refusal.sh LEDGER WORKDIR TOOL.dll PROBE.dll [CASE...]   (LEDGER: Kronikol's own, 3,965,258 bytes; the origin's limit is 4,000,000)
# CASE is today, held, guard or killed; without one, the first two. "guard" is R0 as shipped: record.sh told the origin's limit, with the released
# tool. "killed" is the same with a tool whose "history prune" empties the file and exits 137. Before R0 was in record.sh its prototype was run
# the same way: r0-guard.sh.txt put after the "bytes=" line and r0-after-push.sh.txt after the "commit=" line, with KH_LEDGER_LIMIT=3900000.
set -euo pipefail
ledger=$1 work=$2 tool=$3 probe=$4
shift 4; [ $# -gt 0 ] || set -- today held
here=$(cd "$(dirname "$0")" && pwd)
record="$here/../../../templates/github-actions/kronikol-history/scripts/record.sh"
rm -rf "$work"; mkdir -p "$work/frag/Reports"; work=$(cd "$work" && pwd)
git init -q --bare -b main "$work/origin.git"
cat > "$work/origin.git/hooks/pre-receive" <<'HOOK'
#!/bin/sh
limit=4000000
while read -r old new ref; do
  range=$new; [ "$old" = 0000000000000000000000000000000000000000 ] || range="$old..$new"
  big=$(git rev-list --objects "$range" | cut -d' ' -f1 | git cat-file --batch-check='%(objecttype) %(objectsize)' | awk -v l="$limit" '$1 == "blob" && $2 > l { print $2; exit }')
  if [ -n "$big" ]; then echo "error: File history.jsonl is $big bytes; this exceeds the file size limit of $limit bytes" >&2; exit 1; fi
done
HOOK
chmod +x "$work/origin.git/hooks/pre-receive"
git init -q -b kronikol-history "$work/seed"
cp "$ledger" "$work/seed/history.jsonl"
printf 'history.jsonl merge=union text eol=lf\n' > "$work/seed/.gitattributes"
git -C "$work/seed" -c core.autocrlf=false add -A
git -C "$work/seed" -c user.name=t -c user.email=t@example.com commit -qm seed
git -C "$work/seed" push -q "file://$work/origin.git" HEAD:refs/heads/kronikol-history
# The first suite's last run again under a new id, with 40 KB of error text: the run that passes the limit.
python - "$ledger" "$work/frag/Reports/History.run.json" <<'PY'
import json, sys
last, rosters, shapes = {}, {}, {}
for l in open(sys.argv[1], "rb"):
    o = json.loads(l)
    if o["t"] == "roster": rosters[o["hash"]] = o
    elif o["t"] == "shapes": shapes[o["hash"]] = o
    elif o["t"] == "run": last[o["suite"]] = o
run = {**next(iter(last.values())), "id": "gh:77777777777:1", "at": "2026-12-28T00:00:00Z", "partial": None}
run["errorText"] = {**run.get("errorText", {}), "e9999": "x" * 40000}
json.dump({"historyFormatVersion": 1, "generator": "5.35.2", "roster": rosters[run["roster"]], "run": run,
           **({"shapes": shapes[run["shapes"]]} if run.get("shapes") else {})}, open(sys.argv[2], "w"))
PY
# The tool, then the prototype's limit over the ledger it wrote.
cat > "$work/limited.sh" <<TOOL
set -e
dotnet "$tool" "\$@"
if [ "\$1 \$2" = "history record" ]; then
  while [ \$# -gt 0 ] && [ "\$1" != --history ]; do shift; done
  dotnet "$probe" bound "\$2" "\$2" 3 50 main
fi
TOOL
cat > "$work/killed.sh" <<TOOL
if [ "\$1 \$2" = "history prune" ]; then
  while [ \$# -gt 0 ] && [ "\$1" != --history ]; do shift; done
  : > "\$2"; echo killed; exit 137
fi
exec dotnet "$tool" "\$@"
TOOL
for how in "$@"; do
  # Only "guard" and "killed" are told the origin's limit; the others run record.sh as it was before R0, which knew of none.
  limit=1000000000000
  case $how in
    today) echo "== today"; command="dotnet $tool" ;;
    held) echo "== held to 3 MB"; command="bash $work/limited.sh" ;;
    guard) echo "== R0 as shipped, the released tool"; command="dotnet $tool"; limit=4000000 ;;
    killed) echo "== the same, and a prune that empties the file and dies"; command="bash $work/killed.sh"; limit=4000000 ;;
  esac
  : > "$work/out.txt"; rm -rf "$work/tmp"; mkdir -p "$work/tmp"
  status=0
  KH_FILE_LIMIT=$limit KRONIKOL_HISTORY_FORGE=github KRONIKOL_HISTORY_TEMP="$work/tmp" KRONIKOL_HISTORY_REMOTE="file://$work/origin.git" KRONIKOL_HISTORY_BRANCH=kronikol-history \
    KRONIKOL_HISTORY_TOKEN= KRONIKOL_HISTORY_AUTH=basic KRONIKOL_HISTORY_PATH="$work/frag" KRONIKOL_HISTORY_RUN=77777777777:1 KRONIKOL_HISTORY_SHA=0123456789abcdef \
    KRONIKOL_HISTORY_TOOL_COMMAND="$command" GITHUB_OUTPUT="$work/out.txt" GITHUB_STEP_SUMMARY="$work/summary.md" bash "$record" > "$work/log.txt" 2>&1 || status=$?
  grep -v 'stop-commands\|^::kh' "$work/log.txt" | sed -e "s#$work#<work>#g" -e 's#[A-Z]:[^ ]*history.jsonl#history.jsonl#g' | cut -c1-330
  echo "exit $status"
done
git -C "$work/origin.git" show kronikol-history:history.jsonl > "$work/after.jsonl"
echo "the branch now holds $(wc -c < "$work/after.jsonl" | tr -d ' ') bytes, with the refused run in it: $(grep -c 'gh:77777777777:1' "$work/after.jsonl")"
dotnet "$tool" history verify --history "$work/after.jsonl" | sed 's#[A-Z]:[^ ]*after.jsonl#it#'
rm -rf "$work"
