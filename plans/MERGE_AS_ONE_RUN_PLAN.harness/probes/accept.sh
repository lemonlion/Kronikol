#!/bin/bash
# One suite run whole, and the same suite in four shards merged with no flags. accept.sh <shards.exe> <kronikol of the build under test> <kronikol to decode with> <empty folder>
set -u
X=$1; K=$2; D=$3; cd "$4" || exit 1
HERE=$(cd "$(dirname "$0")" && pwd)
said() { tr -d '\r' | grep -v "^  \|^skipped\|^Merging\|^Wrote\|^Kronikol:"; }
"$X" all 4 . onesuite counted json > whole.log 2>&1
for i in 0 1 2 3; do "$X" project $i shards onesuite counted json > run-$i.log 2>&1; done
echo "a shard wrote : $(ls shards/00-Orders/Reports | tr '\n' ' ')"
"$K" merge shards -o merged/TestRunReport.html 2>&1 | said
echo "the merge wrote: $(ls merged | tr '\n' ' ')"
for f in Specifications.yml ComponentDiagram.html; do cmp -s whole/Reports/$f merged/$f && echo "$f: the same bytes as the whole run's" || echo "$f: not the whole run's"; done
echo "-- three of the four"; "$K" merge shards/00-Orders shards/01-Payments shards/02-Catalogue -o three/TestRunReport.html 2>&1 | said
echo "-- that merge, merged with the fourth"; "$K" merge three/TestRunReport.json shards/03-Customers -o again/TestRunReport.html 2>&1 | said
cmp -s again/Specifications.yml merged/Specifications.yml && echo "Specifications.yml: the same bytes as one merge"
echo "-- an options file"; printf '{ "testRunReportTitle": "Nightly", "componentDiagramOptions": { "title": "All of it" } }' > o.json
"$K" merge shards -o file/TestRunReport.html --report-options o.json 2>&1 | said; "$D" decode file/TestRunReport.html -o file.html > /dev/null; python -I "$HERE/py/page.py" file.html | tr -d '\r' | grep -E "title|heading"; echo "logo: $(grep -c SHOP-LOGO file.html)"
echo "-- a misspelt name and a wrong value"; printf '{ "testRunReportTitel": "x", "payloadScrollLines": "many" }' > bad.json
"$K" merge shards -o bad/TestRunReport.html --report-options bad.json > bad.log 2>&1; echo "exit $?, files written: $(ls bad 2>/dev/null | wc -l)"; said < bad.log
