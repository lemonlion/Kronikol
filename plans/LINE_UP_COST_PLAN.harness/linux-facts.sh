# The line-up facts on Linux with four CPUs, four processes at once (CI's lane has four tests at once), <rounds> times over.
# Runs inside the container:
#   podman run --rm --init --cpuset-cpus 0-3 --memory 14g -v <app>:/app:ro -v <dotnet>:/usr/share/dotnet:ro -v <out>:/out \
#     -v <this file>:/run.sh:ro mcr.microsoft.com/playwright:v1.59.1-noble bash /run.sh 2
# <app> is tests/Kronikol.Tests.EndToEnd/bin/Release/net10.0 as built on Windows, with .playwright/node/linux-x64/node from the
# microsoft.playwright 1.59.0 package in place of win32_x64 (and made executable); <dotnet> is /usr/share/dotnet copied out of
# mcr.microsoft.com/dotnet/sdk:10.0.
export DOTNET_ROOT=/usr/share/dotnet PATH=/usr/share/dotnet:$PATH KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off DOTNET_CLI_TELEMETRY_OPTOUT=1
echo "$(nproc) CPUs, $(. /etc/os-release; echo $PRETTY_NAME), .NET $(dotnet --version 2>/dev/null)"
for i in 1 2 3 4; do mkdir -p /w/$i && cp -a /app/. /w/$i/; done
for round in $(seq 1 $1); do
  for i in 1 2 3 4; do
    ( cd /w/$i && dotnet Kronikol.Tests.EndToEnd.dll -method '*LinedUpPartsTests.*' -method '*shows_its_parts_lined_up_in_the_first_frame*' -noLogo -showLiveOutput > /out/round$round-$i.txt 2>&1 ) &
  done
  wait
  for i in 1 2 3 4; do
    echo "round $round, process $i: $(grep -a -o 'Total: .*' /out/round$round-$i.txt | head -1)"
    grep -a -A3 '\[FAIL\]' /out/round$round-$i.txt | head -8
    grep -a -E 'drawn before,|rows\. New, ' /out/round$round-$i.txt | sed 's/.*\[OUTPUT\] *//' | sort -u | head -5 | sed 's/^/    /'
  done
done
