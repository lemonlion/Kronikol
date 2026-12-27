"""Do the snippets the wiki gives work below the block? usage: snippets.py <rg-dir> <gitignore> <block> <work>"""
import pathlib, shutil, subprocess, sys
sys.stdout.reconfigure(encoding="utf-8")
rgs = {p.name: next(p.rglob("rg.exe")) for p in sorted(pathlib.Path(sys.argv[1]).iterdir()) if p.name in ("14.1.1", "16.0.0")}
gitignore, block, work = pathlib.Path(sys.argv[2]).read_text("utf-8"), pathlib.Path(sys.argv[3]).read_text("utf-8"), pathlib.Path(sys.argv[4])
shutil.rmtree(work, ignore_errors=True)
files = ["TestResults/run-1/Failures.md", "TestResults/run-1/Failures.jsonl", "TestResults/run-1/CLAUDE.md", "TestResults/run-1/AGENTS.md", "TestResults/run-1/TestRunReport.krkl",
         "TestResults/run-1/runs/gh_1/Failures.md", "services/a/test/A.Tests/TestResults/Failures.md", "services/a/test/A.Tests/TestResults/a.trx",
         "infra/bin/app.ts", "infra/bin/lib/stack.ts", "bin/notes/plan.md", "bin/notes/deep/more.md", "tests/A/bin/Debug/net10.0/Reports/Failures.md", "tests/A/bin/Debug/net10.0/a.json"]
for f in files:
    p = work / f; p.parent.mkdir(parents=True, exist_ok=True); p.write_text("x")
subprocess.run(["git", "init", "-q"], cwd=work, check=True)
(work / ".gitignore").write_text(gitignore + "\n!/infra/bin/\n", "utf-8", newline="\n")
group = "!**/TestResults/\n**/TestResults/**\n!**/TestResults/**/\n**/TestResults/**/runs/\n" + "".join(f"!**/TestResults/**/{f}\n" for f in ("Failures.md", "Failures.jsonl", "CLAUDE.md", "AGENTS.md"))
for name, extra in (("the block alone", ""), ("the TestResults group below it", group), ("!/infra/bin/** below it", "!/infra/bin/**\n"), ("!/bin/notes/ alone", "!/bin/notes/\n"), ("!/bin/notes/ and !/bin/notes/**", "!/bin/notes/\n!/bin/notes/**\n")):
    (work / ".ignore").write_text(block + extra, "utf-8", newline="\n")
    lists = {v: sorted(subprocess.run([str(rg), "--files"], cwd=work, capture_output=True, text=True).stdout.replace("\\", "/").split()) for v, rg in rgs.items()}
    same = len({tuple(l) for l in lists.values()}) == 1
    print(f"{name}  (14.1.1 and 16.0.0 agree: {same})"); print("    " + "\n    ".join(lists["16.0.0"]))
