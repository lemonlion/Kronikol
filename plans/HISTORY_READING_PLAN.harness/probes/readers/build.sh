#!/usr/bin/env bash
# build.sh <tree>: the probe and what it references, without analyzers or the documentation file
cd ${S:?the folder that holds base, r1, proto and probe-src}/$1/probe && dotnet build --no-restore -c Release -v q -nologo -p:RunAnalyzers=false -p:GenerateDocumentationFile=false -p:NoWarn=CS1591 2>&1 | grep -E " error |Error\(s\)|Elapsed" | sort -u | cut -c1-260 | head -${2:-25}
