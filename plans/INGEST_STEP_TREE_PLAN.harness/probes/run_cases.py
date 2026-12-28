"""Runs each case folder through the published `kronikol ingest` and reads the result back with `kronikol query` only.

Usage: python -I run_cases.py <kronikol.exe> <scratch dir> <case folder>...

For each case and each flag set in its variants.json (case A has none: default only) it writes, under
<case>/<variant>/: cmd.txt (the exact command), ingest.log (everything the tool printed), summary.txt, Failures.md
(the digest, copied), and per scenario sN-steps.txt, sN-flow.txt, sN-interactions.json, sN-step-phase.txt and
sN-d0.puml (the scenario's diagram, kept only when small). observed.txt puts each call's stepPath and phase beside
what expected.json says a correct tree gives, and the tree `query steps` lists beside the expected one.

The report itself goes to <scratch dir>/out/<version>/<case>/<variant>, never into the repository. The ingest runs
with KRONIKOL_HISTORY=off and its working directory in the scratch dir, so no history ledger is read or written: run
from a checkout without it, an ingest appends its run to the .kronikol/history.jsonl above the working directory.
"""
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys

sys.stdout.reconfigure(encoding="utf-8", errors="replace")  # -I ignores PYTHONIOENCODING; labels carry ✓ and ✗
K = sys.argv[1]
SCRATCH = pathlib.Path(sys.argv[2])
CASES = [pathlib.Path(p) for p in sys.argv[3:]]
WORK = SCRATCH / "work"
WORK.mkdir(parents=True, exist_ok=True)
ENV = dict(os.environ, KRONIKOL_HISTORY="off")
MAX_DIAGRAM = 16 * 1024
# PROBE_OUT_ROOT=<dir> writes each case's read-back under <dir>/<case>/<variant> instead of beside the inputs: a second
# release's run, kept out of the repository, to compare with the first.
OUT_ROOT = pathlib.Path(os.environ["PROBE_OUT_ROOT"]) if os.environ.get("PROBE_OUT_ROOT") else None
VERSION = subprocess.run([K, "--version"], capture_output=True, text=True).stdout.strip()


def run(args):
    p = subprocess.run([K, *args], cwd=WORK, env=ENV, capture_output=True, text=True, encoding="utf-8", errors="replace")
    return p.returncode, p.stdout, p.stderr


def q(*args):
    code, out, err = run(["query", *args, "--max-bytes", "0"])
    return code, out + (("\n[stderr]\n" + err) if err.strip() else "")


def qtext(target, *args):
    """A text answer, through --out: the tool writes the file as UTF-8, while its redirected stdout is not."""
    if target.exists():
        target.unlink()
    code, out, err = run(["query", *args, "--out", str(target)])
    text = target.read_text(encoding="utf-8") if target.exists() else ""
    if code != 0 or not target.exists():
        text += f"\n[exit {code}]\n{out}{err}"
        target.write_text(text, encoding="utf-8", newline="\n")
    return text


def step_tree(text):
    """The rows `query steps` prints: (path, label, the rest). A row is indented, or opens with its status mark
    (a failed, skipped or assertion row: '✗ 0', '- 1', '· 0.0'); the closing 'N calls · interactions' line is neither."""
    rows = []
    for line in text.splitlines():
        if "calls belong to no step" in line:
            continue
        m = re.match(r"^(?:\s+|[^\w\s]\s+|\s+[^\w\s]\s+)(b?\d+(?:\.\d+)*)\s+(.*)$", line)
        if not m:
            continue
        rest = re.split(r"\s{2,}", m.group(2).strip())
        rows.append((m.group(1), rest[0], " ".join(rest[1:])))
    return rows


def unattributed(text):
    m = re.search(r"^\s*(\d+) calls? belongs? to no step", text, re.M)
    return int(m.group(1)) if m else 0


def first_token(expected):
    return expected.split(" ", 1)[0]


def main():
    for case in CASES:
        expected = json.loads((case / "expected.json").read_text(encoding="utf-8")) if (case / "expected.json").exists() else {}
        variants = json.loads((case / "variants.json").read_text(encoding="utf-8")) if (case / "variants.json").exists() else {"default": []}
        for variant, flags in variants.items():
            vdir = (OUT_ROOT / case.name / variant) if OUT_ROOT else case / variant
            if vdir.exists():
                shutil.rmtree(vdir)
            vdir.mkdir(parents=True)
            out = SCRATCH / "out" / VERSION / case.name / variant
            if out.exists():
                shutil.rmtree(out)
            args = ["ingest", str(case / "interactions.ndjson"), "--tests", str(case / "tests.ndjson"), "-o", str(out), *flags]
            (vdir / "cmd.txt").write_text(
                "cd <scratch>/work && KRONIKOL_HISTORY=off kronikol " + " ".join(f'"{a}"' if " " in a else a for a in args).replace(str(SCRATCH), "<scratch>")
                + f"\n# kronikol = Kronikol.Tool {VERSION} from nuget.org, installed with dotnet tool install --tool-path\n", encoding="utf-8", newline="\n")
            code, so, se = run(args)
            (vdir / "ingest.log").write_text(f"exit {code}\n{so}{se}".replace(str(SCRATCH), "<scratch>"), encoding="utf-8", newline="\n")
            if code != 0:
                print(case.name, variant, "INGEST FAILED", code)
                continue
            if (out / "Failures.md").exists():
                shutil.copy(out / "Failures.md", vdir / "Failures.md")
            qtext(vdir / "summary.txt", "summary", str(out))
            _, scen = q("scenarios", str(out), "--json")
            items = json.loads(scen.split("\n[stderr]")[0])["items"]
            lines = [f"# {case.name} / {variant}: kronikol {VERSION} ingest {' '.join(flags) or '(no flags)'}",
                     f"# StepAttributionMismatch lines in the ingest output: {(so + se).count('StepAttributionMismatch')}"]
            for diag in (so + se).splitlines():
                if re.match(r"^\s+[A-Z][A-Za-z]+: ", diag) or "Mismatch" in diag or "warn" in diag.lower():
                    lines.append("# printed: " + diag.strip()[:300])
            for s in items:
                a = s.get("address") or s.get("id")
                name = s.get("scenario") or ""
                steps = qtext(vdir / f"{a}-steps.txt", "steps", str(out), a)
                qtext(vdir / f"{a}-flow.txt", "flow", str(out), a)
                _, inter = q("interactions", str(out), a, "--json")
                (vdir / f"{a}-interactions.json").write_text(inter.replace(str(SCRATCH).replace("\\", "/"), "<scratch>"), encoding="utf-8", newline="\n")
                phases = qtext(vdir / f"{a}-step-phase.txt", "interactions", str(out), a, "--group-by", "path,step,phase")
                puml = vdir / f"{a}-d0.puml"
                run(["query", "diagram", str(out), f"{a}/d0", "--out", str(puml)])
                if puml.exists() and puml.stat().st_size > MAX_DIAGRAM:
                    size = puml.stat().st_size
                    puml.unlink()
                    (vdir / f"{a}-d0.puml.skipped").write_text(f"{size} bytes, not kept\n", encoding="utf-8")
                phase_by_path = {}
                for pl in phases.splitlines():
                    m = re.match(r"^/(\S+)\s+(\S+)\s+(\S+)\s+\d+", pl)
                    if m:
                        phase_by_path[m.group(1)] = (m.group(2), m.group(3))
                rows = json.loads(inter.split("\n[stderr]")[0])["items"]
                # By test id: the report capitalises a title's first letter, so the name as written may not come back.
                exp = {v["testId"]: v for v in expected.values()}.get(s.get("id"), {})
                lines.append("")
                lines.append(f"== {a}  {name}" + (f"  (testId {exp['testId']})" if exp else ""))
                seen = set()
                for r in rows:
                    call = r["uri"].rsplit("/", 1)[-1]
                    seen.add(call)
                    sp = r.get("stepPath")
                    sp = "null" if sp is None else sp
                    ph = phase_by_path.get(call, ("?", "?"))[1]
                    want = exp.get("calls", {}).get(call)
                    verdict = "" if want is None else ("ok" if first_token(want) == sp else "DIFFERS")
                    lines.append(f"  {call:<24} {r.get('address', ''):<7} stepPath={sp:<8} phase={ph:<8} expected={want if want is not None else '-':<46} {verdict}")
                for call, want in exp.get("calls", {}).items():
                    if call not in seen:
                        lines.append(f"  {call:<24} MISSING from query interactions; expected={want}")
                tree = step_tree(steps)
                lines.append("  tree listed:   " + " | ".join(f"{p} {t}" for p, t, _ in tree))
                if unattributed(steps):
                    lines.append(f"  query steps: {unattributed(steps)} call(s) belong to no step")
                for banner in [x for x in steps.splitlines() if x.startswith("!")]:
                    lines.append("  query steps banner: " + banner)
                if exp:
                    lines.append("  tree expected: " + " | ".join(exp["tree"]))
                    same = [p for p, _, _ in tree] == [x.split(" ", 1)[0] for x in exp["tree"]]
                    lines.append("  tree paths " + ("match" if same else "DIFFER"))
                ranges = [f"{p}:{rest}" for p, _, rest in tree if "[" in rest]
                if ranges:
                    lines.append("  calls per step (query steps): " + " | ".join(ranges))
            (vdir / "observed.txt").write_text("\n".join(lines).replace(str(SCRATCH), "<scratch>") + "\n", encoding="utf-8", newline="\n")
            print("\n".join(lines))
            print()


main()
