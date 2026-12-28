#!/usr/bin/env bash
# through-msbuild.sh <work-folder> <sdk-version> <framework> [dotnet]
# A Microsoft.Testing.Platform program can be run by the platform's MSBuild task (TestingPlatformDotnetTestSupport): the only way
# before the .NET 10 SDK, and on it still one for a platform before 2, which has no refusal. The task starts the program with
# `--internal-msbuild-node <pipe>` and, unless TestingPlatformCaptureOutput is off, puts what it prints in a log file. Which
# run-end lines reach the caller then? The lines are RunEnd.cs's, as in the matrix. TUnit's package turns the capture off.
set -u
here="$(cd "$(dirname "$0")" && pwd)"; work=$1; sdk=$2; tfm=$3; dotnet=${4:-dotnet}
mkdir -p "$work"; echo "<Project />" > "$work/Directory.Build.props"; echo "<Project />" > "$work/Directory.Build.targets"; cp "$here/RunEnd.cs" "$here/measure.sh" "$work/"
echo "{ \"sdk\": { \"version\": \"$sdk\" } }" > "$work/global.json"
export M="$work" OUT="$work/out" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1; mkdir -p "$OUT"
one() { p=$1; mkdir -p "$work/$p"; { cat "$here/$p/T.cs"; echo 'static class Args { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Note() { if (System.Environment.GetEnvironmentVariable("PROBE_MARKER") is { Length: > 0 } m) System.IO.File.WriteAllText(m + ".args", string.Join(" ", System.Environment.GetCommandLineArgs()[1..])); } }'; } > "$work/$p/T.cs"
  cat > "$work/$p/$p.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>$tfm</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><IsPackable>false</IsPackable><IsTestProject>true</IsTestProject><OutputType>Exe</OutputType><NoWarn>\$(NoWarn);xUnit1000;CA1822;TUnit0042;CA2255</NoWarn><TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>$2</PropertyGroup>
  <ItemGroup><Compile Include="../RunEnd.cs" />$3</ItemGroup>
</Project>
XML
  (cd "$work/$p" && "$dotnet" build -c Release -v q -nologo > build.txt 2>&1) || { echo "$p on $sdk did not build"; tail -3 "$work/$p/build.txt"; return; }
  for f in 0 1; do bash "$work/measure.sh" $p "$sdk" $f -- "$dotnet" test -c Release --no-build; bash "$work/measure.sh" $p "$sdk,uncaptured" $f -- "$dotnet" test -c Release --no-build -p:TestingPlatformCaptureOutput=false; done
  echo "     started with: $(sed 's/\(testingplatform.pipe\|pipe\)[^ ]*/<pipe>/' "$OUT/$p.$sdk.1.marker.args")"; }
one tu '' '<PackageReference Include="TUnit" Version="1.53.0" />' &
one x3m '<UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>' '<PackageReference Include="xunit.v3" Version="3.2.2" />' & wait
