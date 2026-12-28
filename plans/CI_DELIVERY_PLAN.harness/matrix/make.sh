#!/usr/bin/env bash
# make.sh <work-folder> <sdk-version> <old|latest> [dotnet]
# Writes and builds one small test project per runner: a passing test, a test that fails when PROBE_FAIL=1, and a hook at
# the end of the run that writes to each stream (RunEnd.cs). x2 xUnit v2, x3 xUnit v3, nu NUnit 4, ms MSTest under VSTest;
# x3m, num, msm the same three and tu TUnit on Microsoft.Testing.Platform. "old" is what Kronikol's templates pin.
set -u
here="$(cd "$(dirname "$0")" && pwd)"; work=$1; sdk=$2; age=$3; dotnet=${4:-dotnet}
mkdir -p "$work"; echo "<Project />" > "$work/Directory.Build.props"; cp "$here/RunEnd.cs" "$here/Directory.Build.targets" "$here/measure.sh" "$work/"; mkdir -p "$work/logger"; cp "$here/logger/"*.cs* "$work/logger/"
if [ "$age" = old ]; then T=18.3.0 X2=2.9.3 XR2=2.8.2 X3=3.2.2 XR=3.1.5 N=4.6.0 NA=6.2.0 M=4.2.2 TU=1.53.0; else T=18.13.0 X2=2.9.3 XR2=4.0.2 X3=4.0.4 XR=4.0.2 N=4.6.1 NA=6.4.0 M=4.5.3 TU=1.95.10; fi
pkg() { printf '<PackageReference Include="%s" Version="%s" />' "$1" "$2"; }
proj() { mkdir -p "$work/$1"; cp "$here/$1/T.cs" "$work/$1/"; cat > "$work/$1/$1.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><IsPackable>false</IsPackable><IsTestProject>true</IsTestProject><NoWarn>\$(NoWarn);xUnit1000;CA1822;NUnit1028;TUnit0042</NoWarn>$2</PropertyGroup>
  <ItemGroup><Compile Include="../RunEnd.cs" />$3</ItemGroup>
</Project>
XML
}
exe='<OutputType>Exe</OutputType>'; sdkpkg=$(pkg Microsoft.NET.Test.Sdk $T)
nunit="$(pkg NUnit $N)$(pkg NUnit3TestAdapter $NA)"; mstest="$(pkg MSTest.TestFramework $M)$(pkg MSTest.TestAdapter $M)"
proj x2 '' "$sdkpkg$(pkg xunit $X2)$(pkg xunit.runner.visualstudio $XR2)"
# xunit.v3 4.x is a testing-platform app unless told otherwise, and dotnet test refuses one in VSTest mode (.NET 10 SDK and later)
proj x3 "$exe$([ "$age" = old ] || echo '<IsTestingPlatformApplication>false</IsTestingPlatformApplication>')" "$sdkpkg$(pkg xunit.v3 $X3)$(pkg xunit.runner.visualstudio $XR)"
proj nu '' "$sdkpkg$nunit"; proj ms '' "$sdkpkg$mstest"
proj x3m "$exe<UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>" "$(pkg xunit.v3 $X3)"
proj num "$exe<EnableNUnitRunner>true</EnableNUnitRunner>" "$nunit"; proj msm "$exe<EnableMSTestRunner>true</EnableMSTestRunner>" "$mstest"; proj tu "$exe" "$(pkg TUnit $TU)"
echo "{ \"sdk\": { \"version\": \"$sdk\" } }" > "$work/global.json"
for p in x3m num msm tu; do echo "{ \"sdk\": { \"version\": \"$sdk\" }, \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } }" > "$work/$p/global.json"; done
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 ProbeLogger=true
(cd "$work/logger" && "$dotnet" build -c Release -v q -nologo > build.txt 2>&1) || { echo "the logger did not build"; exit 1; }
b() { (cd "$work/$1" && "$dotnet" build -c Release -v q -nologo > build.txt 2>&1; echo "$1 built: exit $?"); }
b x2 & b x3 & b nu & b ms & wait; b x3m & b num & b msm & b tu & wait
