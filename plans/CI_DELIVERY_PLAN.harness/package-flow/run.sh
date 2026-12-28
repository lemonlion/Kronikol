#!/usr/bin/env bash
# run.sh <work-folder> <Kronikol.TestLogger.dll> : does a package's targets file reach a test project that references only
# another package depending on it, as Kronikol reaches one through Kronikol.xUnit3? Flow.Core carries the logger and the
# targets, Flow.Adapter depends on it, and the consumer references Flow.Adapter alone.
set -u; F=$1 DLL=$2; mkdir -p "$F/core" "$F/adapter" "$F/feed" "$F/consumer"; echo '<Project />' > "$F/Directory.Build.props"; echo '<Project />' > "$F/Directory.Build.targets"
cat > "$F/core/Core.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><PackageId>Flow.Core</PackageId><Version>1.0.0</Version><GeneratePackageOnBuild>true</GeneratePackageOnBuild><PackageOutputPath>../feed</PackageOutputPath><ImplicitUsings>enable</ImplicitUsings><NoWarn>NU5100;NU5128;NU5129</NoWarn></PropertyGroup>
<ItemGroup><None Include="Flow.Core.targets" Pack="true" PackagePath="build/;buildTransitive/" /><None Include="$DLL" Pack="true" PackagePath="tasks/netstandard2.0/" /></ItemGroup></Project>
XML
cat > "$F/core/Flow.Core.targets" <<'XML'
<Project>
  <ItemGroup Condition="'$(IsTestProject)' == 'true'"><None Include="$(MSBuildThisFileDirectory)../tasks/netstandard2.0/Kronikol.TestLogger.dll" Link="Kronikol.TestLogger.dll" CopyToOutputDirectory="PreserveNewest" Visible="false" Pack="false" /></ItemGroup>
  <Target Name="FlowRegister" BeforeTargets="VSTest" Condition="'$(IsTestProject)' == 'true' And ('$(TF_BUILD)' != '' Or '$(GITHUB_ACTIONS)' != '')"><PropertyGroup><VSTestLogger>$(VSTestLogger);kronikol</VSTestLogger></PropertyGroup></Target>
</Project>
XML
echo 'namespace Flow; public static class RunEnd { public static void Say(string line) { if (Environment.GetEnvironmentVariable("KRONIKOL_RUN_END") is { Length: > 0 } f && Directory.Exists(f)) File.WriteAllText(Path.Combine(f, Guid.NewGuid().ToString("N")), line + "\n"); else Console.WriteLine(line); } }' > "$F/core/RunEnd.cs"
echo '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><PackageId>Flow.Adapter</PackageId><Version>1.0.0</Version><GeneratePackageOnBuild>true</GeneratePackageOnBuild><PackageOutputPath>../feed</PackageOutputPath></PropertyGroup><ItemGroup><ProjectReference Include="../core/Core.csproj" /></ItemGroup></Project>' > "$F/adapter/Adapter.csproj"
echo '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><IsTestProject>true</IsTestProject><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><PackageReference Include="Flow.Adapter" Version="1.0.0" /><PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.3.0" /><PackageReference Include="xunit.v3" Version="3.2.2" /><PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" /></ItemGroup></Project>' > "$F/consumer/consumer.csproj"
printf '%s\n' 'using Xunit; [assembly: AssemblyFixture(typeof(Run))]' 'public sealed class Run : IDisposable { public void Dispose() => Flow.RunEnd.Say("##vso[task.debug]flow delivered"); }' 'public class T { [Fact] public void Ok() => Assert.False(Environment.GetEnvironmentVariable("PROBE_FAIL") == "1"); }' > "$F/consumer/T.cs"
W=$(cygpath -w "$F" 2>/dev/null || echo "$F"); G=$(cygpath -w ~/.nuget/packages 2>/dev/null || echo ~/.nuget/packages); S=$([ "$W" = "$F" ] && echo / || echo '\')
echo "<configuration><packageSources><clear /><add key=\"feed\" value=\"$W${S}feed\" /><add key=\"nuget\" value=\"https://api.nuget.org/v3/index.json\" /></packageSources><config><add key=\"globalPackagesFolder\" value=\"$W${S}pkgs\" /></config><fallbackPackageFolders><add key=\"g\" value=\"$G\" /></fallbackPackageFolders></configuration>" > "$F/nuget.config"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1; (cd "$F/adapter" && dotnet build -c Release -v q -nologo > ../build.txt 2>&1) || { echo "the packages did not build"; exit 1; }
unzip -p "$F/feed/Flow.Adapter.1.0.0.nupkg" Flow.Adapter.nuspec | grep -o '<dependency .*/>'
cd "$F/consumer"; for ci in "" True; do for f in 0 1; do echo "TF_BUILD='$ci', $([ $f = 0 ] && echo green || echo red): $(env TF_BUILD=$ci PROBE_FAIL=$f dotnet test -c Release < /dev/null 2>&1 | grep -c 'flow delivered') line delivered"; done; done
