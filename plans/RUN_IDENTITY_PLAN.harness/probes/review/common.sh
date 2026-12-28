# The sequences an independent reviewer of the plan tried, 2026-12-27, each a run or two and what the readers then say.
#   OLD=<5.35.2's tool> NEW=<the prototype's tool> ROLD=<run.cs on 5.35.2> RNEW=<run.cs on the prototype> SW=<a scratch folder> <case>.sh
: "${OLD:?}" "${NEW:?}" "${ROLD:?}" "${RNEW:?}" "${SW:?}"
KOLD=$OLD KNEW=$NEW K3=$NEW RV=$SW/review; mkdir -p "$RV"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
# a run that never touches the ledger under test: its own line goes to a throwaway file
run() { # runner, folder, args... (env before the call)
  local r=$1 f=$2; shift 2; mkdir -p "$(dirname "$f")"
  KRONIKOL_HISTORY="$f.none.jsonl" "$r" "$f" "$@" > "$f.log" 2>&1 || { echo "RUN FAILED $f"; tail -3 "$f.log"; }
  rm -f "$f.none.jsonl"
}
ids() { grep -o '"t":"run","id":"[^"]*"' "$1" | cut -d'"' -f8 | tr '\n' ' '; }
hist() { grep -m1 -oE 'history: .*' | cut -c1-230; }
pad() { for n in 01 02 03 04 05 06; do printf '%s\n' "$1 $n|pass|100|GET:/health:Menu"; done; }
