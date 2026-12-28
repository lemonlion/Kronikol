#!/bin/bash
# GitHub's "Re-run failed jobs" on a sharded run. Attempt 1: Place order breaks in shard "broken", shard "steady" passes,
# and the run is recorded as gh:9007:1. Attempt 2 re-runs the broken shard alone, so the merge job downloads the steady
# shard's artifact of attempt 1 and the broken shard's of attempt 2 (a download reaches "the current workflow run and any
# previous run attempts", github.blog, 2024-02-12). The merged run is then of two recorded ids.
#
#   K=... R=... SW=... rerun-failed-jobs.sh <broken-first|steady-first|all> [fail|pass]
#
# broken-first and steady-first are the two orders the shards' files can sort in: a merge takes the first one's CI
# metadata. all is "Re-run all jobs", where both shards are of attempt 2. The second argument is how Place order ends in
# attempt 2: fail (the failure persists, the default) or pass.
source "$(dirname "$0")/lib.sh"
order=$1 again=${2:-fail}
case $order in broken-first | all) broken=a steady=b ;; steady-first) broken=b steady=a ;; *) exit 2 ;; esac
root=$SW/rerun/$order-$again
fresh "$root"
ledger=$root/history.jsonl
"$K" history init --history "$ledger" > /dev/null 2>&1
mapfile -t pad < <(padding)

one() { # run number, attempt, folder, first padding index, scenarios...
  local n=$1 attempt=$2 folder=$3 from=$4; shift 4
  made "$folder" && return
  env $(envs gh "$n") GITHUB_RUN_ATTEMPT="$attempt" KRONIKOL_HISTORY="$folder.none.jsonl" "$R" "$folder" --at "$(at "$n" "$attempt")" "${pad[@]:$from:6}" "$@" > "$folder.log" 2>&1 \
    || { echo "run $n FAILED"; tail -3 "$folder.log"; }
  rm -f "$folder.none.jsonl"
}
in_env() { env $(envs gh 7) GITHUB_RUN_ATTEMPT="$1" "${@:2}"; }

for n in 1 2 3 4 5 6; do
  mkdir -p "$root/run$n"
  one "$n" 1 "$root/run$n/$steady" 0 "Browse menu|pass|100|GET:/menu:Menu" &
  one "$n" 1 "$root/run$n/$broken" 6 "Place order|pass|100|POST:/orders:Orders" &
done
wait
for n in 1 2 3 4 5 6; do env $(envs gh "$n") "$K" history record "$root/run$n" --history "$ledger" > /dev/null 2>&1; done
mkdir -p "$root/attempt1" "$root/attempt2"
one 7 1 "$root/attempt1/$steady" 0 "Browse menu|pass|100|GET:/menu:Menu"
one 7 1 "$root/attempt1/$broken" 6 "Place order|fail|100|POST:/orders:Orders"

echo "##### $order, the re-run ends in $again"
look() { # attempt, folder of shards, label
  mkdir -p "$root/m-$3"
  in_env "$1" "$K" merge "$root/$2" -o "$root/m-$3/Combined.html" --history "$ledger" > "$root/m-$3.log" 2>&1
  local code
  in_env "$1" "$K" history gate "$root/m-$3" --history "$ledger" > "$root/gate-$3.log" 2>&1; code=$?
  printf '%-34s %s\n' "$4" "$(history_line < "$root/m-$3.log")"
  grep -m1 '^History:' "$root/m-$3/Failures.md" 2> /dev/null | cut -c1-150 | sed 's/^/                                   /'
  printf '%-34s exit %s, %s\n' "  the gate on it" "$code" "$(tail -1 "$root/gate-$3.log")"
  # What the merged report says of Place order, and what query history says of it.
  printf '%-34s %s | %s\n' "  report | query history" \
    "$("$K" query scenarios "$root/m-$3" 2>/dev/null | grep -m1 'Place order' | tr -s ' ' | cut -d' ' -f2)" \
    "$(in_env "$1" "$K" query history "$root/m-$3" --history "$ledger" 2>&1 | history_line)"
}
look 1 attempt1 1 "attempt 1, merged"
in_env 1 "$K" history record "$root/attempt1" --history "$ledger" > /dev/null 2>&1
if [ "$order" = all ]; then
  one 7 2 "$root/attempt2/$steady" 0 "Browse menu|pass|100|GET:/menu:Menu"
else
  rm -rf "$root/attempt2/$steady"; cp -r "$root/attempt1/$steady" "$root/attempt2/$steady"
fi
one 7 2 "$root/attempt2/$broken" 6 "Place order|$again|100|POST:/orders:Orders"
look 2 attempt2 2 "attempt 2, merged, not recorded"
# The re-run shard on its own, with its History.run.json beside it: what an unsharded run's re-run is gated on.
in_env 2 "$K" history gate "$root/attempt2/$broken" --history "$ledger" > "$root/gate-own.log" 2>&1; code=$?
printf '%-34s exit %s, %s, %s\n' "attempt 2, the re-run shard alone" "$code" "$(tail -1 "$root/gate-own.log")" "$(history_line < "$root/gate-own.log")"
in_env 2 "$K" history record "$root/attempt2" --history "$ledger" > /dev/null 2>&1
look 2 attempt2 3 "attempt 2, merged again, recorded"
echo "ledger: $(ledger_ids "$ledger")"
