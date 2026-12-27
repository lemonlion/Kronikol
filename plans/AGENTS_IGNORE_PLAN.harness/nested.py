"""A .ignore in the test project's own folder, as a scaffolded project has it. usage: nested.py <rg-dir> <gitignore> <block> <work>"""
import pathlib, shutil, subprocess, sys
rgs = {p.name: next(p.rglob("rg.exe")) for p in sorted(pathlib.Path(sys.argv[1]).iterdir())}
gitignore, block, work = pathlib.Path(sys.argv[2]).read_text("utf-8"), pathlib.Path(sys.argv[3]).read_text("utf-8"), pathlib.Path(sys.argv[4])
project = "services/a/test/A.Tests"
files = [f"{project}/bin/Debug/net10.0/Reports/{f}" for f in ("Failures.md", "CLAUDE.md", "TestRunReport.krkl", "runs/gh_1/Failures.md")] + [f"{project}/{f}" for f in ("A.cs", "bin/Debug/net10.0/A.deps.json", "TestResults/a.trx")] + ["src/Program.cs"]
print(f"{'':<34}" + "".join(f"{v:<42}" for v in rgs))
for where in ("no .ignore", "at the root", "in the project", "both"):
    shutil.rmtree(work, ignore_errors=True)
    for f in files:
        p = work / f; p.parent.mkdir(parents=True, exist_ok=True); p.write_text("x")
    subprocess.run(["git", "init", "-q"], cwd=work, check=True)
    (work / ".gitignore").write_text(gitignore, "utf-8", newline="\n")
    for at in {"at the root": ["."], "in the project": [project], "both": [".", project]}.get(where, []):
        (work / at / ".ignore").write_text(block, "utf-8", newline="\n")
    for mode, cwd, args in (("whole repository", work, []), ("rg <project>", work, [project]), ("cd <project>", work / project, [])):
        row = []
        for rg in rgs.values():
            out = subprocess.run([str(rg), "--files", *args], cwd=cwd, capture_output=True, text=True).stdout.replace("\\", "/").split()
            names = sorted(o.rsplit("/", 1)[-1] if "/runs/" not in o else "runs!" for o in out if "bin/" in o or "TestResults" in o)
            row.append(" ".join(names) or "nothing")
        print(f"{where + ', ' + mode:<34}" + "".join(f"{r:<42}" for r in row))
