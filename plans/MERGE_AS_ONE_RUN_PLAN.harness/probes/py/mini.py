"""A small test project of chosen classes: mini.py <worktree> <class>[,<class>...] [--core] [--extra file,file] [--parts "a b|c"] [--limit seconds] [--no-build].
Compiles those classes' files alone (as Kronikol.Tests, so internals show) against the worktree's built Kronikol and Kronikol.Tool, and runs them, one process a part. --core rebuilds the core library first."""
import argparse, concurrent.futures, os, pathlib, re, subprocess, sys, time
sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
a = argparse.ArgumentParser(); a.add_argument("tree"); a.add_argument("classes"); a.add_argument("--core", action="store_true"); a.add_argument("--extra", default="")
a.add_argument("--parts", default=""); a.add_argument("--limit", type=int, default=600); a.add_argument("--no-build", action="store_true"); a.add_argument("--width", type=int, default=600)
o = a.parse_args(); tree = pathlib.Path(o.tree).resolve(); tests = tree / "tests/Kronikol.Tests"; home = tree / "obj/mini"; home.mkdir(parents=True, exist_ok=True)
def build(what):
    began = time.time(); r = subprocess.run(["dotnet", "build", *what, "-c", "Debug", "-v", "q", "-nologo", "-m:2", "-clp:ErrorsOnly"], capture_output=True, text=True, encoding="utf-8", errors="replace", cwd=tree)
    lines = sorted({l.strip() for l in r.stdout.splitlines() if "error" in l.lower()}); print(f"built {pathlib.Path(what[0]).name}: {time.time() - began:.0f} s, exit {r.returncode}"); [print("  ", l[:400]) for l in lines[:15] if r.returncode]
    if r.returncode: sys.exit(1)
if o.core: build(["src/Kronikol", "-f", "net10.0", "-p:GeneratePackageOnBuild=false"]); build(["src/Kronikol.Extensions.Otlp", "-f", "net10.0", "-p:BuildProjectReferences=false", "-p:GeneratePackageOnBuild=false"]); build(["src/Kronikol.Tool", "-p:BuildProjectReferences=false", "-p:GeneratePackageOnBuild=false"])
always = ["ReportFile.cs", "ReportHtml.cs", "ReportPayloadText.cs"]
stand_in = home / "Collections.cs"
if not stand_in.exists(): stand_in.write_text('namespace Kronikol.Tests;\n[CollectionDefinition("DiagramsFetcher", DisableParallelization = true)]\npublic class DiagramsFetcherStandIn { }\n', encoding="utf-8")
files = [stand_in] + [tests / f for f in always] + [tests / (c.replace(".", "/") + ".cs") for c in o.classes.split(",")] + [tests / f for f in o.extra.split(",") if f]
missing = [str(f) for f in files if not f.exists()]; assert not missing, missing
project = '''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><AssemblyName>Kronikol.Tests</AssemblyName><RootNamespace>Kronikol.Tests</RootNamespace><IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject><EnableDefaultCompileItems>false</EnableDefaultCompileItems><SatelliteResourceLanguages>en</SatelliteResourceLanguages><RunAnalyzers>false</RunAnalyzers></PropertyGroup>
  <ItemGroup><PackageReference Include="xunit.v3" Version="3.2.2" /><PackageReference Include="JsonSchema.Net" Version="9.4.0" /><PackageReference Include="AngleSharp" Version="1.5.0" /><PackageReference Include="YamlDotNet" Version="16.3.0" /><PackageReference Include="Microsoft.AspNetCore.Mvc.Testing" Version="10.*" />
    <ProjectReference Include="..\\..\\src\\Kronikol\\Kronikol.csproj" /><ProjectReference Include="..\\..\\src\\Kronikol.Tool\\Kronikol.Tool.csproj" /><Using Include="Xunit" /></ItemGroup>
  <ItemGroup>
''' + "\n".join(f'    <Compile Include="{f}" />' for f in dict.fromkeys(files)) + f'\n    <Content Include="{tests}/TestData/**/*" LinkBase="TestData" CopyToOutputDirectory="PreserveNewest" />' + "\n  </ItemGroup>\n</Project>\n"
p = home / "Kronikol.Tests.csproj"
packages = lambda text: text.split("<Compile")[0]; same = p.exists() and packages(p.read_text(encoding="utf-8")) == packages(project)
if not p.exists() or p.read_text(encoding="utf-8") != project: p.write_text(project, encoding="utf-8")
if not o.no_build: build([str(p), "-p:BuildProjectReferences=false"] + (["--no-restore"] if same and (home / "obj/project.assets.json").exists() else []))
exe = home / "bin/Debug/net10.0/Kronikol.Tests.exe"
def run(part):
    args = [str(exe), "-maxThreads", "1", "-noLogo", "-noColor"]
    for c in part.split(): args += ["-method", "Kronikol.Tests." + c[7:]] if c.startswith("method:") else ["-method-", "Kronikol.Tests." + c[4:]] if c.startswith("not:") else ["-class", "Kronikol.Tests." + c]
    began = time.time()
    try: text = subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace", cwd=exe.parent, timeout=o.limit, env=dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_KEEP_RUNS="off")).stdout
    except subprocess.TimeoutExpired as e: text = (e.stdout or b"").decode("utf-8", "replace") + "\nTIMED OUT"
    return part, text, time.time() - began
parts = [x for x in (o.parts.split("|") if o.parts else [" ".join(o.classes.split(","))]) if x.strip()]; bad = 0
with concurrent.futures.ThreadPoolExecutor(min(len(parts), 5)) as pool:
    for part, text, seconds in (f.result() for f in concurrent.futures.as_completed([pool.submit(run, part) for part in parts])):
        total = re.findall(r"Total: .*", text); print(f"[{seconds:.0f} s] {part[:90]}: {total[-1] if total else 'NO TOTAL ' + text[-400:]}"); bad += not total or "Failed: 0" not in total[-1] or "Errors: 0" not in total[-1]
        for m in re.finditer(r"^\s+\S.* \[FAIL\]\n(?:.*\n){0,12}", text, re.M):
            print("\n".join(l[:o.width] for l in m.group(0).splitlines() if not re.search(r"Stack Trace|at System|InvokeStub|^Report diag|^Info:|^Warning:", l)))
sys.exit(1 if bad else 0)
