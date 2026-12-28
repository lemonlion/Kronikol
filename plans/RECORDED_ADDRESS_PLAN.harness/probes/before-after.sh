#!/bin/bash
# What each verb prints for the fixture's addresses. Run from the folder holding es/ (end-space.cs's output) and led.jsonl
# (both runs folded with `kronikol history record`):
#   TAG=before bash before-after.sh <tool-5.35.2>/kronikol.exe > before.txt
#   TAG=after  bash before-after.sh dotnet <prototype build>/Kronikol.Tool.dll > after.txt
export MSYS_NO_PATHCONV=1   # Git Bash rewrites an argument such as /foo%20/bar into a Windows path
O=es/run/old; N=es/run/new
say() { echo; echo "\$ kronikol query $*"; "${K[@]}" query "$@" 2>&1 | grep -v "mergeable-format report\|^$"; }
K=("$@")
say interactions $N s0
say interactions $N s1
say interactions $N --group-by method,path
say interactions $N s1 --group-by route
say http $N s1/i0
say grep $N orders/foo --in uris
say interactions $N --grep "/foo%20/bar"
say interactions $N --grep "/orders/foo%20"
say compare $N s5 s4
say diff $O $N --body s1/i1
say diff $O $N --body s2/i1
say history $N s6 --history led.jsonl
echo; echo "\$ kronikol ingest calls.ndjson, then query interactions s1 and its diagram"
rm -rf es/ing-$TAG; "${K[@]}" ingest es/feed/new/calls.ndjson -o es/ing-$TAG > /dev/null 2>&1
"${K[@]}" query interactions es/ing-$TAG s1 | cut -c1-110
"${K[@]}" query diagram es/ing-$TAG s1/d0 --out es/ing-$TAG.puml > /dev/null; grep GET es/ing-$TAG.puml
