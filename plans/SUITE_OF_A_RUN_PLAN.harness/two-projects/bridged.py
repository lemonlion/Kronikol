"""The upgrade of upgrade.py on the prototype: the ledger and the quarantine 5.35.2 left behind, read by a run whose suite is newly found and by
the prototype's tool. Then two more runs, so that a run reads both kinds of line, and what the ledger holds at the end.

usage: python bridged.py <work dir of upgrade.py> <src built on the prototype> <the prototype's kronikol.exe>
"""
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys

sys.stdout.reconfigure(encoding="utf-8")
work, src, tool = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve(), str(pathlib.Path(sys.argv[3]).resolve())
folder = work / "prototype"
shutil.rmtree(folder, ignore_errors=True)
shutil.copytree(work / "before", folder)
app = folder / "app"
shutil.copytree(src / "Orders.Api.Tests" / "bin" / "Debug" / "net10.0", app, ignore=shutil.ignore_patterns("Reports"))
ledger = folder / "history.jsonl"
clean = {k: v for k, v in os.environ.items() if not k.startswith(("GITHUB_", "BUILD_", "SYSTEM_", "TF_", "KRONIKOL_"))}
lines_before = ledger.read_bytes()


def run(number, broken):
    env = dict(clean, PROBE_BREAK=str(broken), PROBE_SUITE_NAME="default", DOTNET_CLI_TELEMETRY_OPTOUT="1", KRONIKOL_KEEP_RUNS="off", GITHUB_ACTIONS="true",
               GITHUB_RUN_ID=str(9000 + number), GITHUB_RUN_ATTEMPT="1", GITHUB_RUN_NUMBER=str(number), GITHUB_REF_NAME="main", GITHUB_SHA=f"abc{number}",
               GITHUB_REPOSITORY="x/y", GITHUB_SERVER_URL="https://github.example", KRONIKOL_HISTORY=str(ledger))
    done = subprocess.run(["dotnet", "vstest", str(app / "Orders.Api.Tests.dll")], env=env, cwd=folder, capture_output=True, text=True, encoding="utf-8", errors="replace")
    report = folder / f"report-{number}"
    shutil.rmtree(report, ignore_errors=True)
    shutil.copytree(app / "Reports", report)
    page = (report / "TestRunReport.labs.html").read_text(encoding="utf-8")
    manifest = json.loads((report / "Run.json").read_text(encoding="utf-8"))
    print(f"\n==== run {number}, {'FAILED' if done.returncode else 'passed'}, suite {manifest['suite']}, partial {manifest['partial']}")
    print("the run says:", re.search(r'history-summary-line">([^<]*)<', page).group(1))
    return report


def kronikol(*args, show=12):
    done = subprocess.run([tool, *map(str, args)], env=clean, cwd=folder, capture_output=True, text=True, encoding="utf-8", errors="replace")
    print(f"-- kronikol {' '.join(str(a) if not isinstance(a, pathlib.Path) else a.name for a in args)}: exit {done.returncode}")
    print("   " + "\n   ".join(line[:230] for line in (done.stdout + done.stderr).strip().splitlines()[:show]))


report = run(5, 1)
kronikol("history", "gate", report, "--history", ledger)
(folder / "quarantine.json").rename(folder / "quarantine.away.json")
kronikol("history", "gate", report, "--history", ledger)
(folder / "quarantine.away.json").rename(folder / "quarantine.json")
kronikol("query", "diff", work / "report-4", report, show=8)
run(6, 1)
report = run(7, 0)
kronikol("query", "history", report, "--history", ledger)
kronikol("history", "verify", "--history", ledger)
print("\nthe lines 5.35.2 wrote are as they were:", ledger.read_bytes().startswith(lines_before))
for raw in ledger.read_text(encoding="utf-8").splitlines():
    entry = json.loads(raw)
    if entry.get("t") == "run":
        print(f"{entry['id']:12} suite={entry['suite']!s:18} {entry['results']} aliases={len(entry.get('aliases') or {})} by {entry['generator'].split('+')[0]}")
