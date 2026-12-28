#!/usr/bin/env bash
# tool.sh <folder of Kronikol.Tool.dll> <agentcheck.dll> <agent-bin> <new work folder>
# What the tool prints for Azure DevOps, through the real agent: a merge with everything on, one with nothing on, one whose
# agent folder has awkward letters, a failing ingest, and a merge in a classic release. A scenario's name and an error quote
# commands, which must stay text. tool-container.sh is the same in a container job; run it with the work folder as /in and a
# new folder as /__w, then: dotnet <agentcheck.dll> <agent-bin> --container <that folder>=/__w <that folder>/out/*.txt
set -u; TOOL="$1/Kronikol.Tool.dll" A=$2 B=$3 W=$4; mkdir -p "$W/shards" "$W/cap" "$W/out"
cat > "$W/shards/r1.json" <<'J'
{ "mergeableFormatVersion": 1, "kronikolVersion": "5.0.0", "startTime": "2026-01-01T10:00:00Z", "endTime": "2026-01-01T10:01:00Z",
  "features": [ { "name": "Checkout", "scenarios": [ { "id": "0-1", "name": "Pay ##vso[task.setvariable variable=stolen]yes", "result": "Failed", "durationSeconds": 1.0, "errorMessage": "boom", "diagrams": ["@startuml\nTests->Pricing\n@enduml"] } ] } ] }
J
echo '{"event":"start","testId":"0af7651916cd43dd8448eb211c80319c","testName":"Pay","feature":"Checkout","timestamp":"2026-01-01T10:00:00Z"}
{"event":"end","testId":"0af7651916cd43dd8448eb211c80319c","status":"failed","error":"boom ##vso[task.complete result=Failed]x","durationMs":1000,"timestamp":"2026-01-01T10:00:01Z"}' > "$W/cap/tests.ndjson"
echo '{"type":"Request","testId":"0af7651916cd43dd8448eb211c80319c","method":"GET","uri":"http://shop/cart","serviceName":"Shop","callerName":"Tests","requestResponseId":"11111111-1111-1111-1111-111111111111","timestamp":"2026-01-01T10:00:00.5Z"}' > "$W/cap/calls.ndjson"
native() { cygpath -w "$1" 2>/dev/null || echo "$1"; }
k() { name=$1 host=$2 work=$3; shift 3; mkdir -p "$work/_temp"
  env -u GITHUB_ACTIONS TF_BUILD=True BUILD_BUILDID=5000 SYSTEM_HOSTTYPE=$host SYSTEM_STAGENAME=Staging SYSTEM_PHASENAME=Smoke SYSTEM_JOBNAME=linux SYSTEM_JOBATTEMPT=1 SYSTEM_JOBID=j1 AGENT_TEMPDIRECTORY="$(native "$work/_temp")" KRONIKOL_HISTORY=off \
    dotnet "$TOOL" "$@" > "$W/out/$name.txt" 2> "$W/out/$name.err"; echo "$name: exit $?, stderr: $(grep -c . "$W/out/$name.err") line(s)"; }
k merge build "$W/a1" merge "$W/shards" -o "$W/m1/Combined.html" --ci-summary --publish-artifacts &
k merge-default build "$W/a2" merge "$W/shards" -o "$W/m2/Combined.html" &
k merge-odd-folder build "$W/a [3]; 100%3B" merge "$W/shards" -o "$W/m3/Combined.html" --ci-summary --publish-artifacts &
k ingest build "$W/a4" ingest "$W/cap/calls.ndjson" --tests "$W/cap/tests.ndjson" -o "$W/i1" &
k release-merge release "$W/a5" merge "$W/shards" -o "$W/m5/Combined.html" --ci-summary --publish-artifacts & wait
show() { tr -d '\000-\010\013-\037' | grep -a -v '^$\|diagnostic logs\|_diag\|^agent ' | cut -c1-260; }
dotnet "$A" "$B" "$W"/out/merge*.txt "$W/out/ingest.txt" 2>&1 | show; echo "== a classic release pipeline"; dotnet "$A" "$B" --release "$W/out/release-merge.txt" 2>&1 | show
grep -h WARNING "$W/out/release-merge.err"
