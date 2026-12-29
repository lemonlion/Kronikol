"""Runs each scaffolded test project under a named runner and prints what its host exposes and the suite its report recorded.

usage: python matrix.py <out dir> <results json> <runner> [project ...]
runners: test (dotnet test --no-build), exe (the project's own executable), vstest (dotnet vstest <dll>),
         vsconsole (Visual Studio's vstest.console.exe <dll>)
"""
import concurrent.futures
import glob
import json
import os
import pathlib
import shutil
import subprocess
import sys

root, results, runner = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]), sys.argv[3]
only = sys.argv[4:]
VSCONSOLE = (glob.glob(r"C:\Program Files\Microsoft Visual Studio\2022\*\Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe") + [None])[0]


def run(project: pathlib.Path):
    name = project.name
    output = project / "bin" / "Debug" / "net10.0"
    dll = output / (name + ".dll")
    facts_dir = root / ".facts" / runner / name
    shutil.rmtree(facts_dir, ignore_errors=True)
    shutil.rmtree(output / "Reports", ignore_errors=True)
    env = dict(os.environ, HOST_FACTS_DIR=str(facts_dir), KRONIKOL_HISTORY="off", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    for key in list(env):
        if key.startswith(("GITHUB_", "BUILD_", "SYSTEM_", "TF_BUILD")):
            del env[key]
    command = {
        "test": ["dotnet", "test", str(project / (name + ".csproj")), "--no-build", "--nologo"],
        "exe": [str(output / (name + ".exe"))],
        "vstest": ["dotnet", "vstest", str(dll)],
        "vsconsole": [str(VSCONSOLE), str(dll)],
    }[runner]
    done = subprocess.run(command, cwd=output if runner == "exe" else project, env=env, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=240)
    manifest = output / "Reports" / "Run.json"
    suite = json.loads(manifest.read_text(encoding="utf-8"))["suite"] if manifest.exists() else "(no report)"
    facts = [json.loads(f.read_text(encoding="utf-8")) for f in sorted(facts_dir.glob("*.json"))] if facts_dir.exists() else []
    return name, done.returncode, suite, facts, (done.stdout + done.stderr)[-1500:]


projects = [p for p in sorted(root.glob("Shop.Tests.*")) if (p / "bin").exists() and (not only or p.name.split(".")[-1] in only)]
rows = []
with concurrent.futures.ThreadPoolExecutor(6) as pool:
    for name, code, suite, facts, tail in pool.map(run, projects):
        last = facts[-1] if facts else {}
        first = (last.get("appContextDepsFiles") or [None])[0]
        rows.append({"project": name, "exit": code, "suite": suite, "hosts": len(facts), "entry": last.get("entryAssembly"),
                     "depsInBase": last.get("depsFilesInBase"), "firstDepsFile": first, "allDepsFiles": last.get("appContextDepsFiles"),
                     "baseIsTestDir": os.path.normcase(os.path.normpath(last.get("baseDirectory") or "")) == os.path.normcase(os.path.normpath(last.get("testAssemblyDirectory") or ".")),
                     "processPath": last.get("processPath"), "commandLine": last.get("commandLine"), "tail": tail if suite == "(no report)" or not facts else None})
results.write_text(json.dumps(rows, indent=1), encoding="utf-8")
print(f"{'project':32} {'exit':4} {'suite recorded':32} {'entry assembly':30} {'deps':4} first of APP_CONTEXT_DEPS_FILES")
for r in rows:
    first = os.path.basename((r["firstDepsFile"] or "(none)").replace("\\", "/"))
    print(f"{r['project']:32} {r['exit']:<4} {str(r['suite']):32} {str(r['entry']):30} {len(r['depsInBase'] or []):<4} {first}  base=test dir: {r['baseIsTestDir']}  process: {os.path.basename((r['processPath'] or '').replace(chr(92), '/'))}")
    if r["tail"]:
        print("    " + r["tail"].strip().replace("\n", "\n    ")[-900:])
