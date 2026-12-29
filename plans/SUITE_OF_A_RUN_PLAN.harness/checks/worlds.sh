# worlds.sh FROM COUNT PARTS: random repositories, COUNT of each kind from seed FROM, in parts side by side, each on a copy of the small project's output.
# Built from a tree with the breaks in it, KRONIKOL_NO_FSYNC=1 leaves the flush of each append to the system; no break is on.
cd "$(dirname "$0")"; FROM=$1; COUNT=$2; N=$3; O=bin/Debug/net10.0; EACH=$((COUNT/N)); T=w$$
for i in $(seq 0 $((N-1))); do cp -r $O bin/Debug/$T-$i; done
for i in $(seq 0 $((N-1))); do (
  KRONIKOL_NO_FSYNC=1 KRONIKOL_WORLDS=$EACH KRONIKOL_WORLDS_FROM=$((FROM+i*EACH)) KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off ./bin/Debug/$T-$i/Kronikol.Tests.exe -class Kronikol.Tests.History.HistorySuiteFoundWorldTests > worlds-$i.log 2>&1
  rm -rf bin/Debug/$T-$i ) & done; wait
grep -h "Total:" worlds-*.log; grep -hE "worlds read otherwise|was not in|InRange" worlds-*.log | cut -c1-300
