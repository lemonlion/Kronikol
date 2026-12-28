#!/bin/sh
# run.sh <project folder> <results folder> [cases...]: every case in a process of its own, four at a time
cd "$(dirname "$0")"; dll="$1/bin/Release/net10.0/$1.dll"; to="$2"; shift 2; mkdir -p "$to" "out-$to"
all="issue bypassed own-client own-client-beside-a-used-one own-client-nothing-tracked own-client-in-memory issue-beside-other-traffic sync-send phase-skip hand-recorded ef-wrong-options ef-wiki-pitfall ef-unused no-accessor-scope no-accessor-lost accessor-lost own-component port-mapped user-action background-kept many-hosts many-scopes many-scopes-healthy"
printf '%s\n' ${@:-$all} | xargs -P 4 -I{} sh -c "timeout 170 dotnet $dll {} out-$to > $to/{}.txt 2>&1 || echo EXIT \$? >> $to/{}.txt"
echo done
