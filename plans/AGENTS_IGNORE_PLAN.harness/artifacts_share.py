"""How many of the sampled repositories build into artifacts/ ? usage: python artifacts_share.py <sample-dir> <part> <parts>
Reads each repository's root Directory.Build.props (one call each) for UseArtifactsOutput, ArtifactsPath or Arcade."""
import json, pathlib, re, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
repos = {}
for f in sorted(pathlib.Path(sys.argv[1]).glob("*.json")):
    repos.update({n: r for n, r in json.loads(f.read_text(encoding="utf-8")).items() if r and r["csproj"]})
part, parts = int(sys.argv[2]), int(sys.argv[3])
names = sorted(repos)[part::parts]
def props(n):
    d = subprocess.run(["gh", "api", f"repos/{n}/contents/Directory.Build.props", "-H", "Accept: application/vnd.github.raw"], capture_output=True)
    return n, d.stdout.decode("utf-8", "replace") if d.returncode == 0 else None
with ThreadPoolExecutor(8) as pool:
    got = dict(pool.map(props, names))
for n, t in got.items():
    if t is None: print("none", n)
    elif re.search(r"<UseArtifactsOutput>\s*true|<ArtifactsPath>", t, re.I): print("artifacts-output", n)
    elif "Microsoft.DotNet.Arcade.Sdk" in t: print("arcade", n)
    else: print("props", n)
