#!/usr/bin/env bash
# cases.sh <agentcheck.dll> <agent-bin> <work-folder> : the hand-made lines of plan section 2.3, through the real agent.
set -u; E=$1 B=$2 W=$3; C="$W/cases"; mkdir -p "$C" "$W/work/reports" "$W/work/_temp"; echo "# a" > "$W/work/reports/CiSummary.md"; echo "# b" > "$W/work/_temp/named.md"
c() { printf '%s\n' "${@:2}" > "$C/$1.txt"; }
c 01-summary-file-missing "##vso[task.uploadsummary]$W/work/reports/Gone.md"
c 02-artifact-file-missing "##vso[artifact.upload containerfolder=TestReports;artifactname=TestReports]$W/work/reports/Gone.html"
c 03-container-temp-folder "##vso[task.uploadsummary]/tmp/ci-summary-0123.md"
c 04-container-work-folder "##vso[task.uploadsummary]/__w/reports/CiSummary.md"
c 05-two-projects-one-name "##vso[task.uploadsummary]$W/work/reports/CiSummary.md" "##vso[task.uploadsummary]$W/work/reports/CiSummary.md"
c 06-named-section "##vso[task.addattachment type=Distributedtask.Core.Summary;name=Kronikol - Shop.Tests]$W/work/_temp/named.md"
c 07-name-with-colon "##vso[task.addattachment type=Distributedtask.Core.Summary;name=Kronikol a:b]$W/work/reports/CiSummary.md"
c 08-artifact-name-with-bracket "##vso[artifact.upload containerfolder=Shop];artifactname=Shop]]$W/work/reports/CiSummary.md"
c 09-artifact-name-escaped "##vso[artifact.upload containerfolder=Shop%5D;artifactname=Shop%5D]$W/work/reports/CiSummary.md"
c 10-a-whole-folder "##vso[artifact.upload containerfolder=TestReports;artifactname=TestReports]$W/work/reports"
show() { tr -d '\000-\010\013-\037' | grep -a -v '^$\|diagnostic logs\|_diag\|^agent ' | cut -c1-300; }
echo "== on the host"; dotnet "$E" "$B" "$C"/0[125678]*.txt "$C"/09*.txt "$C"/10*.txt 2>&1 | show
echo "== a container job, whose work folder is /__w"; dotnet "$E" "$B" --container "$W/work=/__w" "$C"/03*.txt "$C"/04*.txt 2>&1 | show
echo "== a classic release pipeline"; dotnet "$E" "$B" --release "$C"/10*.txt "$C"/06*.txt 2>&1 | show
echo "== a step in restricted mode"; dotnet "$E" "$B" --restricted "$C"/10*.txt "$C"/06*.txt 2>&1 | show
