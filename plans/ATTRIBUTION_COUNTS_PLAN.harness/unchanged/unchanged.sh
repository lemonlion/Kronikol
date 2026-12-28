#!/usr/bin/env bash
# The same generated ingests on two versions of Kronikol.dll, eight seeds side by side, then what differs and why.
# usage: unchanged.sh <compiled folder> <work folder> <Kronikol.dll before> <Kronikol.dll after> [captures per seed]
set -eu
here=$(cd "$(dirname "$0")" && pwd); bin=$1; work=$2; count=${5:-1500}
for side in before after; do
  rm -rf "${work:?}/$side"; mkdir -p "$work"; cp -r "$bin" "$work/$side"
done
cp "$3" "$work/before/Kronikol.dll"; cp "$4" "$work/after/Kronikol.dll"
for seed in 1 2 3 4 5 6 7 8; do
  for side in before after; do
    dotnet "$work/$side/unchanged.dll" "$(cygpath -m "$work")/$side-$seed.jsonl" $seed "$count" > "$work/$side-$seed.log" 2>&1 &
  done
  [ $((seed % 4)) -eq 0 ] && wait
done
wait
for side in before after; do cat "$work/$side"-[1-8].jsonl > "$work/$side.jsonl"; head -1 "$work/$side-1.log"; done
python "$here/compare.py" "$(cygpath -m "$work")/before.jsonl" "$(cygpath -m "$work")/after.jsonl"
