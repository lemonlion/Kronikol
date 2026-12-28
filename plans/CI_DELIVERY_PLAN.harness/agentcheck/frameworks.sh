#!/usr/bin/env bash
# frameworks.sh <the lane's artifacts> <work> <agentcheck.dll> <agent's bin> : what `dotnet test` prints for each framework under VSTest, green
# and red, with an Azure DevOps job's variables and R2's logger, handed to the agent's own code (plan section 5.3). <the lane's artifacts> is
# what Kronikol.Tests.RunEnd built its fixtures into, bin/Debug/net10.0/run-end-fixtures. Windows, from Git Bash; under a minute.
ART=$(cygpath -aw "${1:?artifacts}"); WORK=$(cygpath -au "${2:?work}"); DLL=$(cygpath -aw "${3:?agentcheck.dll}"); AGENT=$(cygpath -am "${4:?agent bin}")
FIX=$(cygpath -aw "$(cd "$(dirname "$0")/../../.." && pwd)/tests/Kronikol.Tests.RunEnd.Fixtures/VsTest")
export TF_BUILD=True BUILD_BUILDID=5000 SYSTEM_HOSTTYPE=build SYSTEM_JOBNAME=linux SYSTEM_PHASENAME=Smoke SYSTEM_STAGENAME=Staging SYSTEM_JOBATTEMPT=1
export RUN_END_SUMMARY=1 RUN_END_UPLOAD=1 KRONIKOL_HISTORY=off DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1; unset GITHUB_ACTIONS CI
one() { # <framework> <0|1>
  local name=$1-$([ $2 = 1 ] && echo red || echo green) D; D=$WORK/$name; rm -rf "$D"; mkdir -p "$D/_temp"
  (cd "$D" && AGENT_TEMPDIRECTORY=$(cygpath -w "$D/_temp") RUN_END_REPORTS=$(cygpath -w "$D/Reports") RUN_END_FAIL=$2 dotnet test "$FIX\\RunEnd.$1\\RunEnd.$1.csproj" --no-build --artifacts-path "$ART" --logger trx > "$WORK/$name.txt" 2>&1 < /dev/null; echo "$name: exit $?")
}
mkdir -p "$WORK"; for f in xUnit2 xUnit3 NUnit4 MSTest; do (one $f 0; one $f 1) & done; wait
cd "$WORK" && dotnet "$DLL" "$AGENT" {xUnit2,xUnit3,NUnit4,MSTest}-{green,red}.txt 2>&1 | tr -d '\000-\010\013-\037' | grep -a -v '^$\|diagnostic logs\|_diag\|^agent ' | cut -c1-260
