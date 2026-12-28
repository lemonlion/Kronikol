#!/usr/bin/env python3
"""Runs classes of the compiled Kronikol.Tests.exe in parallel parts, against product DLLs swapped in.

    python parts.py --base <compiled net10.0 folder> --dlls <folder with Kronikol.dll and Kronikol.Tool.dll, or -> --classes <file>
                    --out <folder for the parts, under a bin/Debug-like folder> --parts 5 [--threads 3] [--slow name,name]

Each part gets a copy of the folder, so parts never share a file. The totals are added up, because a filter that matches
nothing exits 0.
"""
import argparse
import concurrent.futures
import os
import re
import shutil
import subprocess
import sys
import time


def main():
    sys.stdout.reconfigure(encoding="utf-8")  # Whatever code page the shell has.
    p = argparse.ArgumentParser()
    p.add_argument("--base", required=True)
    p.add_argument("--dlls", required=True)
    p.add_argument("--classes", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--parts", type=int, default=5)
    p.add_argument("--threads", type=int, default=3)
    p.add_argument("--timeout", type=int, default=1500)
    a = p.parse_args()
    with open(a.classes, "rb") as f:
        classes = [l.strip() for l in f.read().decode("utf-8-sig").splitlines() if l.strip()]
    os.makedirs(a.out, exist_ok=True)

    def run(n):
        mine = classes[n::a.parts]
        folder = os.path.join(a.out, "part%d" % (n + 1))
        if not os.path.isdir(folder):
            shutil.copytree(a.base, folder)
        if a.dlls != "-":
            for name in ("Kronikol.dll", "Kronikol.pdb", "Kronikol.Tool.dll", "Kronikol.Tool.pdb"):
                shutil.copyfile(os.path.join(a.dlls, name), os.path.join(folder, name))
        args = [os.path.join(folder, "Kronikol.Tests.exe"), "-maxThreads", str(a.threads)]
        for c in mine:
            args += ["-class", c]
        env = dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_KEEP_RUNS="off")
        started = time.time()
        log = os.path.join(a.out, "part%d.log" % (n + 1))
        with open(log, "wb") as f:
            try:
                code = subprocess.run(args, stdout=f, stderr=subprocess.STDOUT, env=env, cwd=folder, timeout=a.timeout).returncode
            except subprocess.TimeoutExpired:
                code = "TIMED OUT"
        with open(log, "rb") as f:
            text = f.read().decode("utf-8", "replace")
        m = re.search(r"Total: (\d+), Errors: (\d+), Failed: (\d+), Skipped: (\d+)", text)
        failed = [l.strip()[:-7] for l in text.splitlines() if l.strip().endswith("[FAIL]")]
        return n + 1, len(mine), code, tuple(int(x) for x in m.groups()) if m else None, failed, time.time() - started

    total = [0, 0, 0, 0]
    with concurrent.futures.ThreadPoolExecutor(a.parts) as pool:
        for n, count, code, sums, failed, took in pool.map(run, range(a.parts)):
            print("part %d: %d classes, exit %s, %s in %.0f s" % (n, count, code, "total %d, errors %d, failed %d, skipped %d" % sums if sums else "NO SUMMARY", took), flush=True)
            for f in sorted(set(failed)):
                print("   FAIL " + f)
            if sums:
                total = [x + y for x, y in zip(total, sums)]
    print("all parts: total %d, errors %d, failed %d, skipped %d, from %d classes" % (*total, len(classes)))


if __name__ == "__main__":
    main()
