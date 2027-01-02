#!/usr/bin/env bash
# cases.sh <tree> [case...]: the probe's cases, each in a process of its own, side by side; then what differs from 5.35.2's
S=${S:?the folder that holds base, r1, proto and probe-src}; T=$1; shift
C=${@:-rerun copy pull-request local-shards recipe matrix retry-all retry-failed}
P=$S/$T/probe/bin/Release/net10.0/Kronikol.Tests.exe; mkdir -p $S/out/$T; cd $S/out/$T
for c in $C; do $P $c > $c.txt 2>&1 & done; wait
[ $T = base ] && { cat $(for c in $C; do echo $c.txt; done); exit; }
for c in $C; do echo "######## $c"; if [ -f ../base/$c.txt ]; then diff <(grep -v "^Kronikol\|      gh:100[1-6]" ../base/$c.txt) <(grep -v "^Kronikol\|      gh:100[1-6]" $c.txt) && echo "(as 5.35.2)"; else cat $c.txt; fi; done
