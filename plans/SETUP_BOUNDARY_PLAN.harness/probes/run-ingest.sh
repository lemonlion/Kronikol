#!/bin/bash
# usage: bash run-ingest.sh <work dir> <results dir> <a built Kronikol.Tool folder> <label>=<Kronikol.dll> ...
# Each library in a copy of the tool, and each mode, at the same time: what `kronikol ingest --separate-setup` draws of ingest/*.ndjson,
# without --phase-from-steps and with it.
here=$(cd "$(dirname "$0")" && pwd); work=$1; out=$2; tool=$3; shift 3
for spec in "$@"; do (
  label=${spec%%=*}; dir="$work/ingest-$label"; mkdir -p "$dir"; [ -d "$dir/tool" ] || cp -r "$tool" "$dir/tool"; cp "${spec#*=}" "$dir/tool/Kronikol.dll"; cd "$dir" || exit
  for mode in "" --phase-from-steps; do (
    name=ingest-$label${mode:+-phased}; rm -rf "$name"
    KRONIKOL_HISTORY=off dotnet tool/Kronikol.Tool.dll ingest "$(cygpath -m "$here/ingest/interactions.ndjson")" --tests "$(cygpath -m "$here/ingest/tests.ndjson")" --separate-setup $mode -o $name > $name.log 2>&1
    { echo "# ingest --separate-setup $mode, $label"; dotnet tool/Kronikol.Tool.dll decode $name -o $name.json > /dev/null && python -I "$here/read_partitions.py" --arrows $name.json; } > "$out/$name.txt" 2>&1
  ) & done; wait
) & done; wait
python - "$out" "${@%%=*}" <<'PY'
import re, sys
out, labels = sys.argv[1], sys.argv[2:]
def read(name):
    rows, cur = {}, None
    for line in open(f'{out}/{name}.txt', encoding='utf-8'):
        m = re.match(r'^\S+ (I\d+) (.*?)\s{2,}', line)
        if m: cur = m[1]; rows[cur] = (m[2], [])
        elif cur and '|' in line and '->' not in line: rows[cur][1].append(line.split('/')[-1].strip()) if ': /' in line else None
    return rows
got = {l + s: read(f'ingest-{l}{s}') for l in labels for s in ('', '-phased')}
for key in sorted(next(iter(got.values())), key=lambda k: int(k[1:])):
    print(f"{key:<4}{next(iter(got.values()))[key][0][:46]:<48}" + ' | '.join(f"{n}: {' '.join(g[key][1]) or '-'}" for n, g in got.items()))
PY
