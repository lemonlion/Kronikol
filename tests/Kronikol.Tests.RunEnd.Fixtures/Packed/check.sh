#!/usr/bin/env bash
# check.sh <new folder> : what a consumer of the packages gets (plans/CI_DELIVERY_PLAN.md, T22).
#
# The other fixtures import Kronikol's targets from the source tree. This one packs Kronikol and its xUnit v3 adapter into a
# feed, builds the xUnit v3 fixture's suite on the adapter alone, and tests it on what it takes for an Azure DevOps agent. The
# logger and its targets have to come through the adapter's dependency, and the summary's section and the reports' upload have
# to be in what `dotnet test` prints. A mistake in the packed targets stops every consumer's build, so this is run for real.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../../.." && pwd); work=$1; version=0.0.1-packed
[ -e "$work" ] && { echo "$work is there already"; exit 2; }
mkdir -p "$work/feed" "$work/suite" "$work/agent/_temp"
native() { cygpath -w "$1" 2>/dev/null || echo "$1"; }
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# Building the adapter builds Kronikol for it and packs the adapter alone.
{ dotnet build "$(native "$root/src/Kronikol.xUnit3")" -c Release -v q -nologo -p:Version=$version -p:PackageOutputPath="$(native "$work/feed")" &&
  dotnet pack "$(native "$root/src/Kronikol")" -c Release --no-build -v q -nologo -p:Version=$version -o "$(native "$work/feed")"; } > "$work/pack.txt" 2>&1 || { tail -n 20 "$work/pack.txt"; exit 1; }
ls "$work/feed"

# Nothing above the suite is this repository's, and what it restores stays out of the machine's cache.
echo '<Project />' > "$work/Directory.Build.props"; echo '<Project />' > "$work/Directory.Build.targets"
cat > "$work/nuget.config" <<XML
<configuration>
  <packageSources><clear /><add key="feed" value="$(native "$work/feed")" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
  <config><add key="globalPackagesFolder" value="$(native "$work/packages")" /></config>
</configuration>
XML
cat > "$work/suite/Shop.Tests.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsTestProject>true</IsTestProject>
    <!-- A package missing from the feed is an old one from nuget.org otherwise, and a warning. -->
    <WarningsAsErrors>NU1603</WarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Kronikol.xUnit3" Version="$version" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.5.1" />
    <PackageReference Include="xunit.v3" Version="3.2.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" />
  </ItemGroup>
</Project>
XML
cp "$here/../VsTest/RunEnd.xUnit3/Orders.cs" "$here/../Shared/Probe.cs" "$work/suite/"

# One command, as a pipeline's step is: it restores, builds and tests.
cd "$work/suite"
code=0
env -u GITHUB_ACTIONS -u KronikolTestLogger TF_BUILD=True BUILD_BUILDID=5000 SYSTEM_HOSTTYPE=build SYSTEM_PHASENAME=Smoke AGENT_TEMPDIRECTORY="$(native "$work/agent/_temp")" \
  KRONIKOL_HISTORY=off RUN_END_FAIL=1 RUN_END_SUMMARY=1 RUN_END_UPLOAD=1 \
  dotnet test -c Release > "$work/output.txt" 2>&1 < /dev/null || code=$?
tr -d '\r' < "$work/output.txt" > "$work/output.lf"

fail() { echo "::error::$1"; cat "$work/output.lf"; exit 1; }
[ $code = 1 ] || fail "dotnet test ended with $code, where one of the two tests fails"
grep -q 'Failed:     1, Passed:     1' "$work/output.lf" || fail "the suite's two tests did not run"
sections=$(grep -c '^##vso\[task\.addattachment type=Distributedtask\.Core\.Summary;name=Kronikol - Shop\.Tests net10\.0 - Smoke\]' "$work/output.lf" || true)
uploads=$(grep -c '^##vso\[artifact\.upload containerfolder=TestReports-Shop\.Tests-net10\.0-Smoke;artifactname=TestReports-Shop\.Tests-net10\.0-Smoke\]' "$work/output.lf" || true)
[ "$sections" = 1 ] && [ "$uploads" = 1 ] || fail "dotnet test printed $sections summary sections and $uploads uploads, not one of each"
reports=$(sed -n 's/^##vso\[artifact\.upload [^]]*\]//p' "$work/output.lf" | tr '\\' '/')
[ -f "$reports/TestRunReport.html" ] || fail "the upload names $reports, which holds no report"
echo "the packed logger delivered: $(grep -c '^##vso\[' "$work/output.lf") commands from a suite that references Kronikol.xUnit3 alone"
