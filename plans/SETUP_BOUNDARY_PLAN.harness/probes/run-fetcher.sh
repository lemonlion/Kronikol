#!/bin/bash
# usage: bash run-fetcher.sh <work dir> <results dir> <version> ...   (each version at the same time)
here=$(cd "$(dirname "$0")" && pwd); work=$1; out=$2; shift 2; mkdir -p "$out"
for v in "$@"; do (
  d="$work/fetcher-$v"; rm -rf "$d"; mkdir -p "$d"; cp -r "$here/fetcher" "$here"/Directory.* "$d"/; cd "$d/fetcher" || exit
  { dotnet run -p:KronikolVersion=$v -p:NuGetAudit=false 2>&1; echo "# restored $(grep -o '"Kronikol/[0-9][^"]*"' obj/project.assets.json | head -1)"; } > "$out/fetcher-$v.txt"
) & done; wait
for v in "$@"; do echo "== $v"; cut -c1-180 "$out/fetcher-$v.txt"; done
