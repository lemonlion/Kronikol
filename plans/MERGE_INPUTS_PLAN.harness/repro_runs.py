#!/usr/bin/env python3
"""MERGE_INPUTS_PLAN.md harness: merge each real reports folder runs.cs wrote, and list the first root keys of every .json and
.krkl a run and a merge write (#154).

    python repro_runs.py --kronikol <command> --runs <folder runs.cs wrote> --work <new folder>
"""
import argparse
import concurrent.futures
import json
import os
import re
import subprocess
import sys


def first_keys(kronikol, path, scratch, count=3):
    """The first root property names, in file order. A .krkl is decoded by the tool first."""
    if path.lower().endswith(".krkl"):
        decoded = os.path.join(scratch, re.sub(r"[^A-Za-z0-9]", "_", path)[-120:] + ".json")
        p = subprocess.run([kronikol, "decode", path, "-o", decoded], capture_output=True, timeout=60)
        if not os.path.isfile(decoded):
            p = subprocess.run([kronikol, "decode", path], capture_output=True, timeout=60)
            text = p.stdout.decode("utf-8-sig", "replace")
        else:
            with open(decoded, "rb") as f:
                text = f.read().decode("utf-8-sig")
    else:
        with open(path, "rb") as f:
            text = f.read().decode("utf-8-sig", "replace")
    if not text.strip():
        return "(empty)"
    try:
        pairs = json.loads(text, object_pairs_hook=lambda p: p)
    except ValueError as e:
        return "(not JSON: %s)" % e
    if not isinstance(pairs, list) or (pairs and not isinstance(pairs[0], tuple)):
        return "(not an object)"
    return ", ".join(k for k, _ in pairs[:count])


def main():
    sys.stdout.reconfigure(encoding="utf-8")  # Whatever code page the shell has.
    p = argparse.ArgumentParser()
    p.add_argument("--kronikol", required=True)
    p.add_argument("--runs", required=True)
    p.add_argument("--work", required=True)
    a = p.parse_args()
    os.makedirs(a.work, exist_ok=True)
    folders = sorted(d for d in os.listdir(a.runs) if os.path.isdir(os.path.join(a.runs, d)))

    def merge(name):
        out = os.path.join(a.work, name, "TestRunReport.html")
        r = subprocess.run([a.kronikol, "merge", os.path.join(a.runs, name), "-o", out], capture_output=True, timeout=120)
        text = r.stdout.decode("utf-8", "replace")
        n = re.search(r"Merging (\d+) report file", text)
        err = [l.replace(a.runs, "<runs>") for l in r.stderr.decode("utf-8", "replace").splitlines() if l.strip()]
        return name, r.returncode, n.group(1) if n else "0", err[:3]

    with concurrent.futures.ThreadPoolExecutor(6) as pool:
        for name, code, n, err in pool.map(merge, folders):
            print("== %s: exit %s, read %s file(s)" % (name, code, n))
            for l in err:
                print("   stderr: " + l[:330])

        print()
        print("first root keys of every .json and .krkl")
        files = []
        for top in (a.runs, a.work):
            for d, _, names in os.walk(top):
                files += [os.path.join(d, f) for f in names if f.lower().endswith((".json", ".krkl")) and "decoded" not in d]
        scratch = os.path.join(a.work, "decoded")
        os.makedirs(scratch, exist_ok=True)
        rows = {}
        for path, keys in zip(files, pool.map(lambda f: first_keys(a.kronikol, f, scratch), files)):
            where = "a merge" if path.startswith(a.work) else "a run"
            rows.setdefault((where, os.path.basename(path), keys), []).append(path)
        for (where, name, keys), paths in sorted(rows.items()):
            print("   %-8s %-28s x%-2d %s" % (where, name, len(paths), keys))


if __name__ == "__main__":
    main()
