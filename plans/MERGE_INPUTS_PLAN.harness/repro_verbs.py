#!/usr/bin/env python3
"""MERGE_INPUTS_PLAN.md harness: the same question put to the other verbs that sweep a folder (#154).

    python repro_verbs.py --kronikol <command> --repo <repository root> --runs <folder runs.cs wrote> --work <new folder>
"""
import argparse
import concurrent.futures
import os
import shutil
import subprocess
import sys
import time

NL = chr(10)


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data.encode("utf-8") if isinstance(data, str) else data)


def main():
    sys.stdout.reconfigure(encoding="utf-8")  # Whatever code page the shell has.
    p = argparse.ArgumentParser()
    for name in ("kronikol", "repo", "runs", "work"):
        p.add_argument("--" + name, required=True)
    p.add_argument("--only", default="")
    a = p.parse_args()
    a.work = os.path.abspath(a.work)
    fixtures = os.path.join(a.repo, "tests", "Kronikol.Tests", "TestData", "Reports")
    shard = os.path.join(fixtures, "all-passing.mergeable.json")
    os.makedirs(a.work, exist_ok=True)

    def run(root, *args, timeout=60):
        started = time.time()
        try:
            r = subprocess.run([a.kronikol, *args], cwd=root, capture_output=True, timeout=timeout)
        except subprocess.TimeoutExpired:
            return ["   $ kronikol " + " ".join(args), "   DID NOT END in %d s" % timeout]
        text = (r.stdout + r.stderr).decode("utf-8", "replace")
        shown = [l.rstrip().replace(root, "<case>")[:260] for l in text.splitlines() if l.strip() and not l.strip().startswith(("at ", "--- "))]
        return ["   $ kronikol " + " ".join(args), "   exit %s in %.1f s" % (r.returncode, time.time() - started)] + ["   | " + l for l in shown[:7]]

    def fresh(name):
        root = os.path.join(a.work, name)
        shutil.rmtree(root, ignore_errors=True)
        os.makedirs(root)
        return root

    def deny(folder):
        os.makedirs(folder)
        user = os.environ.get("USERNAME", "")
        subprocess.run(["icacls", folder, "/deny", user + ":(RD)"], capture_output=True)
        return lambda: subprocess.run(["icacls", folder, "/remove:d", user], capture_output=True)

    def v1():
        """history import --from-ctrf over a run folder whose Specifications.json is empty (a failing run's)"""
        root = fresh("v1")
        shutil.copytree(os.path.join(a.runs, "r07-everything"), os.path.join(root, "in"))
        return run(root, "history", "import", "in", "--from-ctrf", "--history", "ledger.jsonl")

    def v2():
        """the same without the Specifications.json: the control"""
        root = fresh("v2")
        shutil.copytree(os.path.join(a.runs, "r07-everything"), os.path.join(root, "in"))
        os.remove(os.path.join(root, "in", "Specifications.json"))
        return run(root, "history", "import", "in", "--from-ctrf", "--history", "ledger.jsonl")

    def v3():
        """query diff --baseline, the baseline a whole run folder with custom names and SpecificationsDataFormat = Json"""
        root = fresh("v3")
        shutil.copytree(os.path.join(a.runs, "r06-custom-names-plain"), os.path.join(root, "in"))
        shutil.copytree(os.path.join(a.runs, "r06-custom-names-plain"), os.path.join(root, "in", "baseline"))
        return run(root, "query", "diff", os.path.join("in", "Orders.json"), "--baseline")

    def v4():
        """the same, the baseline's Specifications file left out: the control"""
        root = fresh("v4")
        shutil.copytree(os.path.join(a.runs, "r06-custom-names-plain"), os.path.join(root, "in"))
        shutil.copytree(os.path.join(a.runs, "r06-custom-names-plain"), os.path.join(root, "in", "baseline"))
        os.remove(os.path.join(root, "in", "baseline", "OrdersSpecs.json"))
        return run(root, "query", "diff", os.path.join("in", "Orders.json"), "--baseline")

    def locked(name, *args):
        root = fresh(name)
        for folder in ("orders", "payments"):
            os.makedirs(os.path.join(root, "in", folder))
            shutil.copyfile(shard, os.path.join(root, "in", folder, "TestRunReport.json"))
        undo = deny(os.path.join(root, "in", "locked"))
        try:
            return run(root, *args)
        finally:
            undo()

    def v5():
        """query over a parent folder with a subfolder that cannot be listed"""
        return locked("v5", "query", "summary", "in")

    def v6():
        """history record over the same"""
        return locked("v6", "history", "record", "in", "--history", "ledger.jsonl")

    def v7():
        """ingest over the same"""
        return locked("v7", "ingest", "in", "-o", "out")

    def v8():
        """ingest run three times in one folder: it sweeps *.jsonl, and writes Failures.jsonl under ./Reports"""
        root = fresh("v8")
        data = os.path.join(a.repo, "tests", "Kronikol.Tests", "TestData", "Cucumber")
        shutil.copyfile(os.path.join(data, "issue-105-messages.ndjson"), os.path.join(root, "messages.ndjson"))
        shutil.copyfile(os.path.join(data, "issue-105-tests.ndjson"), os.path.join(root, "tests.ndjson"))
        lines = []
        for _ in range(3):
            lines += run(root, "ingest", ".", "--tests", "tests.ndjson", "--cucumber-messages", "messages.ndjson", "--allow-empty")
        failures = os.path.join(root, "Reports", "Failures.jsonl")
        lines.append("   Reports/Failures.jsonl holds %d line(s)" % (len(open(failures, "rb").read().splitlines()) if os.path.isfile(failures) else -1))
        lines += run(root, "query", "summary", "Reports")
        return lines

    def v9():
        """merge over a folder with a directory link that points back up (pnpm's node_modules holds such links)"""
        root = fresh("v9")
        for folder in ("orders", "payments"):
            os.makedirs(os.path.join(root, "in", folder))
            shutil.copyfile(shard, os.path.join(root, "in", folder, "TestRunReport.json"))
        link = os.path.join(root, "in", "orders", "loop")
        subprocess.run(["cmd", "/c", "mklink", "/J", link, os.path.join(root, "in")], capture_output=True)
        try:
            return run(root, "merge", "in", "-o", os.path.join("out", "TestRunReport.html"), timeout=170)
        finally:
            if os.path.lexists(link):
                os.rmdir(link)

    ctrf = '{"reportFormat":"CTRF","results":{"tool":{"name":"jest"},"summary":{"start":1798365600000,"stop":1798365601000},"tests":[{"name":"pays","status":"passed","duration":12}]}}'
    allure = '{"uuid":"a","historyId":"h1","name":"pays","status":"passed","start":1798365600000,"stop":1798365601000}'

    def put(root, **files):
        for name, content in files.items():
            path = os.path.join(root, "in", *name.replace("__", "/").replace("_json", ".json").replace("_result", "-result").split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as f:
                f.write(content.encode())

    def v10():
        """history import --from-ctrf over a folder with a Semgrep result, whose results is a list, before the document"""
        root = fresh("v10")
        put(root, a__semgrep_json='{"errors":[],"paths":{},"results":[]}', b__ctrf_json=ctrf)
        return run(root, "history", "import", "in", "--from-ctrf", "--history", "ledger.jsonl")

    def v11():
        """the same with a document that was cut before the whole one"""
        root = fresh("v11")
        put(root, a__ctrf_json=ctrf[:90], b__ctrf_json=ctrf)
        return run(root, "history", "import", "in", "--from-ctrf", "--history", "ledger.jsonl")

    def v12():
        """history import --from-allure over a folder that holds another tool's *-result.json, a list"""
        root = fresh("v12")
        put(root, a_result_json=allure, b_result_json="[]")
        return run(root, "history", "import", "in", "--from-allure", "--history", "ledger.jsonl")

    def v13():
        """the same, an object: what is recorded"""
        root = fresh("v13")
        put(root, a_result_json=allure, b_result_json='{"errors":[],"results":[]}')
        return run(root, "history", "import", "in", "--from-allure", "--history", "ledger.jsonl")

    def v14():
        """query diff --baseline with two reports in baseline/"""
        root = fresh("v14")
        shutil.copytree(os.path.join(a.runs, "r06-custom-names-plain"), os.path.join(root, "in"))
        os.makedirs(os.path.join(root, "in", "baseline"))
        for name in ("Orders.json", "Payments.json"):
            shutil.copyfile(os.path.join(root, "in", "Orders.json"), os.path.join(root, "in", "baseline", name))
        return run(root, "query", "diff", os.path.join("in", "Orders.json"), "--baseline")

    def v15():
        """the same with one report there and a file that arrived empty"""
        root = fresh("v15")
        shutil.copytree(os.path.join(a.runs, "r06-custom-names-plain"), os.path.join(root, "in"))
        os.makedirs(os.path.join(root, "in", "baseline"))
        shutil.copyfile(os.path.join(root, "in", "Orders.json"), os.path.join(root, "in", "baseline", "Payments.json"))
        open(os.path.join(root, "in", "baseline", "Orders.json"), "wb").close()
        return run(root, "query", "diff", os.path.join("in", "Orders.json"), "--baseline")

    def v16():
        """ingest over two captures, one of them called history.jsonl"""
        root = fresh("v16")
        call = '{"type":"Request","method":"GET","uri":"http://localhost/orders","serviceName":"Orders","callerName":"Test","testId":"t%d","testName":"Places an order","timestamp":"2026-12-28T10:00:00Z"}\n'
        os.makedirs(os.path.join(root, "in"))
        for i, name in enumerate(("orders.jsonl", "history.jsonl")):
            with open(os.path.join(root, "in", name), "wb") as f:
                f.write((call % i).encode())
        return run(root, "ingest", "in", "-o", "out")

    chosen = [v1, v2, v3, v4, v5, v6, v7, v8] + ([v9] if os.name == "nt" else []) + [v10, v11, v12, v13, v14, v15, v16]
    chosen = [f for f in chosen if not a.only or f.__name__ in a.only.split(",")]
    with concurrent.futures.ThreadPoolExecutor(5) as pool:
        for f, lines in zip(chosen, pool.map(lambda f: f(), chosen)):
            print("== %s: %s" % (f.__name__, f.__doc__))
            print(NL.join(lines), flush=True)


if __name__ == "__main__":
    main()
