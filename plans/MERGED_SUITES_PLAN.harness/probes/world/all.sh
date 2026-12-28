#!/usr/bin/env bash
# after2.sh: every case on both trees, the review's cases on the final prototype, the byte check and the real merge
S=$(cd "$(dirname "$0")" && pwd); W=$(cygpath -m "$S"); cd "$S"
until [ -s build-proto.log ]; do sleep 5; done
grep -q "0 Error" build-proto.log || { cat build-proto.log; exit 1; }
(cd trees/base/probe && dotnet build --no-restore -c Release -v q -nologo -p:BuildProjectReferences=false -p:RunAnalyzers=false 2>&1 | grep -E " error |Error\(s\)" | sort -u | head -5)
exe() { echo "$S/trees/$1/probe/bin/Release/net10.0/Kronikol.Tests.exe"; }
one() { KEEP="$W/nine-$1" "$(exe $1)" "$2" > "$S/results/$1/$2.txt" 2>&1; }
export -f one exe; export S W; export OLD_MERGE="$W/old-merge"
L="names standing quarantine remerge one-more null-suites one-null outline fields shards import parties nine off-ci after-record behaviour old-merge templates"
for t in proto base; do for c in $L; do echo "$t $c"; done; done | xargs -P 4 -L 1 bash -c 'one $0 $1'
echo "cases done"
rm -rf review2; mkdir -p review2/results; cp -r review/out/proto review2/out
for f in Kronikol.dll Kronikol.Tool.dll Kronikol.Extensions.Otlp.dll; do cp "trees/proto/probe/bin/Release/net10.0/$f" review2/out/; done
X="$S/review2/out/Kronikol.Tests.exe"; export X; export R2="$S/review2/results"
grep -o 'Case("[a-z-]*"' review/probe/Program.cs | sed 's/Case("//; s/"//' | sort -u | xargs -P 4 -I{} bash -c '"$X" {} > "$R2/{}.txt" 2>&1'
echo "review cases done"
cd real; export GITHUB_ACTIONS=true GITHUB_RUN_ID=9003 GITHUB_RUN_ATTEMPT=1 GITHUB_RUN_NUMBER=3 GITHUB_REF_NAME=main GITHUB_SHA=abc3 GITHUB_REPOSITORY=x/y GITHUB_SERVER_URL=https://github.example; unset GITHUB_STEP_SUMMARY GITHUB_OUTPUT
T="$S/trees/proto/src/Kronikol.Tool/bin/Release/net10.0/Kronikol.Tool.dll"
for c in "one-suite out/assembly/2/Orders out/assembly/3/Orders ledgers/assembly.jsonl" "no-suite out/default/3/Orders out/default/3/Payments ledgers/default.jsonl" "one-shard out/assembly/3/Orders out/assembly/3/Orders ledgers/assembly.jsonl"; do set -- $c
  rm -rf bytes/now "bytes/proto-$1"; mkdir -p bytes/now; dotnet "$T" merge $2 $3 -o bytes/now/Combined.html --history $4 --schema --ci-summary > bytes/now/stdout.txt 2>&1; mv bytes/now "bytes/proto-$1"; done
rm -rf merged/proto-assembly; mkdir -p merged/proto-assembly; dotnet "$T" merge out/assembly/3 -o merged/proto-assembly/Combined.html -t Combined --history ledgers/assembly.jsonl > merged/proto-assembly.txt 2>&1
echo "after2.sh finished"
