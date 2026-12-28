"""Every measured gate of plan section 8.4 on a fresh checkout: the released 5.35.2 against the checkout's own build.

    python -B gates.py <out folder> [sim] [asserts] [model] [kinds] [edges] [stuck] [inputs] [limits] [cost]      # all of them when none is named

Builds the tool (Release) and round-4/tool once, installs 5.35.2 beside them, and writes one text file per gate into the out folder."""
import concurrent.futures, json, os, pathlib, shutil, subprocess, sys

HERE = pathlib.Path(__file__).resolve().parent
HARNESS, REPO = HERE.parent, HERE.parent.parent.parent
R4 = HARNESS / "round-4"
OUT = pathlib.Path(sys.argv[1]).resolve(); OUT.mkdir(parents=True, exist_ok=True)
gates = sys.argv[2:] or ["sim", "asserts", "model", "kinds", "edges", "stuck", "inputs", "limits", "cost"]
SEEDS = (7, 11, 23, 101, 777)
sys.stdout.reconfigure(encoding="utf-8")


def sh(*command, cwd=None, to=None, env=None):
    ran = subprocess.run([str(c) for c in command], cwd=cwd or OUT, capture_output=True, text=True, encoding="utf-8", errors="replace", env=dict(os.environ, **(env or {})))
    text = ran.stdout + ran.stderr
    if to:
        (OUT / to).write_text("\n".join(l for l in text.splitlines() if not l.startswith("{'")) + "\n", encoding="utf-8", newline="\n")
    if ran.returncode:
        print("FAILED", *command, "\n" + text[-3000:], flush=True)
    return text


sh("dotnet", "build", REPO / "src/Kronikol.Tool/Kronikol.Tool.csproj", "-c", "Release", "-v", "q", "-nologo")
sh("dotnet", "build", R4 / "tool/inproc.csproj", "-c", "Release", "-o", OUT / "inproc", "-v", "q", "-nologo")
if not (OUT / "released").exists():
    sh("dotnet", "tool", "install", "Kronikol.Tool", "--version", "5.35.2", "--tool-path", OUT / "released")
released = next((OUT / "released/.store").rglob("Kronikol.Tool.dll")).parent
final = REPO / "src/Kronikol.Tool/bin/Release/net10.0"
(OUT / "tools.json").write_text(json.dumps({"5.35.2": str(released), "final": str(final)}), encoding="utf-8")
os.environ["PROBE_TOOLS"] = str(OUT / "tools.json")
os.environ["PROBE_INPROC"] = str(OUT / "inproc" / ("inproc.exe" if os.name == "nt" else "inproc"))
os.environ["KRONIKOL_HISTORY"] = os.environ["KRONIKOL_KEEP_RUNS"] = "off"
py = [sys.executable, "-B"]

if "sim" in gates:
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        list(pool.map(lambda seed: sh(*py, R4 / "sim/sim.py", OUT / f"sim-{seed}", 40, seed, "5.35.2,final", to=f"sim-{seed}.txt"), SEEDS))
    print(sh(*py, R4 / "sim/worse.py", "final", *(OUT / f"sim-{seed}" for seed in SEEDS), to="worse.txt"))
if "asserts" in gates:
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        list(pool.map(lambda seed: sh(*py, R4 / "sim/sim.py", OUT / f"sim-asserts-{seed}", 40, seed, "5.35.2,final", "asserts", to=f"asserts-{seed}.txt"), SEEDS))
if "model" in gates:
    print(sh(*py, R4 / "sim/model_vs_build.py", "final", *(d for set_ in ("sim", "sim-asserts") for seed in SEEDS for d in sorted((OUT / f"{set_}-{seed}").iterdir()) if d.is_dir() and d.name != "work"), to="model.txt")[-400:])
if "kinds" in gates:
    sh("dotnet", "build", HERE / "kinds/kinds.csproj", "-c", "Release", "-o", OUT / "kinds-runner", "-v", "q", "-nologo", f"-p:KronikolDll={final / 'Kronikol.dll'}")
    print(sh(*py, HERE / "kinds.py", OUT / "kinds", f"5.35.2={released},final={final}", OUT / "kinds-runner" / ("Kronikol.Tests.exe" if os.name == "nt" else "Kronikol.Tests"), to="kinds.txt")[-1800:])
if "edges" in gates:
    text = "".join(f"== {q.name}\n" + sh(*py, R4 / "edges/read_pw.py", q, OUT / "edges" / q.name, "5.35.2,final") for q in sorted((R4 / "edges").glob("q[0-9]")))
    text += "== short.py\n" + sh(*py, R4 / "edges/short.py", OUT / "edges/short", "5.35.2,final")
    (OUT / "edges.txt").write_text("\n".join(l for l in text.splitlines() if not l.startswith("{'")) + "\n", encoding="utf-8", newline="\n"); print(text[-200:])
if "stuck" in gates:
    text = "".join(sh(*py, R4 / "stuck/read_stuck.py", R4 / "stuck" / run, n, "5.35.2,final", OUT / "stuck" / run) for run, n in (("run-a", 7), ("run-b", 3)))
    (OUT / "stuck.txt").write_text("\n".join(l for l in text.splitlines() if not l.startswith("{'")) + "\n", encoding="utf-8", newline="\n")
if "inputs" in gates:
    sh(*py, HERE / "inputs.py", OUT / "inputs", "5.35.2,final", to="inputs.txt")
if "limits" in gates:
    for which, sizes in (("deep", "25,400,2000"), ("overlap", "300,1000"), ("ordinary", "0")):
        sh(*py, R4 / "limits/deep.py", which, "5.35.2,final", sizes, to=f"limits-{which}.txt", env={"PROBE_OUT": str(OUT / "limits")})
if "cost" in gates:
    print(sh(*py, HERE / "cost.py", OUT / "limits", 15, "5.35.2,final", to="cost.txt"))
print("done", *gates)
