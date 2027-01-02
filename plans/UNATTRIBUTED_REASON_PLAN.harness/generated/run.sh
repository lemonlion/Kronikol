#!/usr/bin/env bash
# The same generated ingests on two builds of Kronikol.dll, eight seeds, four processes at a time, then what differs and why.
# usage: run.sh <compiled folder> <work folder> <Kronikol.dll of the release> <Kronikol.dll of the prototype> [captures per seed] [first seed]
set -eu
here=$(cd "$(dirname "$0")" && pwd); bin=$1; work=$2; count=${5:-600}; first=${6:-1}; last=$((first + 7))
mkdir -p "$work/release" "$work/prototype"
for side in release prototype; do cp -r "$bin/." "$work/$side/"; done
cp "$3" "$work/release/Kronikol.dll"; cp "$4" "$work/prototype/Kronikol.dll"
for seed in $(seq "$first" "$last"); do
  for side in release prototype; do
    dotnet "$work/$side/generated.dll" "$(cygpath -m "$work")/$side-$seed.jsonl" "$seed" "$count" > "$work/$side-$seed.log" 2>&1 &
  done
  if [ $(((seed - first) % 2)) -eq 1 ]; then wait; fi
done
for side in release prototype; do
  for seed in $(seq "$first" "$last"); do cat "$work/$side-$seed.jsonl"; done > "$work/$side.jsonl"
  head -1 "$work/$side-$first.log"
done
python "$here/compare.py" "$(cygpath -m "$work")/release.jsonl" "$(cygpath -m "$work")/prototype.jsonl"
