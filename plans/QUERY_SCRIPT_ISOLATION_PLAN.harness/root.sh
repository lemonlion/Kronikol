#!/bin/bash
# The file in a filesystem's root, a container's /, where the folder above it is itself: root.sh (in a container, the forms of the file in /tool/<form>.props)
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
mkdir -p /p /s; echo '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Library</OutputType></PropertyGroup></Project>' > /p/p.csproj; echo 'public class C { }' > /p/c.cs
printf '#:property PublishAot=false\nSystem.Console.WriteLine("answer");\n' > /query.cs; printf '#:property PublishAot=false\nSystem.Console.WriteLine("theirs");\n' > /s/app.cs
for t in none ${@:-beside}; do
  rm -rf /Directory.Build.props /p/obj /p/bin; [ $t = none ] || cp /tool/$t.props /Directory.Build.props
  out=$(cd /p && dotnet build p.csproj -v m 2>&1); echo "$t: a project below /: exit $?, $(grep -c 'warning' <<< "$out") warning lines $(grep -oE 'MSB[0-9]+' <<< "$out" | sort | uniq -c | tr '\n' ' ')"
  rm -rf /root/.local/share/dotnet/runfile; echo "$t: the script in /: $(cd / && dotnet run --file /query.cs 2>&1 | tr '\n' '|')"; echo "$t: a script below /: $(cd /s && dotnet run --file app.cs 2>&1 | tr '\n' '|')"
done
