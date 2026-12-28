#!/bin/bash
# An SDK that was installed without the reference assemblies of frameworks the script does not use, as Arch Linux's is without ASP.NET Core's.
# packs.sh <an unpacked SDK, its version as its folder's name> <query.cs> <Kronikol.dll> <version> <work>: Windows, Git Bash. The packs are put back at the end.
sdk=$(cd "$1" && pwd); script=$2; engine=$3; version=$4; work=$5; v=$(basename "$sdk"); rm -rf "$work"; mkdir -p "$work/kept"; work=$(cd "$work" && pwd)
for p in Microsoft.AspNetCore.App.Ref Microsoft.WindowsDesktop.App.Ref; do [ -d "$sdk/packs/$p" ] && mv "$sdk/packs/$p" "$work/kept/"; done
trap 'mv "$work"/kept/* "$sdk/packs/" 2>/dev/null' EXIT
grep -v -E '^#:property (DisableTransitiveFrameworkReferenceDownloads|SdkAnalysisLevel)=' "$script" > "$work/without.cs"; cp "$script" "$work/with.cs"
run() { # run <form> <online|offline>
  at="$work/$1-$2"; mkdir -p "$at/Reports" "$at/packages/kronikol/$version/lib/net10.0"; cp "$engine" "$at/packages/kronikol/$version/lib/net10.0/Kronikol.dll"; cp "$work/$1.cs" "$at/Reports/query.cs"
  echo "{\"sdk\":{\"version\":\"$v\",\"rollForward\":\"disable\"}}" > "$at/global.json"; [ $2 = offline ] && export HTTPS_PROXY=http://127.0.0.1:9 HTTP_PROXY=http://127.0.0.1:9
  ( cd "$at/Reports" && DOTNET_ROOT="$(cygpath -w "$sdk")" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 MSBUILDDISABLENODEREUSE=1 NUGET_PACKAGES="$(cygpath -w "$at/packages")" NUGET_HTTP_CACHE_PATH="$(cygpath -w "$at/http")" "$sdk/dotnet.exe" run --file query.cs -- --describe > ../out 2> ../err ); code=$?
  echo "SDK $v, $1 the line, $2: exit $code, $(cat "$at/out" "$at/err" | grep -oE '(error|warning) [A-Z]+[0-9]+' | sort -u | tr '\n' ' ')fetched: $(ls "$at/packages" | grep -v '^kronikol$' | tr '\n' ' ')"; }
run without online & run without offline & run with offline & wait
