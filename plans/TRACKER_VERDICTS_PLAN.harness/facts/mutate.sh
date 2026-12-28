#!/bin/bash
# mutate.sh <tree> <work folder>: every switch of mutants.py, under the facts that must catch it.
# <tree> is a scratch worktree of this repository: the switches are written into its source and stay there.
# Each runner (the core's facts here, and an extension's test project) is built once and then run once for each of its switches, three at a
# time. A runner must pass with no switch on, and a switch that no fact notices is printed as SURVIVED. Give a runner's name to do that one.
here="$(cd "$(dirname "$0")" && pwd)"; tree="$1"; work="$2"; only="$3"; mkdir -p "$work/runs" "$work/facts"
cp "$here/facts.csproj" "$here/Collection.cs" "$here/Directory.Build.props" "$work/facts/"
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off
names() { python "$here/mutants.py" names "$1" | tr -d '\r'; }
[ -f "$tree/src/Kronikol/Mutant.cs" ] || python "$here/mutants.py" apply "$tree" || exit 1

exe() { [ "$1" = core ] && echo "$work/facts/bin/Debug/net10.0/Kronikol.Tests.exe" || echo "$tree/tests/Kronikol.Tests.$1/bin/Debug/net10.0/Kronikol.Tests.$1.exe"; }
build() {
  if [ "$1" = core ]; then set -- core "$work/facts/facts.csproj" -p:Existing=true "-p:KronikolSource=$tree"
  else set -- "$1" "$tree/tests/Kronikol.Tests.$1"; fi
  runner=$1; shift; dotnet build "$@" -c Debug -v q -nologo -clp:ErrorsOnly -m:2 -p:GeneratePackageOnBuild=false > "$work/build.$runner.txt" 2>&1 || { echo "$runner: BUILD FAILED"; grep -h "error" "$work/build.$runner.txt" | sort -u | head -4; }
}
facts() { "$(exe "$1")" -list classes 2>/dev/null | tr -d '\r' | grep -E 'LostCallTests|ClientEntranceTests|TrackerVerdictTests|UntrackedCommandTests|DiagnosticReportGeneratorTests|ReportDiagnosticsTests|TrackingComponentRegistryTests' | sed 's/^/-class /' | tr '\n' ' '; }
run() { # <runner> <switch or none>
  KRONIKOL_MUTANT="$2" timeout 300 "$(exe "$1")" -noColor $(cat "$work/facts.$1.txt") > "$work/runs/$1.$2.txt" 2>&1; }
export -f run exe; export work tree

for r in $(python "$here/mutants.py" runners | tr -d '\r'); do
  [ -z "$only" ] || [ "$only" = "$r" ] || continue
  build "$r"; [ -f "$(exe "$r")" ] || continue
  facts "$r" > "$work/facts.$r.txt"; run "$r" none
  grep -q "Total: [1-9][0-9]*, Errors: 0, Failed: 0" "$work/runs/$r.none.txt" || { echo "$r: NOT GREEN with no switch on: $(tail -1 "$work/runs/$r.none.txt")"; continue; }
  names "$r" | xargs -P 3 -I{} bash -c "run $r {}"
  for n in $(names "$r"); do
    f="$work/runs/$r.$n.txt"; caught=$(grep "\[FAIL\]" "$f" | sed 's/ \[FAIL\]//; s/(.*//; s/.*\.//' | sort -u)
    if [ -n "$caught" ]; then printf '%-40s %-18s %2d: %s\n' "$n" "$r" "$(echo "$caught" | wc -l)" "$(echo "$caught" | head -2 | tr '\n' ' ')"
    elif grep -q "Failed: 0" "$f"; then printf '%-40s %-18s SURVIVED\n' "$n" "$r"
    else printf '%-40s %-18s DID NOT FINISH: %s\n' "$n" "$r" "$(tail -1 "$f" | cut -c1-80)"; fi
  done
done
