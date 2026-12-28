#!/usr/bin/env bash
# matrix.sh for every git under a directory of them (<gits>/<version>/bin/git), AT_ONCE (4) at a time.
# Usage: versions.sh <gits> <scripts directory> <work directory> <results file> [version...]
# PATH's own git serves the origins, so it has to be a recent one.
set -uo pipefail
H=$(cd "$(dirname "$0")" && pwd)
gits=$1 scripts=$2 work=$3 results=$4
shift 4
[ $# -gt 0 ] || set -- $(ls "$gits" | grep -E '^[0-9.]+$' | sort -V)
mkdir -p "$work"
for version in "$@"; do
  while [ "$(jobs -rp | wc -l)" -ge "${AT_ONCE:-4}" ]; do wait -n; done
  bash "$H/matrix.sh" "$version" "$gits/$version/bin" "$scripts" "$work" > "$work/$version.tsv" 2> "$work/$version.err" &
done
wait
{
  printf '# %s\n# scripts: %s\n# version, phase, repository, credential helper of the machine, exit, what it did, whose credential the server saw, what the helper was asked, what the phase said\n' \
    "$(date -u +%Y-%m-%dT%H:%MZ), $(uname -sr), bash $BASH_VERSION, origin served by $(git version)" "${SCRIPTS_ARE:-$scripts}"
  for version in "$@"; do cat "$work/$version.tsv"; done
} > "$results"
for version in "$@"; do [ ! -s "$work/$version.err" ] || { echo "== $version printed:"; head -5 "$work/$version.err"; }; done
