#!/bin/bash
# "No network" where the repository gives every project a package: offline.sh (in a container started with --network none and no packages)
# The engine is the run's own copy, as for a .NET 10 test project; the packages the repository names are not on this machine.
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
org='<configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>'
cpm='<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup>%s</ItemGroup></Project>\n'
lay() { rm -rf /n; mkdir -p /n/Reports; echo "$org" > /n/nuget.config; cp /engine/Kronikol.dll /n/Kronikol.dll; cp /tool/own.cs /n/Reports/query.cs; }
try() { for form in now beside; do lay; "$2"; [ $form = beside ] && cp /tool/beside.props /n/Reports/Directory.Build.props
  ( cd /n/Reports && timeout 100 dotnet run --file query.cs -- --describe > /tmp/o 2> /tmp/e ); code=$?; same=no; cmp -s /tmp/o /answer && same=yes
  printf '%-46s %-7s exit %s  the answer alone: %s  %s\n' "$1" $form $code $same "$(grep -oE '(error|warning) [A-Z]+[0-9]+' /tmp/o | sort | uniq -c | tr -s ' ' | tr '\n' ' ')"; done; }
nothing() { :; }
global() { printf "$cpm" '<GlobalPackageReference Include="StyleCop.Analyzers" Version="1.1.118" />' > /n/Directory.Packages.props; }
analyzer() { echo '<Project><ItemGroup><PackageReference Include="StyleCop.Analyzers" Version="1.1.118" /></ItemGroup></Project>' > /n/Directory.Build.props; }
try 'no settings' nothing; try 'an analyzer for every project' analyzer; try 'a GlobalPackageReference' global
