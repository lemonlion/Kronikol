"""Prints the per-call rows of every case's observed.txt as one table: case/variant, scenario, call, the step a correct
tree gives it, the stepPath and phase the published tool gave it, and the two trees. Used for the detail half of
results/probe-5.31.x.txt.

Usage: python -I make_table.py [<probes dir>]
"""
import pathlib
import re
import sys

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
root = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else pathlib.Path(__file__).parent
ORDER = ["default", "chrono", "setup", "pfs", "pfs-setup", "chrono-pfs-setup"]

print(f"{'case/variant':<34} {'scenario (testId)':<16} {'call':<22} {'correct tree':<12} {'observed':<9} {'phase':<7} verdict")
for case in sorted(p for p in root.iterdir() if p.is_dir()):
    variants = sorted((v for v in case.iterdir() if (v / "observed.txt").exists()), key=lambda v: ORDER.index(v.name) if v.name in ORDER else 99)
    for v in variants:
        text = (v / "observed.txt").read_text(encoding="utf-8")
        test = None
        for line in text.splitlines():
            m = re.match(r"^== (\S+)\s+.*\(testId (\S+)\)$", line)
            if m:
                test = m.group(2)
                continue
            if line.startswith("== "):
                test = None
                continue
            if test is None:
                continue
            m = re.match(r"^\s+(\S+)\s+(s\d+/i\d+)\s+stepPath=(\S+)\s+phase=(\S+)\s+expected=(.*?)\s+(ok|DIFFERS)$", line)
            if m:
                call, _, got, phase, want, verdict = m.groups()
                print(f"{case.name + '/' + v.name:<34} {test:<16} {call:<22} {want.split(' ', 1)[0]:<12} {got:<9} {phase:<7} {verdict}")
                continue
            m = re.match(r"^\s+tree (listed|expected):\s+(.*)$", line)
            if m and v.name == "default":
                print(f"{'':<34} {test:<16} tree {m.group(1):<8}: {m.group(2)}")
            m = re.match(r"^\s+query steps: (\d+) call\(s\) belong to no step$", line)
            if m and v.name == "default":
                print(f"{'':<34} {test:<16} query steps: {m.group(1)} call(s) belong to no step")
