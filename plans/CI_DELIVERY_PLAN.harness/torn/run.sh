#!/usr/bin/env bash
# run.sh <built torn.dll> : four programs share one stdout, as the projects of a solution do under dotnet test. Each prints
# 4,000 blocks of text with one command in it, all from the same moment: through Console.Out, and as raw writes of their own.
for m in console raw; do at=$(( $(date +%s) + 12 )); f=$(mktemp); (for i in 1 2 3 4; do dotnet "$1" $m $i $at 2>/dev/null || echo "a writer stopped early" >&2 & done; wait) | cat > "$f"
echo "$m: an agent would act on $(grep -c '##vso\[artifact.upload [^]]*\]' "$f") line(s); $(grep -c -E '^##vso\[artifact.upload containerfolder=TestReports;artifactname=TestReports\]/home/vsts/work/_temp/kronikol-[1-4][0-9]{4}/p{120}/END$' "$f") of 16000 commands are whole"; rm -f "$f"; done
