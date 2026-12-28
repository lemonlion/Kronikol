#!/usr/bin/env python3
"""MERGE_INPUTS_PLAN.md harness: what `kronikol merge` does with the folders a CI job or a checkout really hands it (#154).

    python repro.py --kronikol <command> --repo <repository root> --work <new folder> [--older <command>] [--only c01,c03] [--jobs 6]

Every case builds its own folder under the work directory and runs one merge (two where it says so), so the cases do not
depend on each other and run side by side. Prints, for each: the exit code, how many files the merge read, the scenarios and
calls of the merged data file, and the first lines of stderr. Nothing outside the work directory is written.
"""
import argparse
import concurrent.futures
import gzip
import json
import os
import re
import shutil
import subprocess
import sys
import time

NL = chr(10)


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    if isinstance(data, str):
        data = data.encode("utf-8")
    with open(path, "wb") as f:
        f.write(data)


def load(path):
    with open(path, "rb") as f:
        return json.loads(f.read().decode("utf-8-sig"))


class Case:
    def __init__(self, name, what, build, merges):
        self.name, self.what, self.build, self.merges = name, what, build, merges


class Harness:
    def __init__(self, kronikol, older, repo, work):
        self.kronikol, self.older, self.repo, self.work = kronikol, older, repo, work
        data = os.path.join(repo, "tests", "Kronikol.Tests", "TestData", "Reports")
        self.a = os.path.join(data, "all-passing.mergeable.json")
        self.b = os.path.join(data, "failing-with-steps.mergeable.json")
        for f in (self.a, self.b):
            if not os.path.isfile(f):
                sys.exit("fixture not found: " + f)

    # ---- shards
    def shards(self, root, first="orders", second="payments", name="TestRunReport.json"):
        for folder, source in ((first, self.a), (second, self.b)):
            os.makedirs(os.path.join(root, folder), exist_ok=True)
            shutil.copyfile(source, os.path.join(root, folder, name))

    def edited(self, source, destination, edit):
        d = load(source)
        edit(d)
        write(destination, json.dumps(d, indent=2, ensure_ascii=False))

    # ---- one merge
    def merge(self, cwd, args, tool, timeout=120):
        started = time.time()
        p = subprocess.run([tool, "merge", *args], cwd=cwd, capture_output=True, timeout=timeout)
        out, err = p.stdout.decode("utf-8", "replace"), p.stderr.decode("utf-8", "replace")
        return p.returncode, out, err, time.time() - started

    def describe(self, cwd, output):
        """Scenarios, calls on the component diagram and diagnostics of the merged data file, whichever form it took."""
        base = os.path.splitext(os.path.join(cwd, output))[0]
        if os.path.isfile(base + ".krkl"):
            decoded = base + ".decoded.json"
            subprocess.run([self.kronikol, "decode", base + ".krkl", "--out", decoded, "--overwrite"], capture_output=True, timeout=60)
            if not os.path.isfile(decoded):
                subprocess.run([self.kronikol, "decode", base + ".krkl", "-o", decoded], capture_output=True, timeout=60)
            path = decoded
        else:
            path = base + ".json"
        if not os.path.isfile(path):
            return "no merged data file"
        d = load(path)
        scenarios = [s for f in d.get("features", []) for s in f.get("scenarios", [])]
        failed = sum(1 for s in scenarios if s.get("result") == "Failed")
        calls = sum(r.get("callCount", 0) for r in d.get("componentRelationships") or [])
        kinds = [x.get("kind") for x in d.get("diagnostics") or []]
        return "%d features, %d scenarios (%d failed), %d calls on the component diagram, diagnostics %s, suite %r" % (
            len(d.get("features", [])), len(scenarios), failed, calls, kinds, d.get("suite"))

    def run(self, case):
        root = os.path.join(self.work, case.name)
        os.makedirs(root, exist_ok=True)
        lines = ["== %s: %s" % (case.name, case.what)]
        undo = None
        try:
            undo = case.build(root)
            for args, output, *by in case.merges:
                code, out, err, took = self.merge(root, [*args, "-o", output], self.older if by else self.kronikol)
                merging = re.search(r"Merging (\d+) report file", out)
                lines.append("   $ kronikol merge %s -o %s%s" % (" ".join(args), output, "   (by the older version)" if by else ""))
                lines.append("   exit %s; %s; %s" % (code, "read %s file(s)" % merging.group(1) if merging else "read nothing", self.describe(root, output)))
                shown = [l.strip() for l in err.splitlines() if l.strip() and not l.strip().startswith(("at ", "--- "))]
                for l in shown[:5]:
                    lines.append("   stderr: " + l.replace(root, "<case>")[:330])
        except subprocess.TimeoutExpired:
            lines.append("   TIMED OUT")
        finally:
            if callable(undo):
                undo()
        return NL.join(lines)


def cases(h):
    plain = os.path.join("out", "TestRunReport.html")

    def case(name, what, build, *merges):
        found.append(Case(name, what, build, merges or ((["in"], plain),)))

    found = []
    inside = lambda root, *parts: os.path.join(root, "in", *parts)

    def with_file(*parts, content):
        def build(root):
            h.shards(inside(root))
            write(inside(root, *parts), content)
        return build

    case("c00", "control: two shards", lambda root: h.shards(inside(root)))

    # ---- the issue's own cases
    case("c01", "#154's repro: a JSON attachment", with_file("orders", "attachments", "0001-response.json", content='{"id": 7, "status": "shipped"}'))
    case("c02", "an attachment that is not valid JSON", with_file("orders", "attachments", "0002-truncated-body.json", content='{"id": 7, "stat'))
    case("c03", "Specifications.json of a passing run (hand-written: has a features key)",
         with_file("orders", "Specifications.json", content='{\n  "title": "Service Specifications",\n  "features": [ { "name": "Orders", "scenarios": [] } ]\n}\n'))
    case("c04", "Specifications.json of a failing run (empty)", with_file("orders", "Specifications.json", content=""))

    # ---- names
    def custom(root):
        os.makedirs(inside(root, "orders")); os.makedirs(inside(root, "payments"))
        shutil.copyfile(h.a, inside(root, "orders", "Orders.json"))
        shutil.copyfile(h.b, inside(root, "payments", "TestRunReport.json"))
    case("c05", "a plain shard with a custom report name (HtmlTestRunReportFileName = Orders)", custom)

    # ---- a merge written into the folder it merged
    case("c06", "the same folder merged twice, the first merge written inside it", lambda root: h.shards(inside(root)),
         (["in"], os.path.join("in", "merged", "TestRunReport.html")), (["in"], plain))

    def under_runs(root):
        os.makedirs(inside(root, "orders")); os.makedirs(inside(root, "runs", "payments"))
        shutil.copyfile(h.a, inside(root, "orders", "TestRunReport.json"))
        shutil.copyfile(h.b, inside(root, "runs", "payments", "TestRunReport.json"))
    case("c07", "one of two shards under the user's own folder named runs", under_runs)

    # ---- globs
    case("c08", "the issue's workaround as PowerShell and cmd pass it: a wildcard folder, not expanded", lambda root: h.shards(inside(root)),
         (["in/*/TestRunReport.json"], plain))
    case("c09", "a last-segment glob over a reports folder that holds the HTML", with_file("orders", "TestRunReport.html", content="<!doctype html><title>r</title>\n"),
         (["in/orders/*"], plain))
    case("c10", "a *.json glob over a reports folder that holds Run.json",
         with_file("orders", "Run.json", content='{"runManifestVersion":1,"run":"r","at":"2026-10-19T00:00:00Z","files":["TestRunReport.json"],"attachments":[]}\n'),
         (["in/orders/*.json"], plain))

    def locked(root):
        h.shards(inside(root))
        folder = inside(root, "locked")
        os.makedirs(folder)
        user = os.environ.get("USERNAME", "")
        subprocess.run(["icacls", folder, "/deny", user + ":(RD)"], capture_output=True)
        return lambda: subprocess.run(["icacls", folder, "/remove:d", user], capture_output=True)
    if os.name == "nt":
        case("c11", "a subfolder the user cannot list", locked)

    # ---- counted once
    def drifted(root):
        h.edited(h.a, inside(root, "orders", "TestRunReport.json"), lambda d: d["features"][0]["scenarios"][0].__setitem__("durationSeconds", 0.3179662))
        os.makedirs(inside(root, "payments"))
        shutil.copyfile(h.b, inside(root, "payments", "TestRunReport.json"))
    case("c12", "merged twice, one scenario of 0.3179662 s", drifted, (["in"], os.path.join("in", "merged", "TestRunReport.html")), (["in"], plain))
    case("c13", "merged twice, the first merge sorting between its shards", lambda root: h.shards(inside(root), "linux", "windows"),
         (["in"], os.path.join("in", "merged", "TestRunReport.html")), (["in"], plain))

    def two_suites(root):
        h.edited(h.a, inside(root, "orders", "TestRunReport.json"), lambda d: d.__setitem__("suite", "Orders.ComponentTests"))
        h.edited(h.b, inside(root, "payments", "TestRunReport.json"), lambda d: d.__setitem__("suite", "Payments.ComponentTests"))
    case("c14", "merged twice, shards of two test projects", two_suites, (["in"], os.path.join("in", "merged", "TestRunReport.html")), (["in"], plain))

    # ---- encodings and forms
    def utf16(root):
        h.shards(inside(root))
        with open(h.a, "rb") as f:
            write(inside(root, "orders", "TestRunReport.json"), f.read().decode("utf-8").encode("utf-16"))
    case("c15", "a shard saved as UTF-16 with a byte order mark", utf16)

    def bom(root):
        h.shards(inside(root))
        with open(h.a, "rb") as f:
            write(inside(root, "orders", "TestRunReport.json"), b"\xef\xbb\xbf" + f.read())
    case("c16", "a shard with a UTF-8 byte order mark", bom)

    def gz(root):
        h.shards(inside(root))
        os.remove(inside(root, "orders", "TestRunReport.json"))
        with open(h.a, "rb") as f:
            write(inside(root, "orders", "TestRunReport.krkl"), gzip.compress(f.read()))
    case("c17", "a gzip shard named .krkl (Kronikol4J's form)", gz)

    # ---- what stands beside a reports folder in a checkout or a CI artifact
    BIN = {
        "Orders.Tests.deps.json": '{\n  "runtimeTarget": { "name": ".NETCoreApp,Version=v10.0" },\n  "targets": {}\n}',
        "Orders.Tests.runtimeconfig.json": '{\n  "runtimeOptions": { "tfm": "net10.0" }\n}',
        "xunit.runner.json": '{\n  "parallelizeTestCollections": true\n}',
        "appsettings.json": '{\n  "Logging": { "LogLevel": { "Default": "Information" } }\n}',
    }

    def test_bin(root):
        for name, content in BIN.items():
            write(inside(root, "tests", "Orders.Tests", "bin", "Debug", "net10.0", name), content)
        h.shards(inside(root), os.path.join("tests", "Orders.Tests", "bin", "Debug", "net10.0", "Reports"),
                 os.path.join("tests", "Payments.Tests", "bin", "Debug", "net10.0", "Reports"))
    case("c18", "a checkout: the reports where a run writes them, under bin/ (kronikol merge ./tests)", test_bin)
    case("c19", "an Allure result beside the report", with_file("orders", "allure-results", "0c4d-result.json", content='{"uuid":"0c4d","name":"places an order","status":"passed"}'))
    case("c20", "a JSON-lines log named .json", with_file("orders", "app-log.json", content='{"@t":"2026-12-27T10:00:00Z","@m":"started"}\n{"@t":"2026-12-27T10:00:01Z","@m":"stopped"}\n'))
    case("c21", "an appsettings.json with comments", with_file("orders", "appsettings.json", content='{\n  // the default\n  "Logging": {}\n}\n'))
    case("c22", "a JSON array", with_file("orders", "coverage-summary.json", content='[ { "line": 1 } ]'))
    case("c23", "a Cucumber JSON report (an array with elements)", with_file("orders", "cucumber.json", content='[ { "keyword": "Feature", "name": "Orders", "elements": [] } ]'))

    # ---- damaged shards: these must fail
    def cut(fraction):
        def build(root):
            h.shards(inside(root))
            with open(h.a, "rb") as f:
                data = f.read()
            write(inside(root, "orders", "TestRunReport.json"), data[: int(len(data) * fraction)])
        return build
    case("c24", "a shard cut at half its length (must fail)", cut(0.5))

    def emptied(root):
        h.shards(inside(root))
        write(inside(root, "orders", "TestRunReport.json"), "")
    case("c25", "a TestRunReport.json that is empty (must fail)", emptied)

    def emptied_krkl(root):
        h.shards(inside(root))
        os.remove(inside(root, "orders", "TestRunReport.json"))
        write(inside(root, "orders", "TestRunReport.krkl"), "")
    case("c26", "a TestRunReport.krkl that is empty (must fail)", emptied_krkl)

    # ---- both forms in one folder; a name that differs only in case or extension
    def both(root):
        h.shards(inside(root))
        shutil.copyfile(h.b, inside(root, "orders", "TestRunReport2.json"))
    case("c27", "a salvaged TestRunReport2.json beside the TestRunReport.json it could not replace", both)

    # ---- a stray JSON alone: what the merge says when nothing is a report
    case("c28", "a folder with no report at all, only a stray JSON", lambda root: write(inside(root, "appsettings.json"), "{}"))
    case("c29", "a folder with no JSON at all", lambda root: write(inside(root, "readme.txt"), "x"))

    # ---- not mergeable
    def unmergeable(root):
        h.shards(inside(root))
        shutil.copyfile(os.path.join(h.repo, "tests", "Kronikol.Tests", "TestData", "Reports", "TestRunReport.pin.json"), inside(root, "orders", "TestRunReport.json"))
    case("c30", "a report written without GenerateMergeableData", unmergeable)

    # ---- a shard with a name of its own that was lost on the way, and a shard's shape from another writer
    def lost(content, name="Payments.json"):
        def build(root):
            h.shards(inside(root))
            os.remove(inside(root, "payments", "TestRunReport.json"))
            write(inside(root, "payments", name), content)
        return build
    case("c31", "a plain shard with a name of its own that arrived empty", lost(""))
    case("c32", "a plain shard with a name of its own that is an error page", lost("<!doctype html><title>404</title>"))
    case("c33", "a plain shard with a name of its own, cut after its first keys (must fail)", lost('{ "formatVersion": 1, "kronikolVersion": "5.35.2", "mergeableFormatVersion": 1, "suite": "Pay'))
    case("c34", "a Kronikol4J merge fragment beside the shards", with_file("java", "fragment-48708.json",
         content='{"title":"Java","features":[{"displayName":"Orders","scenarios":[{"testId":"t1","name":"Pays","status":"FAILED","durationMs":12}]}],"diagramByTestId":{},"componentRelationships":[]}'))
    if h.older:
        case("c35", "the same folder merged twice, the first time by an older version", lambda root: h.shards(inside(root)),
             (["in"], os.path.join("in", "merged", "TestRunReport.html"), "older"), (["in"], plain))

    # ---- what the review of the finished code asked about: a shard that is not there, or not where a merge looks
    case("c36", "a run's folder without the report its Run.json lists, as an upload that names TestRunReport.json leaves it",
         with_file("web", "Run.json", content='{ "runManifestVersion": 1, "run": "r", "at": "2026-12-28T10:00:00Z", "files": ["TestRunReport.html", "TestRunReport.krkl"] }'))
    case("c37", "an input that is not there, and one that holds no report", with_file("docs", "readme.txt", content="x"),
         ([os.path.join("in", "orders"), os.path.join("in", "mobile"), os.path.join("in", "docs")], plain))

    def parts(root):
        os.makedirs(inside(root))
        shutil.copyfile(h.a, inside(root, "part-1"))
        write(inside(root, "part-2"), "")
        write(inside(root, "part-3"), "<html>404</html>")
    case("c38", "a pattern over shards whose names have no ending, two of them lost", parts, ([os.path.join("in", "part-*")], plain))

    def mixed(root):
        h.shards(inside(root))
        shutil.move(inside(root, "orders", "TestRunReport.json"), inside(root, "orders.json"))
        os.rmdir(inside(root, "orders"))
    case("c39", "a pattern that matches one shard and the folder of another", mixed, ([os.path.join("in", "*")], plain))

    def numbered(root):
        os.makedirs(inside(root))
        shutil.copyfile(h.a, inside(root, "run1.json"))
        write(inside(root, "run2.json"), "")
    case("c40", "shards called run1.json and run2.json, the second empty", numbered)
    case("c41", "a tsconfig.json that begins with a comment, as Angular writes it", with_file("orders", "tsconfig.json", content='/* To learn more about this file see: https://angular.io/config/tsconfig. */\n{ "compileOnSave": false }'))
    return found


def main():
    sys.stdout.reconfigure(encoding="utf-8")  # Whatever code page the shell has.
    p = argparse.ArgumentParser()
    p.add_argument("--kronikol", required=True)
    p.add_argument("--older", default="", help="an older kronikol, for the case that merges with two versions")
    p.add_argument("--repo", required=True)
    p.add_argument("--work", required=True)
    p.add_argument("--only", default="")
    p.add_argument("--jobs", type=int, default=6)
    a = p.parse_args()
    os.makedirs(a.work, exist_ok=True)
    h = Harness(os.path.abspath(a.kronikol) if os.path.exists(a.kronikol) else a.kronikol, os.path.abspath(a.older) if a.older else "", a.repo, os.path.abspath(a.work))
    version = subprocess.run([h.kronikol, "--version"], capture_output=True).stdout.decode().strip().splitlines()
    print("kronikol: " + (version[0] if version else "?"))
    chosen = [c for c in cases(h) if not a.only or c.name in a.only.split(",")]
    started = time.time()
    with concurrent.futures.ThreadPoolExecutor(a.jobs) as pool:
        for text in pool.map(h.run, chosen):
            print(text, flush=True)
    print("-- %d cases in %.0f s" % (len(chosen), time.time() - started))


if __name__ == "__main__":
    main()
