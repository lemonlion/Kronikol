#!/usr/bin/env bash
# issue.sh <tree>: the issue's 61 cases, four processes; then the rows where the merge and the run's own line differ
S=${S:?the folder that holds base, r1, proto and probe-src}; T=$1; P=$S/$T/probe/bin/Release/net10.0/Kronikol.Tests.exe; mkdir -p $S/out/$T; cd $S/out/$T
$P issue uri uri-relative method status content content-json ignored retry-one-id shared-id-two-tests repeat defaulted examples examples-json partial partial-false reorder > i1.txt 2>&1 &
$P issue count window rules rules-two-shards-same rules-two-shards-differ error-keys expired features-one-name two-shards two-suites overlap overlap-reversed run-id real-change two-shards-change > i2.txt 2>&1 &
$P issue two-shards-change-no-ledger flaky-min-runs retry-one-id-7 count-7 reorder-7 gh-record-first run-id-record-first rules-edit rules-last-shard-diverges pr-branch history-branch history-compare-branch two-shards-same-ids > i3.txt 2>&1 &
$P issue error-text names method-real-handler attempts not-a-test retry-process retry-process-failed-only two-shards-late-change two-shards-late-change-pruned rerun-failed-job rerun-failed-job-record-first pr-branch-no-base flaky-min-runs-4 history-shapes-off history-durations-off slower ado-record-first > i4.txt 2>&1 &
wait; cat i1.txt i2.txt i3.txt i4.txt > issue.txt
python - "$S/out/$T/issue.txt" <<'PY'
import re,sys
p=sys.argv[1]
if p.startswith('/c/'): p='C:/'+p[3:]
t=open(p,encoding='utf-8',errors='replace').read(); same=0; n=0
for part in re.split(r'^=== ',t,flags=re.M)[1:]:
    name=part.split(' ',1)[0]; n+=1
    m=re.search(r'own    : ([^;]+);.*?\n  merged : ([^;]+);',part,re.S); k=re.search(r'(\d+) of (\d+) positions',part)
    if m and k and m.group(1)==m.group(2) and k.group(1)==k.group(2): same+=1; continue
    print(f'  {name:32} own [{m.group(1).strip() if m else "?"}]\n{"":35}merge [{m.group(2).strip() if m else "?"}]  {k.group(0) if k else part[-200:]}')
print(f'{same} of {n} cases: the merge reads as the run\'s own line does, on every field')
PY
