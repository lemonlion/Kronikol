#!/bin/sh
# One `kronikol merge` of the full-size pair inside the container (#244 Linux acceptance). /w is m244.
# Usage: sh /w/linux/run.sh <tool-dir> <out-dir>      e.g. sh /w/linux/run.sh tool-proto out/linux-proto-8g
tool="$1"
out="/w/$2"
mkdir -p "$out"
echo "TOOL=$tool OUT=$2"
echo "memory.max=$(cat /sys/fs/cgroup/memory.max) memory.swap.max=$(cat /sys/fs/cgroup/memory.swap.max)"
echo "KRONIKOL_PROTO_NO_SEARCH_INDEX=${KRONIKOL_PROTO_NO_SEARCH_INDEX:-<unset>}"
dotnet --list-runtimes
start=$(date +%s.%N)
dotnet "/w/$tool/Kronikol.Tool.dll" merge /w/shards/p4/a.krkl /w/shards/p4/b.krkl -o "$out/merged.krkl" > "$out/stdout.txt" 2> "$out/stderr.txt"
rc=$?
end=$(date +%s.%N)
echo "EXIT=$rc"
awk -v s="$start" -v e="$end" 'BEGIN { printf "WALL_S=%.1f\n", e - s }'
echo "memory.peak=$(cat /sys/fs/cgroup/memory.peak 2>/dev/null)"
echo "--- memory.events"
cat /sys/fs/cgroup/memory.events 2>/dev/null
echo "--- stdout tail"
tail -n 4 "$out/stdout.txt"
echo "--- stderr tail"
tail -n 6 "$out/stderr.txt"
echo "--- output files"
ls -l "$out"
