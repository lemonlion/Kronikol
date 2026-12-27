"""Writes the candidate .ignore blocks compared in AGENTS_IGNORE_PLAN.md. usage: python make_blocks.py <blocks-dir>

shipped and pre-4271 come from the repository's history (InitAgentsCommand.IgnoreBody); issue is #218's suggestion.
"""
import pathlib, sys

out = pathlib.Path(sys.argv[1])
FOUR = ["Failures.md", "Failures.jsonl", "CLAUDE.md", "AGENTS.md"]


def write(name, *groups):
    lines = [line for group in groups for line in group]
    (out / f"{name}.ignore").write_bytes("\n".join(["# kronikol:begin", *lines, "# kronikol:end", ""]).encode())


def folder(name, exclude, files=None):
    """Walk into the folder, take back out what that brings in, walk its subfolders, name the four files."""
    return [f"!**/{name}/", exclude, f"!**/{name}/**/"] + [f"!**/{files or name}/**/{f}" for f in FOUR]


TEST_RESULTS = folder("TestResults", "**/TestResults/**")
LOGS = ["!**/.logs/", "**/.logs/**", "!**/.logs/kronikol/", "!**/.logs/kronikol/**/"] + [f"!**/.logs/kronikol/**/{f}" for f in FOUR]
ARTIFACTS = ["!**/artifacts/", "**/artifacts/*/**"]
# The issue's rules with one change: only what is a folder or more below bin is taken back out, never bin's own files.
BIN = folder("bin", "**/bin/*/**")
write("plan", ARTIFACTS, BIN, LOGS)                       # recommended
write("plan-keep", ARTIFACTS, BIN, TEST_RESULTS, LOGS)    # the same, with the TestResults group kept (Q1)
# The same, not walking the three folders that hold most of a build's files: measured and left out (section 2.5).
HEAVY = ["**/bin/**/refs/", "**/bin/**/runtimes/", "**/bin/**/.playwright/"]
write("plan-light", ARTIFACTS, BIN[:3] + HEAVY + BIN[3:], LOGS)
# Naming the build's own folders instead of a depth: considered, and it lets Java's bin/main and bin/test back in.
SHAPES = ["[Dd]ebug", "[Rr]elease", "net[0-9]*", "netstandard*", "netcoreapp*"]
write("named", ["!**/bin/"] + [f"**/bin/**/{s}/**" for s in SHAPES] + [f"!**/bin/**/{s}/" for s in SHAPES]
      + [f"!**/bin/**/{s}/**/" for s in SHAPES] + [f"!**/bin/**/{f}" for f in FOUR], LOGS)
print(", ".join(sorted(p.stem for p in out.glob("*.ignore"))))
