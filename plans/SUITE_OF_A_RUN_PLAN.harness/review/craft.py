"""Craft ledgers, fragments and small reports for the review of #194's plan."""
import hashlib, json, os, pathlib, subprocess, sys
sys.stdout.reconfigure(encoding="utf-8")
S = pathlib.Path(__file__).parent
W = S / "w"
NEW = r"C:/Code/Kronikol-194/src/Kronikol.Tool/bin/Debug/net10.0/Kronikol.Tool.exe"
OLD = r"C:/Code/Kronikol-246/src/Kronikol.Tool/bin/Debug/net10.0/Kronikol.Tool.exe"

def sid(suite, feature, name):
    s = f"{feature}::{name}"
    if suite: s = f"{suite}::{s}"
    return hashlib.sha256(s.encode()).hexdigest()[:16]

def rhash(suite, ids):
    return hashlib.sha256(((suite if suite is not None else "\u0001") + "\n" + "|".join(ids)).encode()).hexdigest()[:16]

def roster(suite, names, feature="Messages", ids=None):
    ids = ids or [sid(suite, feature, n) for n in names]
    slots, seen = [], {}
    for i in ids:
        slots.append(seen.get(i, 0)); seen[i] = seen.get(i, 0) + 1
    return {"t": "roster", "hash": rhash(suite, ids), "suite": suite, "ids": ids, "slots": slots, "names": names,
            "features": [feature] * len(names), "sources": [None] * len(names)}

def run(id, suite, r, results, at, branch=None, partial=False, aliases=None, generator="5.35.2", attempts=None, durations=None, **more):
    n = len(r["ids"])
    out = {"t": "run", "id": id, "suite": suite, "partial": partial, "at": at, "branch": branch, "commit": None, "provider": "GitHubActions" if branch else None,
           "url": None, "generator": generator, "shards": 1, "roster": r["hash"], "results": results, "attempts": attempts or "." * n,
           "durations": durations or [100] * n}
    out.update(more)
    if aliases: out["aliases"] = aliases
    return out

def aliases_of(suite, names, feature="Messages"):
    return {sid(None, feature, n): sid(suite, feature, n) for n in names}

def at(n, day=1):
    return f"2026-12-{day:02d}T{n // 60:02d}:{n % 60:02d}:00Z"

def ledger(path, lines):
    path = pathlib.Path(path); path.parent.mkdir(parents=True, exist_ok=True)
    out, seen = [json.dumps({"t": "header", "historyFormatVersion": 1, "generator": "5.35.2"})], set()
    for r, line in lines:
        if r["hash"] not in seen:
            seen.add(r["hash"]); out.append(json.dumps(r))
        out.append(json.dumps(line))
    path.write_text("\n".join(out) + "\n", encoding="utf-8", newline="\n")
    return path

def report(folder, suite, names, results, end, fragment=None, r=None, feature="Messages", ci=None, name="report.json", ids=None):
    folder = pathlib.Path(folder); folder.mkdir(parents=True, exist_ok=True)
    scenarios = [{"id": f"t{i}", "name": n, "result": "Failed" if results[i] == "F" else "Passed", "durationSeconds": 0.1,
                  "stableId": (ids or [sid(suite, feature, x) for x in names])[i], "steps": [], "httpInteractions": [],
                  **({"errorMessage": "boom"} if results[i] == "F" else {})} for i, n in enumerate(names)]
    doc = {"kronikolVersion": "5.35.3" if suite else "5.35.2", "formatVersion": 1, "suite": suite, "startTime": end, "endTime": end}
    if ci: doc["ci"] = ci
    doc["features"] = [{"name": feature, "scenarios": scenarios}]
    p = folder / name
    p.write_text(json.dumps(doc), encoding="utf-8")
    f = folder / "History.run.json"
    if fragment is not None:
        f.write_text(json.dumps({"historyFormatVersion": 1, "generator": fragment.get("generator", "x"), "roster": r, "run": fragment}, indent=1), encoding="utf-8")
    elif f.exists():
        f.unlink()
    return p

ENV = {k: v for k, v in os.environ.items() if not k.startswith(("GITHUB_", "BUILD_", "SYSTEM_", "TF_", "KRONIKOL_"))}

def tool(which, *args, env=None, show=40, quiet=False):
    done = subprocess.run([which, *map(str, args)], env={**ENV, **(env or {})}, cwd=W, capture_output=True, text=True, encoding="utf-8", errors="replace")
    label = "5.35.2   " if which == OLD else "prototype"
    print(f"[{label}] kronikol {' '.join(pathlib.Path(str(a)).name if os.sep in str(a) or '/' in str(a) else str(a) for a in args)} -> exit {done.returncode}")
    if not quiet:
        for line in (done.stdout + done.stderr).strip().splitlines()[:show]:
            print("     " + line[:230])
    return done.returncode, done.stdout + done.stderr
