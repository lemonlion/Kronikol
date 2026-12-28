"""How often a real run's addresses hold what this plan is about. Lists every call of each report with `kronikol query interactions --json`,
page by page (120 calls to a page, the byte budget lifted), and prints counts alone, as the reports are a consumer's data.
   python -I count-addresses.py <kronikol executable> <report folder>..."""
import concurrent.futures, json, subprocess, sys

tool, reports = sys.argv[1], sys.argv[2:]


def ask(*args):
    return subprocess.run([tool, "query", *args], capture_output=True, encoding="utf-8", check=True).stdout


def addresses(report):
    found, total = [], None
    while total is None or len(found) < total:
        page = json.loads(ask("interactions", report, "--json", "--limit", "120", "--max-bytes", "0", "--offset", str(len(found))))
        total = page["total"]
        if not page["items"]:
            break
        found += [item.get("uri") or "" for item in page["items"]]
    counted = int(ask("interactions", report, "--count").split()[-1])
    assert len(found) == total == counted, (report, len(found), total, counted)
    return found


with concurrent.futures.ThreadPoolExecutor(6) as pool:
    calls = [uri for found in pool.map(addresses, reports) for uri in found]
kinds = {
    "ends in a space": lambda u: u.endswith(" "),
    "holds a space anywhere": lambda u: " " in u,
    "holds a non-ASCII character": lambda u: any(c > "~" for c in u),
    "holds an escape (%XX)": lambda u: "%" in u,
    "is relative": lambda u: "://" not in u,
}
print(f"{len(reports)} reports, {len(calls)} calls, {len(set(calls))} distinct addresses")
for name, test in kinds.items():
    print(f"   {name:<30}{sum(map(test, calls)):6} calls {sum(map(test, set(calls))):6} addresses")
