"""Every verb that reaches a body, on the reports make_fixtures.py writes. Each command is its own process, run in parallel.

Usage: python run_verbs.py <Kronikol.Tool.dll> <fixtures dir> <out file>
"""
import os
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

dll, fx, out = sys.argv[1:4]
RUN, OLD, NEW = "run.json", "old.json", "new.json"

CASES = [
    # (what a right answer says, the command after `kronikol query`)
    ("differ: 38 against 91 characters", ["diff", RUN, "s0/i0", "s1/i1"]),
    ("differ: APPROVED against DECLINED, one length", ["diff", RUN, "s0/i3", "s1/i3"]),
    ("a count above 0", ["diff", RUN, "s0/i3", "s1/i3", "--count"]),
    ("byteIdentical absent, two items", ["diff", RUN, "s0/i3", "s1/i3", "--json"]),
    ("across two runs: APPROVED became DECLINED", ["diff", OLD, NEW, "--body", "s0/i1"]),
    ("s1/i3's own body: DECLINED", ["body", RUN, "s1/i3"]),
    ("s1/i1's own body: the payment", ["body", RUN, "s1/i1", "--path", "$.paymentId"]),
    ("s1/i3's own body: DECLINED", ["http", RUN, "s1/i3", "--body"]),
    ("two bodies share this address", ["body", RUN, "b:e57c72a2"]),
    ("two bodies share this address", ["http", RUN, "b:e57c72a2", "--body"]),
    ("s1/i3 holds DECLINED (s1/i1 does too)", ["grep", RUN, "DECLINED"]),
    ("insufficient funds is in s1/i1", ["grep", RUN, "insufficient funds"]),
    ("12.5 is in s1/i1", ["grep", RUN, "12.5", "--number"]),
    ("1 APPROVED, 1 DECLINED", ["values", RUN, "--path", "$.status", "--service", "bank"]),
    ("s1/i2 alone", ["interactions", RUN, "--where", "$.status = DECLINED", "--service", "bank"]),
    ("s0/i2 alone", ["interactions", RUN, "--where", "$.status = APPROVED", "--service", "bank"]),
    ("a SELECT and a DELETE", ["interactions", RUN, "--service", "db", "--group-by", "route"]),
    ("2 distinct bodies", ["interactions", RUN, "--service", "bank", "--group-by", "service"]),
    ("0 shared but the two []", ["compare", RUN, "s0", "s1"]),
    ("9 distinct bodies", ["summary", RUN]),
    ("9 distinct", ["sizes", RUN]),
    ("compressed: they differ", ["diff", "wrapped.json", "s0/i1", "s1/i1"]),
    ("compressed: s1/i1's own kind, refund", ["body", "wrapped.json", "s1/i1", "--path", "$.kind"]),
    ("the longer address names one body, here and in a run where eight digits were enough", ["body", RUN, "b:e57c72a28d90d178"]),
    ("the longer address names one body, here and in a run where eight digits were enough", ["body", NEW, "b:e57c72a28d90d178"]),
    ("no such body", ["body", RUN, "b:e57c72a2ffffffff"]),
    ("two bodies share this address", ["diff", RUN, "b:e57c72a2", "b:29ae2b2d"]),
    ("two bodies share this address", ["body", RUN, "b:e57c72a2", "--json"]),
    ("compressed: two bodies share this address", ["body", "wrapped.json", "b:079b36da"]),
    ("compressed: 2 distinct", ["sizes", "wrapped.json"]),
    ("one body three ways: 1 distinct", ["sizes", "one-body-three-ways.json"]),
    ("the status responses differ, and are named as the first difference", ["compare", "one-difference.json", "s0", "s1"]),
    ("two rows: two different requests", ["interactions", "twice.json", "--group"]),
    ("the SELECT's rows: first against second", ["diff", "statements-old.json", "statements-new.json", "--body", "s0/i1"]),
    ("the two sides' bodyHash differ", ["diff", OLD, NEW, "--body", "s0/i1", "--json"]),
    ("both bodies hold it: two hits", ["grep", RUN, '"id"']),
    ("the damaged payload fails alone: the order reads", ["body", "damaged.json", "s0/i1", "--path", "$.kind"]),
    ("the damaged payload is no other call's body", ["body", "damaged.json", "s1/i1", "--path", "$.kind"]),
    ("one body three ways: identical", ["diff", "one-body-three-ways.json", "s0/i1", "s1/i1"]),
    ("one body three ways: at 3 addresses, in file order", ["body", "one-body-three-ways.json", "s2/i1", "--keys"]),
    ("one text, eight digits in one run and sixteen in the other: identical, under one address", ["diff", OLD, "both-approved.json", "--body", "s0/i1"]),
    ("the same: byteIdentical, and one bodyHash on both sides", ["diff", OLD, "both-approved.json", "--body", "s0/i1", "--json"]),
    ("two texts, one address the start of the other: they differ, at sixteen digits each", ["diff", OLD, "both-declined.json", "--body", "s0/i1"]),
    ("s0/i3's body is in the report once", ["http", RUN, "s0/i3"]),
    ("two rows, two addresses", ["interactions", RUN, "--service", "bank"]),
    ("the DELETE is named by its own address", ["flow", RUN, "s1"]),
    ("odd wrappers: one body at 4 addresses", ["body", "odd-wrappers.json", "s1/i1", "--path", "$.kind"]),
    ("odd wrappers: 1 distinct", ["sizes", "odd-wrappers.json"]),
    ("two damaged payloads: four bodies, and nothing throws", ["summary", "two-damaged.json"]),
    ("the damaged payload keeps the digits its wrapper gives: two bodies share them", ["body", "two-damaged.json", "b:079b36da"]),
    ("the damaged payload is found by the address it is printed under", ["body", "two-damaged.json", "b:079b36da5e6b4b0d3255bfef95601890afd80709"]),
]


def run(case):
    expected, args = case
    env = {**os.environ, "KRONIKOL_HISTORY": "off", "DOTNET_CLI_UI_LANGUAGE": "en"}
    done = subprocess.run(["dotnet", dll, "query", *args], cwd=fx, env=env, capture_output=True, text=True, encoding="utf-8")
    return expected, args, done.returncode, done.stdout.rstrip(), done.stderr.rstrip()


with ThreadPoolExecutor(6) as pool:
    results = list(pool.map(run, CASES))

# A process that never started answers nothing; without this the probe once wrote 25 loader errors as if they were results.
broken = [args for _, args, code, _, err in results if code not in (0, 1, 2) or "hostpolicy" in err]
if broken:
    raise SystemExit(f"{len(broken)} commands did not start, nothing written: {results[0][4][:300]}")

with open(out, "w", encoding="utf-8", newline="\n") as handle:
    for expected, args, code, stdout, stderr in results:
        handle.write(f"### {' '.join(args)}\n# a right answer: {expected}\n{stdout}\n" + (f"[stderr] {stderr}\n" if stderr else "") + f"[exit {code}]\n\n")
print(f"{len(results)} commands -> {out}")
