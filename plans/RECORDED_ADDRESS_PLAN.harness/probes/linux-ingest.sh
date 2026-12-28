#!/bin/sh
set -e
# W: a folder holding rt/roundtrip.cs, rt/es/run/new (end-space.cs's report) and linux/relative.ndjson. Results go to its linux/.
W="${W:?}"
podman images | grep -i dotnet || true
podman run --rm -v /root/nuget:/root/.nuget/packages -v "$W":/w mcr.microsoft.com/dotnet/sdk:10.0 sh -c '
  mkdir -p /p && cp /w/rt/roundtrip.cs /p/ && cd /p && dotnet run --file roundtrip.cs > /w/linux/roundtrip-linux.txt 2>&1
  dotnet tool install Kronikol.Tool --version 5.35.2 --tool-path /opt/kt > /dev/null
  /opt/kt/kronikol ingest /w/linux/relative.ndjson -o /p/rel > /w/linux/ingest-linux.log 2>&1
  /opt/kt/kronikol query interactions /p/rel --json > /w/linux/relative-linux.json
  /opt/kt/kronikol query diagram /p/rel s0/d0 --out /w/linux/relative-linux.puml > /dev/null
  /opt/kt/kronikol query interactions /w/rt/es/run/new s0 > /w/linux/issue-linux.txt
'
echo done
