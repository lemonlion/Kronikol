#!/bin/bash
# What the views print for unseen.cs's report, characters outside ASCII written \uXXXX: show.sh <report folder> <tool...>
O="$1"; shift
show() { python -I -c "
import sys
for line in sys.stdin.buffer.read().decode('utf-8').splitlines(): print('   ' + ''.join(c if ' ' <= c <= '~' else '\\\\u%04X' % ord(c) for c in line) + '|')"; }
echo "== interactions"; "$@" query interactions "$O" | grep GET | show
echo "== interactions --group-by route"; "$@" query interactions "$O" --group-by route | show
echo "== grep http://h/ --in uris (requests)"; "$@" query grep "$O" "http://h/" --in uris | show | grep -E "i(0|2|4|6|8|10|12|14|16) "
echo "== http, one call at a time"; for i in 0 2 4 6 8 10 12 14 16; do "$@" query http "$O" s0/i$i | sed -n 2p | show; done
