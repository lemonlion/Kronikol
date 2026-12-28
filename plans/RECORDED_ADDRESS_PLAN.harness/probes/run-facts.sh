#!/bin/bash
# Build the three test projects of a tree and run the plan's facts: run-facts.sh <tree> <tag> <folder for the logs>
T="$1"; TAG="$2"; S="$3"
cd "$T" || exit 1
for p in Kronikol.Tests Kronikol.Tests.Otlp Kronikol.Tests.TcpTap; do
  dotnet build tests/$p/$p.csproj -v q -nologo -m:4 -p:WarningLevel=0 > "$S/facts-$TAG-$p.build.log" 2>&1
  grep -qE "Build succeeded" "$S/facts-$TAG-$p.build.log" || { echo "$TAG $p did not build"; grep -E " error " "$S/facts-$TAG-$p.build.log" | sort -u | head -5; }
done
(cd tests/Kronikol.Tests/bin/Debug/net10.0 && ./Kronikol.Tests.exe -class Kronikol.Tests.Tracking.RecordedAddressTests -class Kronikol.Tests.History.HistoryShapesTests > "$S/facts-$TAG-core.txt" 2>&1) &
(cd tests/Kronikol.Tests.Otlp/bin/Debug/net10.0 && ./Kronikol.Tests.Otlp.exe -class Kronikol.Tests.Otlp.RecordedAddressExportTests > "$S/facts-$TAG-otlp.txt" 2>&1) &
(cd tests/Kronikol.Tests.TcpTap/bin/Debug/net10.0 && ./Kronikol.Tests.TcpTap.exe -method "*AnActivityCarriesItsAddressEscaped*" > "$S/facts-$TAG-tcptap.txt" 2>&1) &
wait
for k in core otlp tcptap; do echo "== $TAG $k: $(grep -E "Total:" "$S/facts-$TAG-$k.txt" | tr -s ' ')"; done
