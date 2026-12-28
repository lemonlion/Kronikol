#!/bin/bash
# What history says when the reader of an ingested feed changes: one feed, four runs an hour apart, the first two ingested by the
# released tool and the last two by the prototype, all folded into one ledger.
#   bash ingest-history.sh <feed.ndjson> <work folder> "<released tool>" "<prototype tool>"
set -u
FEED="$1"; W="$2"; OLD="$3"; NEW="$4"
rm -rf "$W"; mkdir -p "$W"
for n in 0 1 2 3; do
  # The feed's hour moved on by n: the same calls, another run.
  sed -E "s/(\"timestamp\": *\"[0-9-]+T)([0-9]{2})/\1@\2@/g" "$FEED" | awk -v n=$n '{ while (match($0, /@[0-9][0-9]@/)) { h = substr($0, RSTART + 1, 2) + n; $0 = substr($0, 1, RSTART - 1) sprintf("%02d", h) substr($0, RSTART + 4) } print }' > "$W/feed$n.ndjson"
  K="$OLD"; [ $n -ge 2 ] && K="$NEW"
  $K ingest "$W/feed$n.ndjson" -o "$W/run$n" > "$W/ingest$n.log" 2>&1
  echo "== run $n, ingested by $([ $n -ge 2 ] && echo the prototype || echo 5.35.2)"
  $NEW query history "$W/run$n" --history "$W/led.jsonl" 2>&1 | grep -E "behaviour-changed|new: |unchanged|stable|no ledger|scenarios" | cut -c1-330 | head -20
  $NEW history record "$W/run$n" --history "$W/led.jsonl" > "$W/record$n.log" 2>&1 || head -3 "$W/record$n.log"
done
