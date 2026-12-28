#!/bin/bash
# run_mutants.sh <mutated small tree> <out folder> [jobs]: which facts fail under each mutant that pass without one
T="$1"; O="$2"; J="${3:-3}"; mkdir -p "$O"
export KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off T O
facts() {
  export KRONIKOL_MUTANT="$1"; local py=(-method- "*fallback_script*")
  case "$1" in py-*) py=(-method "*fallback_script*");; none) py=();; esac
  local classes=(-class Kronikol.Tests.Tracking.RecordedAddressTests)
  case "$1" in py-*) ;; *) classes+=(-class Kronikol.Tests.History.HistoryShapesTests -class Kronikol.Tests.Ingestion.RequestResponseLogRoundTripTests);; esac
  { (cd "$T/tests/Kronikol.Tests/bin/Debug/net10.0" && ./Kronikol.Tests.exe -noColor "${classes[@]}" "${py[@]}")
    case "$1" in py-*) ;; *) (cd "$T/tests/Kronikol.Tests/bin/Debug/net10.0" && ./Kronikol.Tests.exe -noColor -method "*A_predicate_that_throws_keeps*" -method "*An_address_is_absolute_when_it_says_so*" -method "*A_merge_reads_a_shard_holding*" -method "*null*")
      (cd "$T/tests/Kronikol.Tests.Otlp/bin/Debug/net10.0" && ./Kronikol.Tests.Otlp.exe -noColor);; esac; } > "$O/$1.log" 2>&1
  grep "\[FAIL\]" "$O/$1.log" | sed -E 's/^ *Kronikol\.Tests\.//; s/ \[FAIL\]//' | sort > "$O/$1.fails"
  grep "Total:" "$O/$1.log" | awk '{for(i=1;i<=NF;i++) if($i=="Total:") s+=$(i+1)} END{print s+0}' > "$O/$1.total"
}
export -f facts
[ -f "$O/none.fails" ] || facts none
grep -ohE 'Is\(\\?"[a-z0-9-]+\\?"\)|KRONIKOL_MUTANT"\) == "[a-z0-9-]+"|mutant [!=]= "[a-z0-9-]+"' -r "$T/src" "$T/templates/skills" --include=*.cs --include=*.py | sed -E 's/.*"([a-z0-9-]+)\\?"\)?$/\1/' | sort -u > "$O/names.txt"
while read -r m; do [ -f "$O/$m.fails" ] || echo "$m"; done < "$O/names.txt" | xargs -P "$J" -I{} bash -c 'facts {}'
echo "without a mutant: $(cat "$O/none.total") facts, $(wc -l < "$O/none.fails") fail"
while read -r m; do f="$O/$m.fails"; n=$(comm -13 "$O/none.fails" "$f" | wc -l); printf '%-28s %-9s %3d of %-4s %s\n' "$m" "$([ $n -gt 0 ] && echo caught || echo SURVIVED)" "$n" "$(cat "$O/$m.total")" "$(comm -13 "$O/none.fails" "$f" | sed -E 's/^(Tracking|History|Otlp|Ingestion|Reports)\.//; s/\(.*//; s/^[A-Za-z]*Tests\.//' | sort | uniq -c | sort -rn | awk '{printf "%s%s ", $2, ($1>1 ? "×"$1 : "")}' | cut -c1-230)"; done < "$O/names.txt"
