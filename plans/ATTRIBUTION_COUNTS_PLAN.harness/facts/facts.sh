#!/usr/bin/env bash
# Runs the compiled facts against a Kronikol.dll. usage: facts.sh <compiled facts folder> <work folder> <label> <Kronikol.dll> <log>
set -u
rm -rf "${2:?}/$3"; mkdir -p "$2"; cp -r "$1" "$2/$3"; cp "$4" "$2/$3/Kronikol.dll"
KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off "$2/$3/Kronikol.Tests.exe" -maxThreads 2 -noColor -nologo > "$5" 2>&1
echo "$3: $(grep -E 'Total:' "$5" | tail -1 | sed 's/^ *//')"
grep -E '\[FAIL\]' "$5" | sed 's/^ *//; s/Kronikol.Tests.Ingestion.AttributionCountsTests.//' | sort | sed 's/^/   red  /'
