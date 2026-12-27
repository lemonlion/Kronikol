"""What walking the build output costs a search, on a tree laid out as a real checkout's.

usage: python walk_cost.py <rg.exe> <blocks-dir> <file-list> <work-dir> <copies> <blocks> [--again]

Takes the real file list of a built checkout and lays its source paths out once and its build output <copies> times, each
project in its own folder, as empty files. For each block it counts the entries ripgrep looks at and turns down, which is
the same on every machine, and measures `rg --files` and a content search: the processor time ripgrep used, which other
load hardly moves, and the time on the clock. Medians of 7, the blocks taken in turn. --again reuses the tree.
"""
import ctypes, pathlib, shutil, statistics, subprocess, sys, time
from concurrent.futures import ThreadPoolExecutor

RG, BLOCKS, LIST, WORK = (pathlib.Path(a).resolve() for a in sys.argv[1:5])
COPIES, NAMES = int(sys.argv[5]), sys.argv[6].split(",")
paths = [p.replace("\\", "/") for p in LIST.read_text(encoding="utf-8", errors="replace").splitlines()]
source = [p for p in paths if not {"bin", "obj", "Reports", "node_modules"} & set(p.split("/"))][:6000]
output = [p for p in paths if "/bin/" in p]

AGAIN = "--again" in sys.argv and WORK.exists()
if not AGAIN:
    shutil.rmtree(WORK, ignore_errors=True)
WORK.mkdir(parents=True, exist_ok=True)
subprocess.run(["git", "init", "-q", str(WORK)], check=True)
(WORK / ".gitignore").write_text("[Bb]in/\n[Dd]ebug/\n[Rr]elease/\n[Oo]bj/\n[Tt]est[Rr]esult*/\nartifacts/\n")
wanted = {f"source/{p}" for p in source} | {f"built-{n}/{p}" for n in range(COPIES) for p in output}
for folder in {str(pathlib.PurePosixPath(p).parent) for p in wanted}:
    (WORK / folder).mkdir(parents=True, exist_ok=True)


def touch(batch):
    made = 0
    for p in batch:
        try:
            open(WORK / p, "wb").close()
            made += 1
        except OSError:
            pass  # a path Windows cannot hold
    return made


ordered = [] if AGAIN else sorted(wanted)
with ThreadPoolExecutor(16) as pool:
    made = sum(pool.map(touch, [ordered[i::64] for i in range(64)]))
projects = {p.split("/bin/")[0] for p in output}
print(f"{len(source)} source files and {len(wanted) - len(source)} files of build output, in {len(projects) * COPIES} bin folders", flush=True)


def rg(*args):
    return subprocess.run([str(RG), "--no-config", *args], cwd=WORK, capture_output=True)


def measured(*args):
    """(milliseconds of processor time, milliseconds on the clock) of one run"""
    start = time.perf_counter()
    run = subprocess.Popen([str(RG), "--no-config", *args], cwd=WORK, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    run.wait()
    clock = (time.perf_counter() - start) * 1000
    made, ended, kernel, user = (ctypes.c_ulonglong() for _ in range(4))
    ctypes.windll.kernel32.GetProcessTimes(ctypes.c_void_p(int(run._handle)), *(ctypes.byref(v) for v in (made, ended, kernel, user)))
    return (kernel.value + user.value) / 10_000, clock


runs = {(n, k): [] for n in NAMES for k in ("list", "search")}
rejected = {}
for name in NAMES:
    shutil.copyfile(BLOCKS / f"{name}.ignore", WORK / ".ignore")
    rejected[name] = rg("--files", "--debug").stderr.count(b"ignoring ")
for _ in range(7):
    for name in NAMES:
        shutil.copyfile(BLOCKS / f"{name}.ignore", WORK / ".ignore")
        for kind, args in (("list", ["--files"]), ("search", ["needle-that-is-nowhere", "."])):
            runs[name, kind].append(measured(*args))
print(f"{'block':<16}{'entries turned down':>20}{'list: processor':>18}{'clock':>8}{'search: processor':>20}{'clock':>8}   (ms, medians)")
for name in NAMES:
    cells = [statistics.median(r[i] for r in runs[name, kind]) for kind in ("list", "search") for i in (0, 1)]
    print(f"{name:<16}{rejected[name]:>20}{cells[0]:>18.0f}{cells[1]:>8.0f}{cells[2]:>20.0f}{cells[3]:>8.0f}")
