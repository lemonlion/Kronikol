"""Writes the three programs: p1-where-it-lands.cs on the published 5.45.4 and on two checkouts, with a switch (P1_TEMPLATES=1) for a
suite that has HistoryShapeTemplates, the one whose fragment carries its calls since 5.36.4.
Usage: python setup.py <out folder> <checkout of R1> <checkout of R2>; then for each of pub, r1 and r2, in its folder:
dotnet build p1.cs, and P1_TEMPLATES=1 dotnet run --no-build --file p1.cs -- out-templates (add: none, for no redaction), and scan.py."""
import pathlib, sys
here = pathlib.Path(__file__).resolve().parent
out, r1, r2 = (pathlib.Path(a).resolve() for a in sys.argv[1:4])
src = (here.parent / "p1-where-it-lands.cs").read_bytes().decode("utf-8")
names = ["Kronikol", "Kronikol.Extensions.BigQuery", "Kronikol.Extensions.CloudStorage", "Kronikol.Extensions.BlobStorage", "Kronikol.Extensions.StorageQueues"]
body = "\n".join(l for l in src.split("\n") if not any(l == f"#:package {n}@5.35.2" for n in names))
old = "WriteHistoryLedger = format == DataFormat.Json, ShowScenarioHistory = true\n    });"
assert body.count(old) == 1
body = body.replace(old, "WriteHistoryLedger = format == DataFormat.Json, ShowScenarioHistory = true,\n        // From 5.36.4 a fragment carries the run's calls only where the suite has templates of its own.\n"
                         "        HistoryShapeTemplates = Environment.GetEnvironmentVariable(\"P1_TEMPLATES\") == \"1\" ? [new Kronikol.History.HistoryShapeTemplate(\"no-path-holds-this\", \"{x}\")] : []\n    });")
for who, lines in {"pub": [f"#:package {n}@5.45.4" for n in names], "r1": [f"#:project {r1.as_posix()}/src/{n}/{n}.csproj" for n in names], "r2": [f"#:project {r2.as_posix()}/src/{n}/{n}.csproj" for n in names]}.items():
    d = out / who; d.mkdir(parents=True, exist_ok=True)
    (d / "p1.cs").write_bytes(("\n".join(lines) + "\n" + body).encode("utf-8"))
