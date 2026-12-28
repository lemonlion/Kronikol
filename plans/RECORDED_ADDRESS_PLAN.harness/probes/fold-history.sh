#!/bin/bash
# What history says when --merge-duplicates starts folding a call it drew twice: one feed and one passing test, ten runs an hour apart, the
# first six by the old tool and the last four by the new one, into one ledger.
#   bash fold-history.sh <feed.ndjson> <work folder> "<old tool>" "<new tool>"
export MSYS_NO_PATHCONV=1; FEED="$1"; W="$2"; OLD="$3"; NEW="$4"; rm -rf "$W"; mkdir -p "$W"
for n in 0 1 2 3 4 5 6 7 8 9; do
  sed -E "s/T10:/T1$n:/g" "$FEED" > "$W/feed$n.ndjson"
  printf '{"event":"start","testId":"t1","testName":"Buys","timestamp":"2026-12-27T1%s:00:00Z"}\n{"event":"end","testId":"t1","status":"passed","timestamp":"2026-12-27T1%s:00:05Z"}\n' $n $n > "$W/tests$n.jsonl"
  K="$OLD"; [ $n -ge 6 ] && K="$NEW"
  $K ingest "$W/feed$n.ndjson" --tests "$W/tests$n.jsonl" --merge-duplicates -o "$W/run$n" > "$W/ingest$n.log" 2>&1 || head -3 "$W/ingest$n.log"
  if [ $n -ge 5 ]; then
    echo "== run $n, by the $([ $n -ge 6 ] && echo new || echo old) tool: $($NEW query interactions "$W/run$n" --count 2>/dev/null) calls drawn"
    $NEW query history "$W/run$n" s0 --history "$W/led.jsonl" 2>&1 | grep -E "^verdict|^evidence|^calls|^  new|^  gone" | cut -c1-260
  fi
  $NEW history record "$W/run$n" --history "$W/led.jsonl" > "$W/record$n.log" 2>&1 || head -3 "$W/record$n.log"
done
