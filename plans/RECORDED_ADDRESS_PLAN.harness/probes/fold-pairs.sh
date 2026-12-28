#!/bin/bash
# The fold and url.full of a published tool, over the pairs of fold-pairs.py.
#   bash fold-pairs.sh <work folder> "<tool>" ["<another tool>" ...]
export MSYS_NO_PATHCONV=1 PYTHONUTF8=1; HERE="$(cd "$(dirname "$0")" && pwd)"; W="$1"; shift
python "$(cygpath -m "$HERE" 2>/dev/null || echo "$HERE")/fold-pairs.py" "$W"
for tool in "$@"; do
  v=$($tool --version | tr -d '\r'); echo; echo "== kronikol $v"
  rm -rf "$W/out-$v"
  $tool ingest "$W/feed.ndjson" --tests "$W/tests.jsonl" --merge-duplicates -o "$W/out-$v" > "$W/ingest-$v.log" 2>&1 || head -3 "$W/ingest-$v.log"
  echo "calls drawn: $($tool query interactions "$W/out-$v" --count | tail -1 | tr -d '\r')"
  $tool query interactions "$W/out-$v" | tr -d '\r' | grep -E '^s0/' | cut -c1-70 | sed -E 's/ +$//'
  $tool export "$W/feed.ndjson" --otlp http://localhost:4318/v1/traces --dry-run --out "$W/otlp-$v.json" > /dev/null 2>&1
  python - "$W/otlp-$v.json" <<'PY'
import json, re, sys
d = json.load(open(sys.argv[1], encoding='utf-8'))
urls = [a['value']['stringValue'] for r in d['resourceSpans'] for s in r['scopeSpans'] for p in s['spans'] for a in p['attributes'] if a['key'] == 'url.full']
plain = [u for u in urls if re.search(r'[^\x21-\x7e]', u)]
print(f'url.full of the {len(urls)} spans exported: {len(plain)} hold a space or a character no URL may hold', *(f'  {u!r}' for u in plain), sep='\n')
PY
done
