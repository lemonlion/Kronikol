#!/usr/bin/env bash
# consoles.sh <the lane's artifacts> <work> : R2's logger in each VSTest console a pipeline can start, and in the ways of starting one
# that the lane does not try (plan sections 5.2, 5.3, 5.7). <the lane's artifacts> is what Kronikol.Tests.RunEnd built its fixtures
# into, bin/Debug/net10.0/run-end-fixtures. One line each: the exit code, what was delivered, how many tests passed, and how many of the
# logger's folders were left in the temp folder. Another SDK: SDK=11.0.101 DOTNET=/c/sdk11/dotnet.exe DOTNET_ROLL_FORWARD=Major. Windows, from Git Bash; two to three minutes.
ART=$(cygpath -aw "${1:?artifacts}"); WORK=$(cygpath -au "${2:?work}"); SDK=${SDK:-10.0.405}; DOTNET=${DOTNET:-/c/Program Files/dotnet/dotnet.exe}; HERE=$(cd "$(dirname "$0")/../../.." && pwd); FIX=$(cygpath -w "$HERE/tests/Kronikol.Tests.RunEnd.Fixtures/VsTest")
VS="/c/Program Files/Microsoft Visual Studio"; TW=Community/Common7/IDE/CommonExtensions/Microsoft/TestWindow/vstest.console.exe
export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*' TF_BUILD=True BUILD_BUILDID=5000 SYSTEM_HOSTTYPE=build SYSTEM_JOBNAME=__default SYSTEM_PHASENAME=Job SYSTEM_STAGENAME=__default SYSTEM_JOBATTEMPT=1
export RUN_END_REPORTS_EACH=1 RUN_END_FAIL=0 RUN_END_SUMMARY=1 RUN_END_UPLOAD=1 KRONIKOL_HISTORY=off DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1; unset GITHUB_ACTIONS CI
run() { # <name> <console> <args...>
  local name=$1 con=$2 D=$WORK/$1 c; shift 2; rm -rf "$D"; mkdir -p "$D/_temp" "$D/tmp"
  case $con in
    sdk) c=("$DOTNET" "$(cygpath -w "$(dirname "$DOTNET")/sdk/$SDK/vstest.console.dll")");; vs2022) c=("$VS/2022/$TW");; vs18) c=("$VS/18/$TW");; dotnet) c=("$DOTNET");;
  esac
  (cd "$D" && AGENT_TEMPDIRECTORY=$(cygpath -w "$D/_temp") TMP=$(cygpath -w "$D/tmp") TEMP=$(cygpath -w "$D/tmp") RUN_END_REPORTS=$(cygpath -w "$D/Reports") timeout 170 "${c[@]}" "$@" > out.txt 2>&1 < /dev/null; echo $? > code)
  echo "$name: exit $(cat "$D/code"), $(grep -c '^##vso\[task.add' "$D/out.txt") sections, $(grep -c '^##vso\[artifact.up' "$D/out.txt") uploads, passed $(grep -oE '(Passed|succeeded): *(.\[m)?[0-9]+' "$D/out.txt" | tr -dc '0-9\n' | tr '\n' ' '), folders left $(ls "$D/tmp" | grep -c kronikol-run-end)$(grep -h -m1 -iE 'could not find|skipping source|not valid|MTP0001' "$D/out.txt" | sed -E 's/^/ | /; s/C:.*\\//' | cut -c1-120)"
}
N="$ART\\bin\\RunEnd.NUnit4\\debug\\RunEnd.NUnit4.dll"; X="$ART\\bin\\RunEnd.xUnit2\\debug\\RunEnd.xUnit2.dll"; L="$ART\\bin\\RunEnd.NUnit4\\debug\\Kronikol.TestLogger.dll"
P=(test "$FIX\\RunEnd.NUnit4\\RunEnd.NUnit4.csproj" --no-build --artifacts-path "$ART"); mkdir -p "$WORK"; S=$(cygpath -w "$WORK")
settings() { printf '<RunSettings><RunConfiguration>%s</RunConfiguration></RunSettings>' "$2" > "$WORK/$1.runsettings"; }
settings design '<DesignMode>true</DesignMode>'; settings nodesign '<DesignMode>false</DesignMode>'
( run sdk-slash sdk "$N" /logger:kronikol; run sdk-colon sdk "$N" --logger:kronikol; run sdk-blank sdk "$N" --logger kronikol; run sdk-two-assemblies sdk "$N" "$X" --logger:kronikol; run sdk-chosen-tests sdk "$N" --Tests:Places_an_order --logger:kronikol ) > "$WORK/1" &
( run vs2022-slash vs2022 "$N" /logger:kronikol; run vs2022-colon vs2022 "$N" --logger:kronikol; run vs18-slash vs18 "$N" /logger:kronikol; run vs18-colon vs18 "$N" --logger:kronikol; run vs2022-logger-as-a-source vs2022 "$N" "$L" /logger:kronikol; run vs18-logger-as-a-source vs18 "$L" "$N" /logger:kronikol ) > "$WORK/2" &
( run project dotnet "${P[@]}"; run project-listing dotnet "${P[@]}" --list-tests; run project-no-match dotnet "${P[@]}" --filter "FullyQualifiedName~Nothing"; run project-blame dotnet "${P[@]}" --blame; run project-coverage dotnet "${P[@]}" --collect "Code Coverage"; run project-msbuild-output dotnet "${P[@]}" -p:VsTestUseMSBuildOutput=true --tl:on ) > "$WORK/3" &
( run assembly-colon dotnet test "$N" --logger:kronikol; run assembly-listing dotnet test "$N" --logger:kronikol --list-tests; run design-named dotnet test "$N" --logger:kronikol --settings "$S\\design.runsettings"; run design-named-by-argument dotnet test "$N" --logger:kronikol -- RunConfiguration.DesignMode=true; run design-false-named dotnet test "$N" --logger:kronikol --settings "$S\\nodesign.runsettings"; run design-project dotnet "${P[@]}" --settings "$S\\design.runsettings"; run folder-as-settings dotnet "${P[@]}" --settings "$S" ) > "$WORK/4" &
settings adapters '<TestAdaptersPaths>.</TestAdaptersPaths>'; settings adapters2 "<TestAdaptersPaths>$(cygpath -w "$WORK")\\nothing</TestAdaptersPaths>"; mkdir -p "$WORK/nothing"
( run adapter-path-here dotnet "${P[@]}" --test-adapter-path .; run adapter-path-here-and-trx dotnet "${P[@]}" --test-adapter-path:. --logger:trx; run adapter-path-elsewhere dotnet "${P[@]}" --test-adapter-path "$S\\nothing"; run adapter-paths-in-settings dotnet "${P[@]}" --settings "$S\\adapters.runsettings"; run adapter-paths-elsewhere-in-settings dotnet "${P[@]}" --settings "$S\\adapters2.runsettings"; run assembly-adapter-path dotnet test "$N" --logger:kronikol --test-adapter-path "$S\\nothing" ) > "$WORK/5" &
wait; cat "$WORK"/[1-5]
