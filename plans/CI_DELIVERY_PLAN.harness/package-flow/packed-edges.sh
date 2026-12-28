#!/usr/bin/env bash
# packed-edges.sh <the folder tests/Kronikol.Tests.RunEnd.Fixtures/Packed/check.sh made> : the packed logger in the awkward ways a
# consumer could meet it (plan section 5.3). One line each: the exit code, what was delivered and how many tests passed.
W=${1:?the folder check.sh made}; cd "$W"; export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 KRONIKOL_HISTORY=off TF_BUILD=True BUILD_BUILDID=5000 SYSTEM_HOSTTYPE=build RUN_END_SUMMARY=1 RUN_END_UPLOAD=1 RUN_END_FAIL=0
unset GITHUB_ACTIONS
n() { cygpath -w "$1"; }
r() { name=$1; shift; mkdir -p "$W/edge/$name/_temp"; AGENT_TEMPDIRECTORY="$(n $W/edge/$name/_temp)" "$@" > "$W/edge/$name.txt" 2>&1 < /dev/null; code=$?; echo "$name: exit $code, $(grep -c '^##vso\[task.add' "$W/edge/$name.txt") sections, $(grep -c '^##vso\[artifact.up' "$W/edge/$name.txt") uploads, $(grep -o 'Passed: *[0-9]*' "$W/edge/$name.txt" | tr '\n' ' ')"; grep -h -i "error\|could not find\|MTP0001" "$W/edge/$name.txt" | cut -c1-200 | sort -u | head -3; }
mkdir -p edge
# named by hand where the targets name it too
r named-twice dotnet test suite -c Release --no-build --logger:kronikol
# a settings file with loggers of its own
echo '<RunSettings><LoggerRunSettings><Loggers><Logger friendlyName="trx" enabled="True" /></Loggers></LoggerRunSettings></RunSettings>' > edge/trx.runsettings
r settings-loggers dotnet test suite -c Release --no-build --settings "$(n $W/edge/trx.runsettings)"
# by the assembly, with no project
r by-assembly dotnet test suite/bin/Release/net10.0/Shop.Tests.dll --logger:kronikol
r by-assembly-unnamed dotnet test suite/bin/Release/net10.0/Shop.Tests.dll
# off by the property, as a pipeline's variable gives it: upper case
r off env KRONIKOLTESTLOGGER=false dotnet test suite -c Release --no-build
# a second test project that refers to the first, published together and apart
mkdir -p second && sed 's#</Project>#  <ItemGroup><ProjectReference Include="../suite/Shop.Tests.csproj" /></ItemGroup>\n</Project>#' suite/Shop.Tests.csproj > second/Pay.Tests.csproj && cp suite/Probe.cs second/ && sed 's/class Orders/class Payments/; s/Places_an_order/Pays/' suite/Orders.cs > second/Payments.cs
r publish-two dotnet publish second -c Release -o "$(n $W/edge/published)" -p:GenerateProgramFile=false
ls edge/published 2>/dev/null | grep -i "TestLogger\|Tests.dll"
r a-project-on-another dotnet test second -c Release
# two frameworks in one project, which VSTest runs beside each other
mkdir -p twice && sed 's#<TargetFramework>net10.0</TargetFramework>#<TargetFrameworks>net10.0;net10.0-windows</TargetFrameworks>#' suite/Shop.Tests.csproj > twice/Twice.Tests.csproj && cp suite/*.cs twice/
r two-frameworks dotnet test twice -c Release
grep -ho 'artifactname=[^]]*' edge/two-frameworks.txt | sort
# Microsoft.Testing.Platform started by MSBuild, whose 1.9.1 warns about a VSTest logger, with warnings as errors
r platform-through-msbuild dotnet test suite -c Release -p:TestingPlatformDotnetTestSupport=true -p:UseMicrosoftTestingPlatformRunner=true -warnaserror
