"""What the upgrade costs a repository whose suite 5.35.2 could not find, when the next release finds it and nothing bridges the two.

One test project (Orders), its ledger written by its own runs under CI: run 1 passes, runs 2 to 4 fail the same test, which the team
quarantines. Run 5 fails it again, once as 5.35.2 records it (no suite) and once as a release that finds the suite would (SuiteName set to
the test assembly's name, which computes the same ids). Then the gate, and a diff of run 4's report against run 5's.

usage: python upgrade.py <work dir> <kronikol exe> [src dir]
"""
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys

work, tool = pathlib.Path(sys.argv[1]).resolve(), sys.argv[2]
src = pathlib.Path(sys.argv[3]).resolve() if len(sys.argv) > 3 else pathlib.Path(__file__).parent.resolve() / "src"
sys.stdout.reconfigure(encoding="utf-8")
app = work / "Orders"
resume = (work / "report-4").exists()  # the first four runs are the same for every reading of the fifth
if not resume:
    shutil.rmtree(work, ignore_errors=True)
    work.mkdir(parents=True)
    shutil.copytree(src / "Orders.Api.Tests" / "bin" / "Debug" / "net10.0", app, ignore=shutil.ignore_patterns("Reports"))
clean = {k: v for k, v in os.environ.items() if not k.startswith(("GITHUB_", "BUILD_", "SYSTEM_", "TF_", "KRONIKOL_"))}


def run(number, broken, mode, ledger):
    env = dict(clean, PROBE_BREAK=str(broken), PROBE_SUITE_NAME=mode, DOTNET_CLI_TELEMETRY_OPTOUT="1", KRONIKOL_KEEP_RUNS="off", GITHUB_ACTIONS="true",
               GITHUB_RUN_ID=str(9000 + number), GITHUB_RUN_ATTEMPT="1", GITHUB_RUN_NUMBER=str(number), GITHUB_REF_NAME="main", GITHUB_SHA=f"abc{number}",
               GITHUB_REPOSITORY="x/y", GITHUB_SERVER_URL="https://github.example", KRONIKOL_HISTORY=str(ledger))
    subprocess.run(["dotnet", "vstest", str(app / "Orders.Api.Tests.dll")], env=env, cwd=work, capture_output=True)


def kronikol(*args):
    done = subprocess.run([tool, *map(str, args)], env=clean, cwd=work, capture_output=True, text=True, encoding="utf-8", errors="replace")
    return done.returncode, (done.stdout + done.stderr).strip()


base = work / "before" / "history.jsonl"
if not resume:
    base.parent.mkdir()
    for number, broken in enumerate((0, 1, 1, 1), 1):
        run(number, broken, "default", base)
    shutil.copytree(app / "Reports", work / "report-4")
sid = json.loads((work / "report-4" / "Failures.jsonl").read_text(encoding="utf-8").splitlines()[1])["stableId"]
print("quarantine:", kronikol("history", "quarantine", sid, "--reason", "flaky since the upgrade of the queue", "--by", "team", "--history", base)[1].splitlines()[0])

for mode in ("default", "assembly"):
    folder = work / mode
    shutil.rmtree(folder, ignore_errors=True)
    shutil.copytree(base.parent, folder)
    run(5, 1, mode, folder / "history.jsonl")
    shutil.copytree(app / "Reports", folder / "report")
    page = (folder / "report" / "TestRunReport.labs.html").read_text(encoding="utf-8")
    print(f"\n==== run 5, {'no suite, as 5.35.2 records it' if mode == 'default' else 'suite found, nothing bridging it'}")
    print("the run says:", re.search(r'history-summary-line">([^<]*)<', page).group(1))
    for with_quarantine in (True, False):
        target = folder / "history.jsonl"
        beside = folder / "quarantine.json"
        if not with_quarantine and beside.exists():
            beside.unlink()
        code, text = kronikol("history", "gate", folder / "report", "--history", target)
        print(f"-- gate, the failing test {'quarantined' if with_quarantine else 'not quarantined'}: exit {code}")
        print("   " + "\n   ".join(line[:200] for line in text.splitlines()[:9]))
    code, text = kronikol("query", "diff", work / "report-4", folder / "report")
    print(f"-- diff of run 4's report and run 5's: exit {code}\n   " + "\n   ".join(line[:260] for line in text.splitlines()[:4]))
