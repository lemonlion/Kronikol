#!/usr/bin/env bash
# versions.sh: files and tools of different versions, over the two real projects' merges
S=$(cd "$(dirname "$0")" && pwd); cd "$S/real"; OLD="dotnet $S/trees/base/src/Kronikol.Tool/bin/Release/net10.0/Kronikol.Tool.dll"; NEW="dotnet $S/trees/proto/src/Kronikol.Tool/bin/Release/net10.0/Kronikol.Tool.dll"
export GITHUB_ACTIONS=true GITHUB_RUN_ID=9003 GITHUB_RUN_ATTEMPT=1 GITHUB_REF_NAME=main GITHUB_SHA=abc3 GITHUB_REPOSITORY=x/y GITHUB_SERVER_URL=https://github.example GITHUB_RUN_NUMBER=3; unset GITHUB_STEP_SUMMARY GITHUB_OUTPUT
N=merged/proto-assembly/Combined.krkl; O=merged/assembly/Combined.krkl; rm -rf vers; mkdir -p vers
{ echo "== the prototype's merged file, read by 5.35.2"; $OLD query scenarios $N; $OLD query history $N --history ledgers/assembly.jsonl | head -3; $OLD history gate $N --history ledgers/assembly.jsonl | tail -1; } > vers/1.txt 2>&1 &
{ echo "== the prototype's merged file and a shard, merged by 5.35.2"; $OLD merge $N out/assembly/3/Orders -o vers/a/Merged.html > /dev/null 2>&1; echo "exit $?"; $OLD query scenarios vers/a/Merged.krkl; } > vers/2.txt 2>&1 &
wait
{ echo "== diff: 5.35.2's merged baseline against the prototype's merge of the same shards"; $NEW query diff $O $N; echo "exit $?"; } > vers/3.txt 2>&1 &
{ echo "== 5.35.2's merged file beside its shards, merged by the prototype"; $NEW merge $O out/assembly/3 -o vers/b/Merged.html 2>&1 | grep -i "suites\|report file"; $NEW query scenarios vers/b/Merged.krkl; } > vers/4.txt 2>&1 &
wait; cat vers/*.txt
