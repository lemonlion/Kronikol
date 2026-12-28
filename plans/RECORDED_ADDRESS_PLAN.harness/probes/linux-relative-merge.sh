#!/bin/sh
# W: a folder holding rel/relative-merge.cs
W="${W:?}"
podman run --rm -v /root/nuget:/root/.nuget/packages -v "$W":/w mcr.microsoft.com/dotnet/sdk:10.0 sh -c 'mkdir -p /p && cp /w/rel/relative-merge.cs /p/ && cd /p && dotnet run --file relative-merge.cs -- /p/out > /w/rel/relative-merge-linux.txt 2>&1'
