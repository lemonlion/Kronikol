#!/bin/bash
# runrep.sh <out> <build> <times> <Class.Method>  : the same fact again and again, in Chromium only
S="${KRONIKOL_235:?the folder the probes were copied to}"; export PLAYWRIGHT_BROWSERS_PATH="$S/only-chromium"
for j in $(seq 1 $3); do "$S/runfacts.sh" $1 $2 r$j "$4"; done
