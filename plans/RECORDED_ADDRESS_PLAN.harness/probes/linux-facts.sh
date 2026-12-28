#!/bin/bash
# The address facts on Linux, under the runtime of a Microsoft SDK image: linux-facts.sh <tree> <work folder> <10.0|11.0>
# Run where podman or docker is ($ENGINE). The tree's core test project must be built (Debug). It packs only what the facts read, as mounting
# the build folder means thousands of small reads. The image has no Python, so the facts of query.py skip there.
set -e
TREE="$1"; W="$2"; V="$3"; ENGINE="${ENGINE:-podman}"
mkdir -p "$W"; BIN=tests/Kronikol.Tests/bin/Debug/net10.0
[ -f "$W/facts.tgz" ] || (cd "$TREE" && tar czf "$W/facts.tgz" --exclude="$BIN/Reports" --exclude="$BIN/??" --exclude="$BIN/zh-*" --exclude="$BIN/pt-BR" \
  "$BIN" Kronikol.sln templates src/Kronikol/Query src/Kronikol/Ingestion src/Kronikol/Reports/Merge src/Kronikol.Extensions.Otlp/MappedSpan.cs)
$ENGINE run --rm -v "$W":/w:ro -e DOTNET_ROLL_FORWARD=Major mcr.microsoft.com/dotnet/sdk:$V sh -c "
  dotnet --list-runtimes | grep NETCore.App | tail -1
  mkdir /r && cd /r && tar xzf /w/facts.tgz && cd $BIN
  dotnet Kronikol.Tests.dll -class Kronikol.Tests.Tracking.RecordedAddressTests" | tee "$W/facts-$V.txt" | grep -E 'NETCore.App|FAIL|Total:'
