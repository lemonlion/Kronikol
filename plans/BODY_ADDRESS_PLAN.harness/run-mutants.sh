#!/usr/bin/env bash
# Runs BodyAddressTests and UnreadableValueTests once per mutant of mutate.py, four at a time, and says which facts caught each (plan section 8).
# Usage: run-mutants.sh <tests output folder> <mutated Kronikol.dll> <out file>
# The tests' output folder is copied beside itself and the copy removed again, so nothing is built and nothing of it changes.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
output=$1 dll=$2 result=$3
copy="$(dirname "$output")/mutants-$$"
trap 'rm -rf "${copy:?}"' EXIT
# Without the reports earlier runs left there, which no fact reads. robocopy's codes below 8 are successes.
MSYS_NO_PATHCONV=1 robocopy "$(cygpath -w "$output")" "$(cygpath -w "$copy")" /E /XD "$(cygpath -w "$output/Reports")" /MT:16 /NFL /NDL /NJH /NJS /NP > /dev/null || [ $? -lt 8 ]
cp "$dll" "$copy/Kronikol.dll"
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off

# One line of `mutate.py --names`: the mutant, a tab, and what it breaks.
run() {
    local name=${1%%$'\t'*} what=${1#*$'\t'}
    local log="$copy/$name.mutant.log"
    KRONIKOL_MUTANT=$name "$copy/Kronikol.Tests.exe" -class Kronikol.Tests.Tool.BodyAddressTests -class Kronikol.Tests.Tool.UnreadableValueTests > "$log" 2>&1 || true
    local total failed
    total=$(grep -oE 'Total: [0-9]+' "$log" | grep -oE '[0-9]+' || echo 0)
    # [FAIL] ends the line that names a fact; its number is enough to find it, or the name of the class that has no numbers.
    failed=$(grep -F '[FAIL]' "$log" | grep -oE 'BodyAddressTests[.]T[0-9]+[a-z]?|UnreadableValueTests' | sed 's/.*[.]//' | sort -u | tr '\n' ' ' || true)
    if [ -n "$failed" ]; then failed="caught by $failed"; elif [ "$name" = none ]; then failed="all pass"; else failed="SURVIVED"; fi
    printf '%-23s %-90s %s facts, %s\n' "$name" "$what" "$total" "$failed"
}
export -f run
export copy

{ run "$(printf 'none\tthe sources as they are, which no fact may catch')"
  python "$here/mutate.py" --names | xargs -d '\n' -P 4 -I{} bash -c 'run "$1"' _ {}; } > "$result"
cat "$result"
