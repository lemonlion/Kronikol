"""What a record's push sends, for each way of holding a ledger's size.

usage: git_cost.py LEDGER STRATEGY LIMIT_MB RECORDS WORKDIR [PROBE.dll]
STRATEGY: append        every run appended, nothing dropped
          trim          the oldest runs dropped at every record, down to the limit
          trim-80       the file let grow to the limit, then cut to 80% of it at once
          limit         the probe's prototype of the plan's limit, run at every record (for a ledger in the smaller form)

The ledger's runs but the last RECORDS, the oldest left out until they fit the limit, make the first commit. Then each record
appends the next run with the lines it brought and commits, and the pack its push would send is built as git push builds it:
thin, against the commit before. The packs are what the branch grows by.
"""
import json
import os
import shutil
import stat
import subprocess
import sys
import time

ledger, strategy, limit_mb, count, work = sys.argv[1], sys.argv[2], float(sys.argv[3]), int(sys.argv[4]), sys.argv[5]
LIMIT = int(limit_mb * 1048576)
env = {**os.environ, "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1"}


def git(*args, give=None):
    r = subprocess.run(["git", "-c", "core.autocrlf=false", "-c", "gc.auto=0", "-c", "user.name=t", "-c", "user.email=t@example.com", *args], cwd=work, env=env, input=give, capture_output=True)
    if r.returncode:
        raise SystemExit(f"git {' '.join(args)}: {r.stderr.decode()}")
    return r.stdout


# A record is a run line and what it brought with it.
header, records, pending = b"", [], []
for line in open(ledger, "rb").read().split(b"\n"):
    if not line:
        continue
    if b'"t":"header"' in line[:14]:
        header = line
        continue
    pending.append(line)
    if b'"t":"run"' in line[:12]:
        records.append(pending)
        pending = []
# The rosters and shapes by hash, and what each record's run line names, read once.
interned = {json.loads(l)["hash"]: l for r in records for l in r[:-1] if b'"hash"' in l[:40]}
named = {id(r): [h for h in (json.loads(r[-1])["roster"], json.loads(r[-1]).get("shapes")) if h in interned] for r in records}


def chosen(kept):
    """The lines of the records kept, with the rosters and shapes they name, as a prune leaves them: each once, in place."""
    out, seen = [header], set()
    for r in kept:
        for h in named[id(r)]:
            if h not in seen:
                seen.add(h)
                out.append(interned[h])
        out += [l for l in r[:-1] if b'"hash"' not in l[:40]]
        out.append(r[-1])
    return out


def size_of(kept):
    return sum(len(l) + 1 for l in chosen(kept))


def trimmed(kept, limit):
    start = 0
    while start < len(kept) - 1 and size_of(kept[start:]) > limit:
        start += 1
    return kept[start:]


def write(kept):
    with open(os.path.join(work, "history.jsonl"), "wb") as f:
        f.write(b"\n".join(chosen(kept)) + b"\n")


def limited():
    """The file as it is, held to the limit by the prototype."""
    path = os.path.join(work, "history.jsonl")
    r = subprocess.run(["dotnet", sys.argv[6], "bound", path, path, str(limit_mb), "50", "main"], capture_output=True, text=True)
    if r.returncode:
        raise SystemExit(r.stdout + r.stderr)


def drop(path):
    def writable(func, p, _):
        os.chmod(p, stat.S_IWRITE)
        func(p)
    if os.path.exists(path):
        shutil.rmtree(path, onexc=writable)


drop(work)
os.makedirs(work)
git("init", "-q", "-b", "h")
if sys.argv[-1].endswith(".dll"):
    # Lines of a ledger in the smaller form are not found by hash: both strategies start from what the prototype leaves.
    with open(os.path.join(work, "history.jsonl"), "wb") as f:
        f.write(b"\n".join([header] + [l for r in records[:-count] for l in r]) + b"\n")
    limited()
    start = os.path.getsize(os.path.join(work, "history.jsonl"))
else:
    kept = trimmed(records[:-count], LIMIT)
    start = size_of(kept)
    write(kept)
git("add", "-A")
git("commit", "-qm", "the branch as it was")
sent, added, trims = [], [], 0
for record in records[-count:]:
    added.append(sum(len(l) + 1 for l in record))
    if sys.argv[-1].endswith(".dll"):
        with open(os.path.join(work, "history.jsonl"), "ab") as f:
            f.write(b"\n".join(record) + b"\n")
        if strategy == "limit":
            size = os.path.getsize(os.path.join(work, "history.jsonl"))
            limited()
            trims += os.path.getsize(os.path.join(work, "history.jsonl")) != size
        t = time.monotonic()
        git("add", "-A")
        git("commit", "-qm", "a record")
        pack = git("pack-objects", "--revs", "--thin", "--delta-base-offset", "--stdout", "-q", give=b"HEAD\n^HEAD~1\n")
        sent.append((len(pack), time.monotonic() - t))
        continue
    kept = kept + [record]
    if strategy == "trim" or strategy == "trim-80" and size_of(kept) > LIMIT:
        now = trimmed(kept, LIMIT if strategy == "trim" else int(LIMIT * 0.8))
        trims += len(now) != len(kept)
        kept = now
    write(kept)
    t = time.monotonic()
    git("add", "-A")
    git("commit", "-qm", "a record")
    pack = git("pack-objects", "--revs", "--thin", "--delta-base-offset", "--stdout", "-q", give=b"HEAD\n^HEAD~1\n")
    sent.append((len(pack), time.monotonic() - t))
end = os.path.getsize(os.path.join(work, "history.jsonl"))
print(f"{strategy:8} {start:,} bytes, then {end:,} after {count} records ({trims} trimmed; a record adds {sum(added) // count:,}): "
      f"a push sends {', '.join(f'{n:,}' for n, _ in sent)} bytes; {sum(s for _, s in sent) / count:.1f} s to commit and pack")
drop(work)
