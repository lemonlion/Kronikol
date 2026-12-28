#!/bin/sh
# In a container that shares the agent's work folder as /__w, as a container job does: the merge and the ingest hand over files there
set -u; export KRONIKOL_HISTORY=off TF_BUILD=True BUILD_BUILDID=5000 SYSTEM_HOSTTYPE=build SYSTEM_STAGENAME=__default SYSTEM_PHASENAME=Smoke SYSTEM_JOBNAME=__default SYSTEM_JOBID=j1 AGENT_TEMPDIRECTORY=/__w/_temp
mkdir -p /__w/_temp /__w/out
dotnet /tool/Kronikol.Tool.dll merge /in/shards -o /__w/m/Combined.html --ci-summary --publish-artifacts > /__w/out/c-merge.txt 2> /__w/out/c-merge.err; echo "container merge: exit $?"
dotnet /tool/Kronikol.Tool.dll ingest /in/cap/calls.ndjson --tests /in/cap/tests.ndjson -o /__w/i > /__w/out/c-ingest.txt 2> /__w/out/c-ingest.err; echo "container ingest: exit $?"
# a container of the pipeline's own, given the folder and not the agent's SYSTEM_ variables
env -u SYSTEM_HOSTTYPE -u SYSTEM_PHASENAME -u SYSTEM_JOBNAME dotnet /tool/Kronikol.Tool.dll merge /in/shards -o /__w/n/Combined.html --ci-summary --publish-artifacts > /__w/out/c-partly.txt 2> /__w/out/c-partly.err; echo "partly told: exit $?, $(grep -c 'vso\[' /__w/out/c-partly.txt) command(s)"; cat /__w/out/c-partly.err
grep -h 'vso\[' /__w/out/c-merge.txt
