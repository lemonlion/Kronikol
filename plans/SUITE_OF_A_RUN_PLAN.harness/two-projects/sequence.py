"""Two test projects of one repository, run after each other the way `dotnet test` on a solution runs them, several times over,
each run writing the ledger itself. What each run said of its history, and what the ledger holds at the end.

usage: python sequence.py <work dir> <where: local|ci> <mode: default|assembly> [src dir]
  local  off CI: the ledger the repository's .kronikol/ holds, a run id per process
  ci     under GitHub Actions: KRONIKOL_HISTORY names one file, one run id for both projects
  mode   default: SuiteName not set (5.35.2 finds none); assembly: SuiteName = the test assembly's name

Both projects hold "Message Handler Tests > Handles the message". Orders breaks it in runs 3 and 4 and mends it in run 5;
Payments never breaks.
"""
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys

work, where, mode = pathlib.Path(sys.argv[1]).resolve(), sys.argv[2], sys.argv[3]
src = pathlib.Path(sys.argv[4]).resolve() if len(sys.argv) > 4 else pathlib.Path(__file__).parent.resolve() / "src"
PLAN = [(0, 0), (0, 0), (1, 0), (1, 0), (0, 0)]

shutil.rmtree(work, ignore_errors=True)
work.mkdir(parents=True)
if where == "local":
    (work / ".git").mkdir()  # what the ledger's search looks for: a repository's root
for project in ("Orders", "Payments"):
    shutil.copytree(src / f"{project}.Api.Tests" / "bin" / "Debug" / "net10.0", work / project, ignore=shutil.ignore_patterns("Reports"))
ledger = work / ".kronikol" / "history.jsonl"
ledger.parent.mkdir(exist_ok=True)

clean = {k: v for k, v in os.environ.items() if not k.startswith(("GITHUB_", "BUILD_", "SYSTEM_", "TF_", "KRONIKOL_"))}
lines = []


def said(project):
    """What the run itself wrote about its history: the labs page's summary line, its partial note, each scenario's row."""
    page = (work / project / "Reports" / "TestRunReport.labs.html").read_text(encoding="utf-8")
    summary = re.search(r'history-summary-line">([^<]*)<', page)
    rows = re.findall(r'<tr class="labs-row">(.*?)</tr>', page, re.S)
    text = lambda html: re.sub(r"\s+", " ", re.sub(r"<[^>]+>", " ", html)).strip()
    absent = re.search(r"(\d+) absent", summary.group(1) if summary else "")
    partial = json.loads((work / project / "Reports" / "Run.json").read_text(encoding="utf-8"))["partial"]
    return (summary.group(1) if summary else "(none)"), partial, [text(r)[:150] for r in rows], absent


for number, breaks in enumerate(PLAN, 1):
    for project, broken in zip(("Orders", "Payments"), breaks):
        env = dict(clean, PROBE_BREAK=str(broken), PROBE_SUITE_NAME=mode, DOTNET_CLI_TELEMETRY_OPTOUT="1", KRONIKOL_KEEP_RUNS="off")
        if where == "ci":
            env.update(GITHUB_ACTIONS="true", GITHUB_RUN_ID=str(9000 + number), GITHUB_RUN_ATTEMPT="1", GITHUB_RUN_NUMBER=str(number),
                       GITHUB_REF_NAME="main", GITHUB_SHA=f"abc{number}", GITHUB_REPOSITORY="x/y", GITHUB_SERVER_URL="https://github.example",
                       KRONIKOL_HISTORY=str(ledger))
        done = subprocess.run(["dotnet", "vstest", str(work / project / f"{project}.Api.Tests.dll")], env=env, cwd=work,
                              capture_output=True, text=True, encoding="utf-8", errors="replace")
        summary, partial, rows, _ = said(project)
        failed = "FAILED" if done.returncode else "passed"
        lines.append(f"run {number} {project:8} {failed:6} says: {summary}{'  [partial]' if partial else ''}")
        lines += [f"        {row}" for row in rows if "stable" not in row.lower()]

lines.append("--- the ledger at the end")
rosters = {}
for raw in ledger.read_text(encoding="utf-8").splitlines():
    entry = json.loads(raw)
    if entry.get("t") == "roster":
        rosters[entry.get("id") or entry.get("hash")] = entry
    if entry.get("t") == "run":
        roster = rosters.get(entry.get("roster"), {})
        names = roster.get("names") or []
        cells = ", ".join(f"{name}={result}{'' if attempt in ('1', '-', '?') else ' (attempt ' + attempt + ')'}" for name, result, attempt in
                          zip(names, entry["results"], entry.get("attempts") or "1" * len(names)))
        lines.append(f"{entry['id'][:28]:28} suite={entry.get('suite')!s:20} partial={entry.get('partial')!s:5} {cells or entry['results']}")
(work / "result.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
print("\n".join(lines))
