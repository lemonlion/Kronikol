"""Which public .NET repositories track files in a folder named bin, TestResults, .logs or artifacts?

usage: python sample_repos.py <out-dir> <stratum>      one stratum per process, so the strata run side by side

Reads each repository's file list (the git trees API, one call each); nothing is cloned. Writes <stratum>.json:
{repo: {"stars": n, "truncated": bool, "files": total, "paths": [tracked paths holding one of the names],
        "gitignores": [paths], "csproj": n}}
"""
import json, pathlib, subprocess, sys
from concurrent.futures import ThreadPoolExecutor

STRATA = {
    "stars-1": "language:C# stars:>2000&sort=stars&order=desc&per_page=100&page=1",
    "stars-2": "language:C# stars:>2000&sort=stars&order=desc&per_page=100&page=2",
    "stars-3": "language:C# stars:>2000&sort=stars&order=desc&per_page=100&page=3",
    "microservices": "topic:microservices language:C#&sort=stars&order=desc&per_page=100",
    "cdk": "topic:aws-cdk language:C#&sort=stars&order=desc&per_page=60",
    "monorepo": "topic:monorepo language:C#&sort=stars&order=desc&per_page=60",
}
NAMES = {"bin", "TestResults", ".logs", "artifacts"}


def gh(*args):
    done = subprocess.run(["gh", "api", *args], capture_output=True)
    return json.loads(done.stdout.decode("utf-8")) if done.returncode == 0 else None


def tree(repo):
    found = gh(f"repos/{repo['full_name']}/git/trees/HEAD?recursive=1")
    if not found or "tree" not in found:
        return repo["full_name"], None
    blobs = [n["path"] for n in found["tree"] if n["type"] == "blob"]
    return repo["full_name"], {
        "stars": repo["stargazers_count"], "truncated": found.get("truncated", False), "files": len(blobs),
        "paths": [p for p in blobs if NAMES & set(p.split("/")[:-1])],
        "gitignores": [p for p in blobs if p.split("/")[-1] == ".gitignore"],
        "csproj": sum(p.endswith((".csproj", ".fsproj")) for p in blobs)}


out, stratum = pathlib.Path(sys.argv[1]), sys.argv[2]
found = gh("search/repositories?q=" + STRATA[stratum].replace(" ", "+").replace("#", "%23").replace(":>", ":%3E"))
with ThreadPoolExecutor(6) as pool:
    repos = dict(pool.map(tree, found["items"]))
out.mkdir(parents=True, exist_ok=True)
(out / f"{stratum}.json").write_bytes(json.dumps(repos, indent=0).encode())
print(stratum, len(repos), "repositories,", sum(v is None for v in repos.values()), "unreadable")
