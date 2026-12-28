#!/bin/bash
# What a rewritten file costs the next query, and two queries at once: cache.sh (in a .NET SDK container)
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
rm -rf /c1; mkdir -p /c1/Reports; cp /tool/beside.cs /c1/Reports/query.cs; cp /tool/beside.props /c1/Reports/Directory.Build.props; cd /c1/Reports
go() { start=$(date +%s%N); DOTNET_CLI_CONTEXT_VERBOSE=true dotnet run --file query.cs -- --describe > /tmp/o 2>&1; ms=$(( ($(date +%s%N) - start) / 1000000 ))
  why=$(grep -m1 -E '^(No need to build|Building because|Compiling because)' /tmp/o | sed 's/: .*//' | cut -c1-90); how=$(grep -q 'using CSC only' /tmp/o && echo ', compiler only' ); printf '%-52s %5s ms  %s%s\n' "$1" $ms "$why" "$how"; }
echo "SDK $(dotnet --version)"
go 'first query'; go 'the next query'
sleep 1.1; cp /tool/beside.cs query.cs; go 'query.cs written again, the same bytes'
sleep 1.1; cp /tool/beside.props Directory.Build.props; go 'Directory.Build.props written again, the same bytes'
go 'neither written again'
for n in 1 2 3; do
  rm -rf /c2; mkdir -p /c2/Reports; cp /tool/now.cs /c2/Reports/query.cs; cd /c2/Reports; rm -rf ~/.local/share/dotnet/runfile
  for i in 1 2; do ( dotnet run --file query.cs -- --describe > /tmp/p$i 2> /tmp/e$i; echo $? > /tmp/x$i ) & done; wait
  for i in 1 2; do same=no; cmp -s /tmp/p$i /answer && same=yes; echo "two at once, no repository settings, try $n query $i: exit $(cat /tmp/x$i), the answer alone: $same  $(grep -oE '(error|warning) [A-Z]+[0-9]+' /tmp/p$i | sort | uniq -c | tr -s ' ' | tr '\n' ' ')"; done
done
