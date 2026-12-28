"""The rule that tells a retry from a second writer of one attempt, read on every tests file of the repository: real Playwright and Jest
runs that other plans' harnesses keep, and the test data. usage, from the repository's root: python real_files.py"""
import json, re, subprocess
from collections import Counter
from datetime import datetime


def when(text):
    whole, fraction, zone = re.match(r"(.*?)(\.\d+)?(Z|[+-]\d\d:\d\d)?$", text).groups()
    return datetime.fromisoformat(whole + (zone or "Z").replace("Z", "+00:00")).timestamp() + float(fraction or 0)


def windows(records, by_file_too):
    found = []
    for at, place, event, attempt in sorted(records, key=lambda r: (r[0], r[1])):
        if event == "start" and (not found or (found[-1]["end"] is not None and (not by_file_too or place > found[-1]["ended"]))):
            found.append({"start": at, "end": None, "ended": None, "attempt": attempt})
        if found and event == "end":
            found[-1].update(end=at, ended=place)
    return found


seen = Counter()
files = [f for f in subprocess.run(["git", "ls-files", "*.ndjson"], capture_output=True, text=True, check=True).stdout.splitlines()
         if re.search(r"tests?[^/]*\.ndjson$", f, re.I)]
for path in files:
    tests = {}
    for place, line in enumerate(open(path, encoding="utf-8")):
        try:
            record = json.loads(line)
            if record["testId"].strip() and record.get("timestamp"):
                tests.setdefault(record["testId"], []).append((when(record["timestamp"]), place, (record.get("event") or "").lower(), record.get("attempt")))
        except (ValueError, KeyError, TypeError, AttributeError):
            continue
    seen["tests files with timed records"] += bool(tests)
    for test, records in tests.items():
        starts = sum(r[2] == "start" for r in records)
        if not starts:
            continue
        seen["tests"] += 1
        now, by_time = windows(records, True), windows(records, False)
        if starts > 1 and len(now) == 1:
            seen["tests with several start records and one window: two writers of one attempt"] += 1
        if len(by_time) > len(now):
            seen["  of which times alone would have read a retry"] += 1
            print(f"{path}: {test}: {[round(w['start'] - by_time[0]['start'], 3) for w in by_time]} s")
        if len(now) > 1:
            seen["retried tests, a window for each attempt"] += 1
            seen["  whose starts are numbered 1, 2, ..."] += [w["attempt"] for w in now] == list(range(1, len(now) + 1))
for what, count in seen.items():
    print(f"{count:5}  {what}")
