"""The upgrade of two projects whose histories 5.35.2 mixed: the work folder sequence.py left (its ledger, its two project folders), with the
projects replaced by a build of the prototype in the same folders. One more run of each, both passing, and what it says; then Orders broken again.

usage: python mixed.py <work dir of sequence.py, default mode> <local|ci> <src built on the prototype>
"""
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys

sys.stdout.reconfigure(encoding="utf-8")
work, where, src = pathlib.Path(sys.argv[1]).resolve(), sys.argv[2], pathlib.Path(sys.argv[3]).resolve()
ledger = work / ".kronikol" / "history.jsonl"
kept = work / "history.5.35.2.jsonl"
if kept.exists():
    shutil.copy(kept, ledger)
else:
    shutil.copy(ledger, kept)
for project in ("Orders", "Payments"):
    shutil.rmtree(work / project, ignore_errors=True)
    shutil.copytree(src / f"{project}.Api.Tests" / "bin" / "Debug" / "net10.0", work / project, ignore=shutil.ignore_patterns("Reports"))
clean = {k: v for k, v in os.environ.items() if not k.startswith(("GITHUB_", "BUILD_", "SYSTEM_", "TF_", "KRONIKOL_"))}

for number, breaks in ((6, (0, 0)), (7, (1, 0))):
    for project, broken in zip(("Orders", "Payments"), breaks):
        env = dict(clean, PROBE_BREAK=str(broken), PROBE_SUITE_NAME="default", DOTNET_CLI_TELEMETRY_OPTOUT="1", KRONIKOL_KEEP_RUNS="off")
        if where == "ci":
            env.update(GITHUB_ACTIONS="true", GITHUB_RUN_ID=str(9000 + number), GITHUB_RUN_ATTEMPT="1", GITHUB_RUN_NUMBER=str(number), GITHUB_REF_NAME="main",
                       GITHUB_SHA=f"abc{number}", GITHUB_REPOSITORY="x/y", GITHUB_SERVER_URL="https://github.example", KRONIKOL_HISTORY=str(ledger))
        done = subprocess.run(["dotnet", "vstest", str(work / project / f"{project}.Api.Tests.dll")], env=env, cwd=work, capture_output=True)
        reports = work / project / "Reports"
        page = (reports / "TestRunReport.labs.html").read_text(encoding="utf-8")
        manifest = json.loads((reports / "Run.json").read_text(encoding="utf-8"))
        text = lambda html: re.sub(r"\s+", " ", re.sub(r"<[^>]+>", " ", html)).strip()
        print(f"run {number} {project:8} {'FAILED' if done.returncode else 'passed'} suite {manifest['suite']} partial {manifest['partial']}: "
              + re.search(r'history-summary-line">([^<]*)<', page).group(1))
        for row in re.findall(r'<tr class="labs-row">(.*?)</tr>', page, re.S):
            print("        " + text(row)[:190])
