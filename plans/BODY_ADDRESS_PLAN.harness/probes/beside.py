"""What the plan says beside the main table: findings B1, B2, B4 and B6, `services`' columns, and query.py's grep.

Usage: python beside.py <Kronikol.Tool.dll> <query.py> <fixtures dir from make_fixtures.py> <out file>
"""
import json
import os
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_fixtures import call, report, scenario  # noqa: E402

dll, script, fx, out = sys.argv[1:5]
same_values = ['{"a":1,"b":2}', '{ "a": 1, "b": 2 }', '{"b":2,"a":1}', '{"a":1.0,"b":2}']
for name, bodies in (("formatting.json", same_values), ("accents.json", ['{"name":"' + "é" * 100 + '"}'])):
    with open(os.path.join(fx, name), "w", encoding="utf-8") as handle:
        json.dump(report([scenario(0, name, [call(n, "shop", "GET", "http://shop/x", None, b) for n, b in enumerate(bodies, 1)])]), handle)

failed = call(2, "bank", "GET", "http://bank/status", None, '{"error":"down"}', status=500)
failed[1]["statusText"] = "InternalServerError"
with open(os.path.join(fx, "answers.json"), "w", encoding="utf-8") as handle:
    json.dump(report([scenario(0, "Retried", [call(1, "bank", "GET", "http://bank/status", None, '{"ok":true}'), failed])]), handle)

tool, python = ["dotnet", dll, "query"], [sys.executable, script]
CASES = [
    ("B1: the footer names --body", [*tool, "body", "run.json", "s0/i3", "--keys"]),
    ("B1: and body refuses it", [*tool, "body", "run.json", "s0/i3", "--body"]),
    ("B2: spacing", [*tool, "diff", "formatting.json", "s0/i1", "s0/i3"]),
    ("B2: key order", [*tool, "diff", "formatting.json", "s0/i1", "s0/i5"]),
    ("B2: 1 against 1.0", [*tool, "diff", "formatting.json", "s0/i1", "s0/i7"]),
    ("B2: --count", [*tool, "diff", "formatting.json", "s0/i1", "s0/i3", "--count"]),
    ("B4: 211 bytes of UTF-8 in 111 characters", [*tool, "body", "accents.json", "s0/i1", "--keys"]),
    ("B6: one request answered 200, then 500", [*tool, "interactions", "answers.json"]),
    ("B6: folded into one row, with no status", [*tool, "interactions", "answers.json", "--group"]),
    ("services has no column of distinct bodies", [*tool, "services", "run.json"]),
    ("query.py: two bodies hold the needle", [*python, "grep", "run.json", '"id"']),
]
env = {**os.environ, "KRONIKOL_HISTORY": "off", "PYTHONIOENCODING": "utf-8"}
with open(out, "w", encoding="utf-8", newline="\n") as handle:
    for what, command in CASES:
        done = subprocess.run(command, cwd=fx, env=env, capture_output=True, text=True, encoding="utf-8")
        if done.returncode not in (0, 1, 2):
            raise SystemExit(f"did not start: {command}: {done.stderr[:200]}")
        shown = " ".join(["query.py" if command[0] == sys.executable else "kronikol query", *command[2 if command[0] == sys.executable else 3:]])
        handle.write(f"### {what}\n$ {shown}\n{done.stdout.rstrip()}\n" + (f"[stderr] {done.stderr.rstrip()}\n" if done.stderr else "") + f"[exit {done.returncode}]\n\n")
