#!/usr/bin/env bash
# chain.sh <r1|proto>: the repository's tests built against a tree's own sources, then run in parts
S=${S:?the folder that holds base, r1, proto and probe-src}; cd $S; T=$1
python sync.py $T | tail -1
[ $T = r1 ] && cp out/MergeShapeTemplatesTests.orig.cs full/tests/Kronikol.Tests/Reports/Merge/MergeShapeTemplatesTests.cs || cp out/MergeShapeTemplatesTests.r2.cs full/tests/Kronikol.Tests/Reports/Merge/MergeShapeTemplatesTests.cs
(cd full/tests/Kronikol.Tests && dotnet build --no-restore -c Release -v q -nologo -m:4 -p:RunAnalyzers=false -p:GenerateDocumentationFile=false -p:NoWarn=CS1591 2>&1 | grep -E " error |Error\(s\)|Elapsed" | sort -u | cut -c1-240 | head -12)
rm -f out/suite-$T/*.txt; NOSWAP=1 ./suite.sh $T > out/suite-$T.log 2>&1; python suite-read.py $T > out/suite-$T.summary.txt; head -8 out/suite-$T.summary.txt
