#!/usr/bin/env bash
# build.sh <tree>: the tree's libraries and the probe
cd "$(dirname "$0")/trees/$1/probe" && dotnet build --no-restore -c Release -v q -nologo -p:RunAnalyzers=false -p:GenerateDocumentationFile=false 2>&1 | grep -E " error |Error\(s\)|Elapsed" | sort -u | cut -c1-330 | head -20
