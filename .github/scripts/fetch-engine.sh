#!/usr/bin/env bash
# Puts the PlantUML engine the product pins where this job's tests read it, from the engine's own repository at the pinned tag.
#
# A report names its engine on cdn.jsdelivr.net, which serves that tag. A CI run asked it for the engine once a test, several
# gigabytes from addresses GitHub's runners share, and on 2026-12-27 and 28 it answered 403 for minutes at a time: nine jobs went
# red. github.com is already needed to check the code out, so this adds nothing a job can fail on.
#
#   KRONIKOL_TEST_ENGINE_DIR   the clone, which tests/Kronikol.Tests/PinnedEngine.cs reads (exported through GITHUB_ENV)
#   the product's own cache    viz-global.js and plantuml.js, so the Node renderer has nothing to download (EngineCache checks
#                              each against its known hash, as it does every file it finds there)
set -euo pipefail

cd "$(dirname "$0")/../.."
cdn=$(sed -n 's/.*PlantUmlJsCdnBase = "\([^"]*\)".*/\1/p' src/Kronikol/Constants/TrackingDefaults.cs)
route=${cdn#*/gh/}
repository=${route%@*}
tag=${route##*@}
[ -n "$repository" ] && [ -n "$tag" ] && [ "$repository" != "$route" ] || { echo "::error::no engine named in TrackingDefaults.PlantUmlJsCdnBase: '$cdn'"; exit 1; }

engine="${RUNNER_TEMP:?}/plantuml-engine"
for attempt in 1 2 3; do
  rm -rf "$engine"
  timeout --kill-after=10s 2m git -c core.autocrlf=false -c advice.detachedHead=false clone --quiet --depth 1 --branch "$tag" "https://github.com/$repository" "$engine" && break
  [ "$attempt" = 3 ] && { echo "::error::could not clone $repository at $tag"; exit 1; }
  echo "::warning::cloning $repository at $tag failed (attempt $attempt of 3); trying again"
  sleep $((attempt * 5))
done

cache="${XDG_DATA_HOME:-$HOME/.local/share}/Kronikol/plantuml-js/$tag"
mkdir -p "$cache"
cp "$engine/viz-global.js" "$engine/plantuml.js" "$cache/"
echo "KRONIKOL_TEST_ENGINE_DIR=$engine" >> "${GITHUB_ENV:?}"
echo "the engine is $repository at $tag"
