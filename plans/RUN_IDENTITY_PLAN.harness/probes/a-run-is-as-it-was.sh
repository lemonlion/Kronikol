#!/bin/bash
# What a run writes of itself, by the old library and by the new one, from the same tests: its line of the ledger, its digest, its
# manifest and its fragment, compared byte for byte apart from the version that wrote them. Only a re-run on GitHub Actions is to
# read otherwise (its first attempt is no run before it), and its line of the ledger is still to be the same.
#   ROLD=<run.cs on 5.35.2> RNEW=<run.cs on the new library> SW=<a scratch folder> a-run-is-as-it-was.sh
: "${ROLD:?}" "${RNEW:?}" "${SW:?}"
here=$(dirname "$0"); K=none R=none source "$here/lib.sh"
root=$SW/as-it-was; [ -n "${REUSE:-}" ] || rm -rf "$root"; mkdir -p "$root"
mapfile -t pad < <(padding)
PLACE='GET:/menu:Menu,POST:/orders:Orders'
run() { # which library, flavour, run number, attempt, second, folder, scenarios...
  local lib=$1 flavour=$2 n=$3 attempt=$4 second=$5 folder=$6; shift 6
  [ -f "$root/$lib-$flavour/$folder/Run.json" ] && return   # REUSE=1 goes on where a stopped run of this left off
  local r=$ROLD; [ "$lib" = new ] && r=$RNEW
  env $(envs "$flavour" "$n") GITHUB_RUN_ATTEMPT="$attempt" KRONIKOL_KEEP_RUNS=off KRONIKOL_HISTORY="$root/$lib-$flavour/history.jsonl" \
    "$r" "$root/$lib-$flavour/$folder" $(custom "$flavour" "$n") --at "$(at "$n" "$second")" "${pad[@]}" "$@" > "$root/$lib-$flavour-$folder.log" 2>&1 || { echo "RUN FAILED $lib $flavour $folder"; tail -3 "$root/$lib-$flavour-$folder.log"; }
}
sequence() { # library, flavour: each run appends its own line, as a job that names its ledger does
  local lib=$1 flavour=$2
  mkdir -p "$root/$lib-$flavour"
  for n in 1 2 3 4 5 6; do run "$lib" "$flavour" "$n" 1 0 "run$n" "Place order|pass|100|$PLACE" "Refund order|$([ "$n" -ge 5 ] && echo fail || echo pass)|100|POST:/refunds:Payments" "Old scenario|pass|100|GET:/menu:Menu"; done
  run "$lib" "$flavour" 7 1 0 run7 "Place order|fail|100|$PLACE" "Refund order|pass|100|POST:/refunds:Payments" "New scenario|pass|100|GET:/menu:Menu"
  [ "$flavour" = gh ] && run "$lib" gh 7 2 40 run7-again "Place order|fail|100|$PLACE" "Refund order|pass|100|POST:/refunds:Payments" "New scenario|pass|100|GET:/menu:Menu"
  run "$lib" "$flavour" 8 1 0 run8 "Place order|fail|100|$PLACE" "Refund order|pass|100|POST:/refunds:Payments"
}
plain() { sed -e "s#$root/[a-z]*-$2/#<root>/#g" -e "s#$(cygpath -w "$root" 2> /dev/null | sed 's#\\#\\\\#g')[^/]*##g" -e 's/"generator": *"[^"]*"/"generator":"<version>"/g' -e 's/"kronikolVersion": *"[^"]*"/"kronikolVersion":"<version>"/g' -e 's/Kronikol [0-9][0-9.]*\(+[0-9a-f]*\)\{0,1\}/Kronikol <version>/g' -e 's/"id":"[0-9a-f]\{32\}"/"id":"<random>"/g' -e 's/old-\|new-//g' -e 's/:[0-9a-f]\{8\}"/:<salt>"/g' -e 's/Z:[0-9a-f]\{8\}/Z:<salt>/g' "$1"; }
compare() { # file under a flavour's folder, flavour
  if diff -q <(plain "$root/old-$2/$1" "$2") <(plain "$root/new-$2/$1" "$2") > /dev/null; then echo "  same     $1"; else echo "  DIFFERS  $1"; diff <(plain "$root/old-$2/$1" "$2") <(plain "$root/new-$2/$1" "$2") | cut -c1-200 | head -8 | sed 's/^/             /'; fi
}
for flavour in gh local gitlab; do sequence old "$flavour"; sequence new "$flavour"; done
for flavour in gh local gitlab; do
  echo "##### $flavour"
  compare history.jsonl "$flavour"
  for folder in run7 run7-again run8; do
    [ -d "$root/new-$flavour/$folder" ] || continue
    for file in Failures.md Failures.jsonl History.run.json Run.json; do compare "$folder/$file" "$flavour"; done
  done
done
