"""On reports whose bodies share no address, two builds must answer alike, byte for byte. The one intended difference, the
way to the whole body that the footer of `--keys` names (finding B1), is read as the old wording.

Usage: python identity.py <base dll> <new dll> <report>...
"""
import os
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

base, new, reports = sys.argv[1], sys.argv[2], sys.argv[3:]
env = {**os.environ, "KRONIKOL_HISTORY": "off"}


def ask(dll, report, *args):
    done = subprocess.run(["dotnet", dll, "query", args[0], report, *args[1:]], env=env, capture_output=True, text=True, encoding="utf-8")
    return done.returncode, re.sub("· (without --keys|--out F) for all ", "· --body for all ", done.stdout), done.stderr


def one(report):
    listing = ask(base, report, "interactions", "--limit", "400", "--max-bytes", "0")[1]
    addresses = sorted(set(re.findall(r"b:[0-9a-f]+", listing)))
    calls = re.findall(r"^(s\d+/i\d+)", listing, re.M)
    asked = [("summary",), ("sizes",), ("sizes", "--json"), ("interactions", "--json", "--limit", "400", "--max-bytes", "0"), ("interactions", "--group", "--max-bytes", "0"),
             ("interactions", "--group-by", "service,route"), ("values", "--path", "$..id"), ("values", "--path", "$.status"), ("grep", "a", "--max-bytes", "0"),
             ("grep", "1", "--number", "--max-bytes", "0"), ("compare", "s0", "s1"), ("flow", "s0")]
    for address in addresses[:6]:
        asked += [("body", address), ("http", address)]
    if len(addresses) > 1:
        asked += [("diff", addresses[0], addresses[1]), ("diff", addresses[0], addresses[0])]
    if len(calls) > 1:
        asked += [("diff", calls[0], calls[1]), ("body", calls[0], "--keys")]
    differ = [a for a in asked if ask(base, report, *a) != ask(new, report, *a)]
    return report, len(addresses), len(asked), differ


with ThreadPoolExecutor(int(os.environ.get("WORKERS", "6"))) as pool:
    for report, addresses, asked, differ in pool.map(one, reports):
        name = "/".join(report.replace("\\", "/").split("/")[-3:])
        print(f"{name}: {addresses} addresses, {asked} commands, {len(differ)} answers differ {differ or ''}")
