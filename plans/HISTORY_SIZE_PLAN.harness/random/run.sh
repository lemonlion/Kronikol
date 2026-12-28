#!/bin/bash
# run.sh BUILT OUT SEEDS FROM... : the random stories (7 modes), one process for each FROM, SEEDS seeds a mode; with DAMAGE=n, n damaged ledgers a verb.
# BUILT is the folder prepare.py filled, after `dotnet build BUILT/tests -c Release`. KRONIKOL_RELEASED names the folder of a published Kronikol.dll.
B=$1; O=$2; N=$3; shift 3; mkdir -p "$O"; O=$(cd "$O" && pwd)
cd "$B/tests/bin/Release/net10.0" || exit 1
export KRONIKOL_HISTORY=off KRONIKOL_RANDOM_SEEDS=$N KRONIKOL_RANDOM_LANES=${LANES:-3}
for from in "$@"; do
  KRONIKOL_RANDOM_FROM=$from ./Kronikol.Tests.exe -class Kronikol.Tests.History.RandomLedgerTests -showLiveOutput -noLogo -noColor -maxThreads 2 > $O/stories-$from.txt 2>&1 &
done
if [ -n "$DAMAGE" ]; then KRONIKOL_RANDOM_SEEDS=$DAMAGE ./Kronikol.Tests.exe -class Kronikol.Tests.History.DamagedLedgerTests -showLiveOutput -noLogo -noColor > $O/damage.txt 2>&1 & fi
wait
grep -h "seeds differ" $O/stories-*.txt | sort | uniq -c; grep -h "Total:" $O/*.txt; grep -h "^ *=== [0-9]*x" $O/stories-*.txt | sort | uniq -c | head -20
