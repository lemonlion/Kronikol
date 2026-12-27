#!/bin/bash
# Breaks the prototype in 26 ways and runs P4 and P7 on each: how many of P4's lines change, and how many of P7's 172 differ.
# usage: run-mutants.sh <scratch dir> <worktree with prototype.patch applied> [part of a mutant's name]
# The scratch dir holds copies of p4-prototype and p7-as-uncut as p4/ and p7/, built for Hybrid 11.1.0 against that worktree, and
# P4's own output on it as p4/r.txt.
export S=$1 W=$2 base4=$1/p4/bin/h11.1.0/Release/net10.0 base7=$1/p7/bin/prototype-h11.1.0/Release/net10.0
python "$(dirname "$0")/make-mutants.py" "$S/mutants" "$W" && cd "$S/mutants" || exit 1
mine() { ls -d */ | tr -d / | grep -- "$ONLY"; }; ONLY=${3:-}
build() { ( cd "$1" && dotnet build src/Kronikol/Kronikol.csproj -c Debug --nologo -v q > "../$1.log" 2>&1; echo "$1 build $?" ); }
clean() { grep -v "^D\|^Hybrid\|: bare \|^   carried" "$1" | sort; }
run() {
  dll=$S/mutants/$1/src/Kronikol/bin/Debug/net10.0/Kronikol.dll; [ -f "$dll" ] || { echo "$1 NOT BUILT"; return; }
  for p in 4 7; do b=base$p; cp -r "${!b}" "$S/mutants/$1/run$p"; cp "$dll" "$S/mutants/$1/run$p/"; done
  timeout 100 dotnet "$S/mutants/$1/run4/p4.dll" > "$S/mutants/$1/r4.txt" 2>&1; timeout 60 dotnet "$S/mutants/$1/run7/formatter-probe.dll" > "$S/mutants/$1/r7.txt" 2>&1
  echo "$1 | P4 lines that changed: $(diff <(clean "$S/p4/r.txt") <(clean "$S/mutants/$1/r4.txt") | grep -c '^[<>]') | P7: $(tail -1 "$S/mutants/$1/r7.txt" | sed 's/.*; carried, not/carried, not/')"
}
export -f build clean run
mine | xargs -P 4 -I{} bash -c 'build {}' > build.txt; grep -v "build 0" build.txt
mine | xargs -P 4 -I{} bash -c 'run {}' | sort
