#!/bin/bash
# One line per mutant: which facts fail that pass without it. run.sh <tree> <out folder>
T="$1"; O="$2"; mkdir -p "$O"
facts() { # <mutant>
  export KRONIKOL_MUTANT="$1"
  { (cd "$T/tests/Kronikol.Tests/bin/Debug/net10.0" && ./Kronikol.Tests.exe -class Kronikol.Tests.Tracking.RecordedAddressTests -class Kronikol.Tests.History.HistoryShapesTests)
    (cd "$T/tests/Kronikol.Tests.Otlp/bin/Debug/net10.0" && ./Kronikol.Tests.Otlp.exe -class Kronikol.Tests.Otlp.RecordedAddressExportTests)
    (cd "$T/tests/Kronikol.Tests.TcpTap/bin/Debug/net10.0" && ./Kronikol.Tests.TcpTap.exe -method "*AnActivityCarriesItsAddressEscaped*"); } > "$O/$1.log" 2>&1
  grep "\[FAIL\]" "$O/$1.log" | sed -E 's/^ *Kronikol\.Tests\.//; s/ \[FAIL\]//' | sort > "$O/$1.fails"
}
export -f facts; export T O
facts none
printf '%s\n' read-absolute read-no-repair read-one-space read-no-fallback escaped-off visible-space-only holds-unescapes-the-needle holds-stored-only pairing-parses merge-parses \
  short-relative route-cell http-line grep-line number-grep-line diff-shape diff-refusal flow-warm-up history-lines history-evidence shown-whole-line background-table tooltip \
  diagnostics-page digest-relative fold-raw-text older-rules-repaired ingest-parses unknown-unrepaired tap-drops-the-path py-visible py-holds | xargs -P 4 -I{} bash -c 'facts {}'
echo "without a mutant: $(wc -l < "$O/none.fails") fail: $(cat "$O/none.fails" | tr '\n' ' ')"
for f in "$O"/*.fails; do m=$(basename "$f" .fails); [ "$m" = none ] && continue; n=$(comm -13 "$O/none.fails" "$f" | wc -l); printf '%-28s %-9s %3d  %s\n' "$m" "$([ $n -gt 0 ] && echo caught || echo SURVIVED)" "$n" "$(comm -13 "$O/none.fails" "$f" | sed -E 's/^(Tracking|History|Otlp|TcpTap)\.//; s/\(.*//; s/^[A-Za-z]*Tests\.//' | sort | uniq -c | awk '{printf "%s%s ", $2, ($1>1 ? "×"$1 : "")}' | cut -c1-230)"; done
