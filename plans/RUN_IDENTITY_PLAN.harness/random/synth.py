import sys, io
# Reports, fragments and ledgers made by hand, so that a folder of months takes no test host. By the second reviewer of #230's code.
import hashlib, json, os, random, subprocess, sys, datetime as dt
sys.stdout.reconfigure(encoding='utf-8')
# The tool to ask (K) and a scratch folder (SW), as the probes beside this take them.
K, S = os.environ["K"], os.environ["SW"].replace("\\", "/")

def sid(name): return hashlib.sha256(name.encode()).hexdigest()[:16]
def rhash(suite, ids): return hashlib.sha256(((suite if suite is not None else "\u0001") + "\n" + "|".join(ids)).encode()).hexdigest()[:16]
def iso(t): return t.strftime("%Y-%m-%dT%H:%M:%SZ")
RES = {"P": "Passed", "F": "Failed", "S": "Skipped"}

def dirname(id):  # HistoryRunId.DirectoryName for the ids used here
    return "".join(c if (c.isascii() and (c.isalnum() or c in "._-")) else "_" for c in id)

def gh_ci(run, attempt=1, branch="main"):
    return {"provider": "GitHubActions", "buildNumber": "7", "branch": branch, "commitSha": "abc%s" % run, "pipelineUrl": "https://github.com/o/r/actions/runs/%s" % run,
            "repository": "o/r", "runId": str(run), "runAttempt": str(attempt)}
def ado_ci(run, branch="main"):
    return {"provider": "AzureDevOps", "buildNumber": "2026.%s" % run, "branch": branch, "commitSha": "abc%s" % run, "pipelineUrl": None, "repository": "r", "runId": str(run)}

# scenarios: list of (name, result char, seconds)
def report(suite, ids, ci, end, scens, start=None, version="5.35.2"):
    start = start or end - dt.timedelta(seconds=30)
    d = {"kronikolVersion": version, "formatVersion": 1, "mergeableFormatVersion": 1, "suite": suite, "startTime": iso(start), "endTime": iso(end),
         "features": [{"name": "Orders", "labels": [], "scenarios": [
             dict({"id": sid(name + iso(end) + str(i) + str(random.random())), "stableId": sid(name), "name": name, "result": RES[r], "durationSeconds": s, "labels": [], "categories": [], "steps": []},
                  **({"errorMessage": "Expected 201 but found 500"} if r == "F" else {})) for i, (name, r, s) in enumerate(scens)]}]}
    if ci: d["ciMetadata"] = ci
    if ids: d["runIds"] = list(ids)
    return d

def fragment(suite, id, ci, end, scens, generator="5.35.2", shapes=False):
    sids = [sid(n) for n, _, _ in scens]; seen = {}; slots = []
    for x in sids: slots.append(seen.get(x, 0)); seen[x] = slots[-1] + 1
    h = rhash(suite, sids)
    run = {"t": "run", "id": id, "suite": suite, "partial": None, "at": iso(end), "branch": ci["branch"] if ci else None, "commit": ci["commitSha"] if ci else None,
           "provider": ci["provider"] if ci else None, "url": ci["pipelineUrl"] if ci else None, "generator": generator, "shards": 1, "roster": h,
           "results": "".join(r for _, r, _ in scens), "attempts": "-" * len(scens), "durations": [round(s * 1000) if s > 0 else None for _, _, s in scens],
           "errors": ["e1" if r == "F" else None for _, r, _ in scens], "errorText": {"e1": "Expected 201 but found 500"} if any(r == "F" for _, r, _ in scens) else {}, "deps": []}
    return {"historyFormatVersion": 1, "generator": generator, "roster": {"t": "roster", "hash": h, "suite": suite, "ids": sids, "slots": slots,
            "names": [n for n, _, _ in scens], "features": ["Orders"] * len(scens), "sources": [None] * len(scens)}, "run": run}

def write(folder, rep, frag=None, name="TestRunReport.json"):
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, name), "w", encoding="utf-8") as f: json.dump(rep, f)
    if frag:
        with open(os.path.join(folder, "History.run.json"), "w", encoding="utf-8") as f: json.dump(frag, f, indent=1)

def lines(ledger):
    out = []
    if not os.path.exists(ledger): return out
    for l in open(ledger, encoding="utf-8"):
        l = l.strip()
        if l:
            try: d = json.loads(l)
            except ValueError: continue
            if d.get("t") == "run": out.append(d)
    return out

def tool(args, env=None, exe=K, cwd=None):
    e = {k: v for k, v in os.environ.items() if not k.startswith(("GITHUB", "TF_BUILD", "BUILD_", "SYSTEM_", "CI", "GITLAB", "KRONIKOL"))}
    e["KRONIKOL_HISTORY"] = S + "/nowhere.jsonl"; e["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    e.update(env or {})
    p = subprocess.run([exe] + list(args), env=e, capture_output=True, text=True, encoding="utf-8", errors="replace", cwd=cwd, timeout=170)
    return p.returncode, p.stdout, p.stderr

def ghenv(run, attempt=1, branch="main", base=None):
    e = {"GITHUB_ACTIONS": "true", "CI": "true", "GITHUB_RUN_ID": str(run), "GITHUB_RUN_ATTEMPT": str(attempt), "GITHUB_RUN_NUMBER": "7", "GITHUB_REF_NAME": branch, "GITHUB_SHA": "abc%s" % run,
         "GITHUB_REPOSITORY": "o/r", "GITHUB_SERVER_URL": "https://github.com", "GITHUB_EVENT_NAME": "pull_request" if base else "push"}
    if base: e["GITHUB_BASE_REF"] = base
    return e
