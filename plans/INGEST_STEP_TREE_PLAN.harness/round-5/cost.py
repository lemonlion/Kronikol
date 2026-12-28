"""Processor time of `kronikol ingest`, a process per run, the builds in turn: the suites limits/deep.py wrote (ordinary and overlap-1000).
python -B cost.py <folder deep.py wrote> <runs> <labels,comma>      # Linux: it reads the time from the child's own usage"""
import json, os, pathlib, resource, shutil, statistics, subprocess, sys
where, runs, labels = pathlib.Path(sys.argv[1]).resolve(), int(sys.argv[2]), sys.argv[3].split(",")
tools = json.load(open(os.environ["PROBE_TOOLS"], encoding="utf-8"))
def one(label, suite):
    out = where / suite / f"cost-{label}"; shutil.rmtree(out, ignore_errors=True)
    before = resource.getrusage(resource.RUSAGE_CHILDREN)
    ran = subprocess.run(["dotnet", "exec", "--roll-forward", "Major", f"{tools[label]}/Kronikol.Tool.dll", "ingest", str(where / suite / "c.ndjson"), "--tests", str(where / suite / "t.ndjson"), "-o", str(out)],
                         capture_output=True, text=True, env=dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_KEEP_RUNS="off", DOTNET_TieredPGO="0"))
    after = resource.getrusage(resource.RUSAGE_CHILDREN)
    assert ran.returncode == 0, ran.stdout + ran.stderr
    return after.ru_utime + after.ru_stime - before.ru_utime - before.ru_stime
for suite, said in (("ordinary", "300 steps, 1,000 calls"), ("overlap-1000", "1,000 overlapping steps, 1,000 calls")):
    if not (where / suite / "c.ndjson").exists():
        print(suite, "not written"); continue
    for label in labels: one(label, suite)  # a first run each, not counted
    times = {label: [] for label in labels}
    for _ in range(runs):
        for label in labels: times[label].append(one(label, suite))
    print(f"{said:40} " + "   ".join(f"{label}: best {min(t):.2f} s, median {statistics.median(t):.2f} s" for label, t in times.items())
          + f"   median {100 * (statistics.median(times[labels[-1]]) / statistics.median(times[labels[0]]) - 1):+.1f}%")
