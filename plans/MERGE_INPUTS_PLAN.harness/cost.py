#!/usr/bin/env python3
"""MERGE_INPUTS_PLAN.md harness: what a sweep over many strays costs (#154).

    python cost.py --kronikol <command> --repo <repository root> --work <new folder> [--files 1000]

Two shards alone, then the same two among small JSON files written a moment before, as a checkout or a node_modules folder holds
them. The first sweep is the first time anything opens those files; the ones after it are not.
"""
import argparse
import json
import os
import shutil
import subprocess
import time

p = argparse.ArgumentParser()
for name in ("kronikol", "repo", "work"):
    p.add_argument("--" + name, required=True)
p.add_argument("--files", type=int, default=1000)
a = p.parse_args()
data = os.path.join(a.repo, "tests", "Kronikol.Tests", "TestData", "Reports")
root = os.path.join(os.path.abspath(a.work), "in")


def merge(what):
    started = time.time()
    r = subprocess.run([a.kronikol, "merge", root, "-o", os.path.join(os.path.abspath(a.work), "out", "r.html"), "--no-json"], capture_output=True, timeout=170)
    left = [l for l in r.stderr.decode("utf-8", "replace").splitlines() if l.startswith("left ")]
    print("%-34s exit %s in %5.1f s; %s" % (what, r.returncode, time.time() - started, left[0][:60] if left else "nothing left"), flush=True)


for folder, name in (("orders", "all-passing.mergeable.json"), ("payments", "failing-with-steps.mergeable.json")):
    os.makedirs(os.path.join(root, folder))
    shutil.copyfile(os.path.join(data, name), os.path.join(root, folder, "TestRunReport.json"))
merge("two shards alone, first run")
merge("two shards alone")
body = json.dumps({"name": "x", "version": "1.0.0", "dependencies": {"a%d" % i: "^1.0.0" for i in range(25)}}, indent=2).encode()
for i in range(a.files):
    folder = os.path.join(root, "node_modules", "p%03d" % (i // 60))
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, "f%05d.json" % i), "wb") as f:
        f.write(body)
merge("and %d new files, first sweep" % a.files)
merge("and the same files again")
