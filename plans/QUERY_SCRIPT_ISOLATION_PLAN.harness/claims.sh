#!/bin/bash
# The issue's own statements, one by one, on Linux: claims.sh (in a .NET SDK container; /tool holds the script's forms, /answer the answer)
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
feeds() { printf '<configuration><packageSources><clear />'; i=0; for u in "$@"; do i=$((i+1)); printf '<add key="f%s" value="%s" />' $i "$u"; done; printf '</packageSources></configuration>\n'; }
ORG=https://api.nuget.org/v3/index.json; PUB=https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json
lay() { rm -rf "/r/$1"; mkdir -p "/r/$1/Reports" /r/local; cp /tool/now.cs "/r/$1/Reports/query.cs"
  echo '<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>' > "/r/$1/Directory.Packages.props"; }
line() { sed -i "s/^#:property NuGetAudit=false\$/&\n#:property $2/" "/r/$1/Reports/query.cs"; }
say() { name=$1; what=$2; shift 2; ( cd "/r/$name/Reports" && "$@" > /r/out 2> /r/err ); code=$?
  same=no; cmp -s /r/out /answer && same=yes
  printf '%-58s exit %s  NU1507 on stdout x%s  bytes on stderr %s  the answer alone: %s\n' "$what" $code "$(grep -c NU1507 /r/out)" "$(stat -c %s /r/err)" $same; }
run() { say "$1" "$2" dotnet run --file query.cs -- --describe; }
echo "SDK $(dotnet --version)"
lay a; feeds $ORG $PUB > /r/a/nuget.config; run a 'two feeds'; run a 'two feeds, second run'
lay b; feeds $ORG /r/local > /r/b/nuget.config; run b 'the second feed a local folder'
lay c; feeds $ORG $PUB > /r/c/nuget.config; line c 'ManagePackageVersionsCentrally=false'; run c 'ManagePackageVersionsCentrally=false'
lay d; feeds $ORG $PUB > /r/d/nuget.config; line d 'NoWarn=NU1507'; run d 'NoWarn=NU1507'
lay e; feeds $ORG $PUB > /r/e/nuget.config; line e 'ImportDirectoryPackagesProps=false'; run e 'ImportDirectoryPackagesProps=false'
lay f; feeds $ORG $PUB > /r/f/nuget.config; say f 'dotnet run -v q' dotnet run -v q --file query.cs -- --describe
lay g; feeds $ORG $PUB > /r/g/nuget.config; ( cd /r/g/Reports; dotnet build query.cs > /dev/null 2>&1 ); say g "the issue's workaround: build, then run --no-build" dotnet run --no-build --file query.cs -- --describe
lay h; feeds $ORG $PUB > /r/h/nuget.config; say h 'the switches on the command line instead' dotnet run --file query.cs -p:ImportDirectoryBuildProps=false -p:ImportDirectoryPackagesProps=false -- --describe
lay i; feeds $ORG $PUB > /r/i/nuget.config; cp /tool/beside.props /r/i/Reports/Directory.Build.props; run i 'the file beside it'
