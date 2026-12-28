#!/usr/bin/env bash
# Read and record from end to end on a machine whose own git is old, with nothing stood in: the .NET 10 SDK put there by
# Microsoft's script, the published Kronikol.Tool the folder pins, fragments made from a real ledger, and an origin that
# wants a credential for everything, on a machine whose helper has one of its own.
#
# Run it in the image, with network:
#   podman run --rm -v <plans>:/plans -v <the action's folder>:/action -v <a ledger>:/ledger.jsonl \
#     buildpack-deps:bullseye-scm bash /plans/HISTORY_ACTION_MACHINE_PLAN.harness/debian11.sh
set -uo pipefail
. "$(dirname "$0")/common.sh"
. /etc/os-release
echo "$PRETTY_NAME, $(git version), glibc $(ldd --version 2>&1 | head -n 1 | grep -oE '[0-9.]+$')"
dotnet=/tmp/dotnet
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --install-dir $dotnet > /tmp/install.log 2>&1 || { tail -5 /tmp/install.log; exit 1; }
export PATH="$dotnet:$PATH" DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
echo ".NET SDK $(dotnet --version), Kronikol.Tool $(cat /action/VERSION)"
world /tmp/w
job real private
machine_helper
git -C "$BARE" update-ref -d refs/heads/kronikol-history   # the first record makes the branch

say() { echo "$1: exit $STATUS; $(said | cut -c1-230)"; grep -E '^(Kronikol history: |recorded |duplicate )' "$JOB/log" | sed -e "s#$JOB#<job>#g" -e 's/^/    /' | cut -c1-200; : > "$JOB/output"; }
for run in 101 102; do
  phase read /action/scripts -; say "read, before run $run"
  mkdir -p "$JOB/fragments-$run"
  python3 "$H/../HISTORY_ACTION_PLAN.harness/make_fragments.py" /ledger.jsonl "$JOB/fragments-$run" $run --suites 2 > /dev/null || exit 1
  phase record /action/scripts - KRONIKOL_HISTORY_TOOL_COMMAND= KRONIKOL_HISTORY_PATH="$JOB/fragments-$run" KRONIKOL_HISTORY_RUN=$run:1 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
  say "record run $run"
done
phase read /action/scripts -; say "read, after both"
git -C "$BARE" show kronikol-history:history.jsonl > /tmp/pushed.jsonl
echo "commits on the branch: $(git -C "$BARE" rev-list --count kronikol-history); history verify: $(DOTNET_ROOT=$dotnet "$JOB/temp/kronikol-tool/$(cat /action/VERSION)/kronikol" history verify --history /tmp/pushed.jsonl 2>&1 | tail -n 1)"
echo "whose credential the server saw: $(seen); the machine's helper: $(asked)"
