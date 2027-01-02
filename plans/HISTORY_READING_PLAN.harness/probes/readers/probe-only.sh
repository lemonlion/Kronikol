#!/usr/bin/env bash
# probe-only.sh <tree>: the probe alone, against the tree's libraries as they were last built
cd ${S:?the folder that holds base, r1, proto and probe-src}/$1/probe && dotnet build --no-restore -c Release -v q -nologo -p:BuildProjectReferences=false -p:RunAnalyzers=false -p:GenerateDocumentationFile=false -p:NoWarn=CS1591 2>&1 | grep -E " error |Error\(s\)|Elapsed" | sort -u | cut -c1-260 | head -25
