"""What real bin folders hold on this machine: files directly in one, and what the first folder below it is called.
usage: python local_bins.py <dir of file lists>"""
import collections, pathlib, sys

for f in sorted(pathlib.Path(sys.argv[1]).glob("*.txt")):
    paths = [p.replace("\\", "/") for p in f.read_text(encoding="utf-8", errors="replace").splitlines()]
    bins, direct, first = set(), collections.Counter(), collections.Counter()
    inside = 0
    for p in paths:
        parts = p.split("/")
        if "bin" not in parts[:-1]:
            continue
        inside += 1
        i = parts.index("bin")
        bins.add("/".join(parts[: i + 1]))
        rest = parts[i + 1:]
        if len(rest) == 1:
            direct["/".join(parts[: i + 1])] += 1
        else:
            first[rest[0]] += 1
    reports = [p for p in paths if p.endswith("/Failures.md")]
    print(f"{f.stem}: {len(paths)} files, {inside} under {len(bins)} bin folders; first folder below bin: {dict(first.most_common(8))}")
    print(f"   files directly in a bin folder: {sum(direct.values())} in {len(direct)} folders  {dict(direct.most_common(5))}")
    print(f"   Failures.md: {len(reports)}, of them under runs/: {sum('/runs/' in p for p in reports)}")
    for p in reports[:3]:
        print("      ", p)
