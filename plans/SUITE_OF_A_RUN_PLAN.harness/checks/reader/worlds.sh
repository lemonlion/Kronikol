# worlds.sh [parts]: the third reader's random repositories, twelve kinds of them, each a line of switches (Worlds.Options), some side by side, at most 100 s each.
# GATE is another exit code than with names all along, WRONG a result that is another project's, GATE? a gate that differs over a test two projects have by one name.
cd "$(dirname "$0")"; dotnet build -nologo -v q -clp:ErrorsOnly -p:RunAnalyzers=false -p:UseSharedCompilation=false > build.log 2>&1 || { grep error build.log | sort -u | head; exit 1; }
export KRONIKOL_HISTORY= DLL=bin/Debug/net10.0/Kronikol.Tests.dll
printf '%s\n' "11000 40 100 shared churn renames" "11100 40 100 shared onebyone missing branches" "11200 40 100 shared workflows onebyone churn" "11300 40 100 shared legs uneven" \
  "11400 40 100 shared reruns shards missing" "11500 40 100 shared quarantine prune window=12" "11600 40 100 projects=4 shared rare churn renames" "11700 40 100 shared workflows prune window=10 churn renames" \
  "11800 40 100 shared legs legdropped onebyone churn" "11900 40 100 always shared skips filtered" "12000 40 100 appends shared calls" "12100 40 100 projects=3 shares=0.6 shared onebyone workflows" \
  | xargs -P "${1:-4}" -I{} bash -c 'out=$(timeout 160 dotnet $DLL World {} only=GATE,GATE?,WRONG 2>&1); { echo "$out" | grep -E "worlds, .* readings|^(GATE|WRONG)"; }'
