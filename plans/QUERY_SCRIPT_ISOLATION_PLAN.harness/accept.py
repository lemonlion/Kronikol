"""The issue's repository (#114) with a published Kronikol: accept.py <version> <empty work folder> <kronikol checkout for the template's sources>
A real xUnit v3 test project, its report queried as a CI job would (the first run, parsed), then the tool, and a merge in the repository's root."""
import json, os, pathlib, re, shutil, subprocess, sys, time

version, work, source = sys.argv[1], pathlib.Path(sys.argv[2]).resolve(), pathlib.Path(sys.argv[3])
def say(text): print(text.replace(str(work), '<work>').replace(work.as_posix(), '<work>').replace(json.dumps(str(work))[1:-1], '<work>'), flush=True)
assert not work.exists() or not any(work.iterdir()), f'{work} is not empty'
repo = work / 'repo'; project = repo / 'tests' / 'Shop.Tests'; project.mkdir(parents=True)
# NuGet remembers a package's versions for half an hour; a fresh runner does not, and a release is tried right after it is out.
env = {**os.environ, 'KRONIKOL_HISTORY': 'off', 'DOTNET_CLI_TELEMETRY_OPTOUT': '1', 'DOTNET_NOLOGO': '1', 'NUGET_HTTP_CACHE_PATH': str(work / 'http-cache')}
for name in ('CI', 'GITHUB_ACTIONS', 'TF_BUILD'): env.pop(name, None)

# As the issue gives them.
(repo / 'nuget.config').write_text('<configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" />'
    '<add key="dotnet-public" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" /></packageSources></configuration>')
(repo / 'global.json').write_text('{"sdk":{"version":"10.0.100","rollForward":"latestFeature"}}')
# The template's own test project, its versions moved to where central package management wants them.
template = source / 'templates' / 'kronikol-xunit3'
for f in template.rglob('*'):
    if f.is_file(): (project / f.relative_to(template)).parent.mkdir(parents=True, exist_ok=True); shutil.copyfile(f, project / f.relative_to(template))
run_end = project / 'Infrastructure' / 'TestRun.cs'; t = run_end.read_text(encoding='utf-8'); assert t.count('SeparateSetup = true,') == 1; run_end.write_text(t.replace('SeparateSetup = true,', 'SeparateSetup = true, GenerateMergeableData = true,'), encoding='utf-8')
csproj = project / 'KronikolComponentTests.csproj'; text = csproj.read_text(encoding='utf-8')
versions = {name: v.replace('$(MvcTestingVersion)', re.search(r'<MvcTestingVersion>([^<]+)', text).group(1)) for name, v in re.findall(r'<PackageReference Include="([^"]+)" Version="([^"]+)"', text)}
versions['Kronikol.xUnit3'] = version
csproj.unlink(); (project / 'Shop.Tests.csproj').write_text(re.sub(r'(<PackageReference Include="[^"]+") Version="[^"]+"', r'\1', text), encoding='utf-8')
(repo / 'Directory.Packages.props').write_text('<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup>'
    + ''.join(f'<PackageVersion Include="{n}" Version="{v}" />' for n, v in versions.items()) + '</ItemGroup></Project>')

def run(what, *command, cwd=repo, limit=900):
    began = time.time(); r = subprocess.run(command, cwd=cwd, env=env, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=limit)
    say(f'\n$ {what}\n  exit {r.returncode}, {time.time() - began:.0f} s, stdout {len(r.stdout)} characters, stderr {len(r.stderr)}'); return r

def answer(what, r):
    first = r.stdout.lstrip('\ufeff').splitlines()[:1]
    try: parsed = 'parses as JSON: ' + ', '.join(list(json.loads(r.stdout.lstrip('\ufeff')))[:4])
    except ValueError as e: parsed = f'DOES NOT PARSE ({e})'
    say(f'  {what}: {parsed}\n  first line: {(first or ["(nothing)"])[0][:150]}\n  NU1507 lines: {r.stdout.count("warning NU1507")}'); return 'DOES NOT' not in parsed and r.returncode == 0

r = run('dotnet test tests/Shop.Tests', 'dotnet', 'test', 'tests/Shop.Tests', '-v', 'q')
if r.returncode: say(r.stdout[-3000:] + r.stderr[-1000:]); sys.exit(1)
reports = next(project.rglob('query.cs')).parent; relative = reports.relative_to(repo).as_posix()
say(f'  Kronikol.dll: {[p.name for p in (pathlib.Path(env.get("NUGET_PACKAGES", pathlib.Path.home() / ".nuget/packages")) / "kronikol").glob(version)]}; {relative}: {sorted(p.name for p in reports.iterdir() if p.is_file())}')
say(f"  Directory.Build.props beside query.cs: {(reports / 'Directory.Build.props').exists()}")
ok = answer('the first query', run(f'dotnet run --file {relative}/query.cs -- services {relative} --json', 'dotnet', 'run', '--file', f'{relative}/query.cs', '--', 'services', relative, '--json'))
ok &= answer('the second', run('the same again', 'dotnet', 'run', '--file', f'{relative}/query.cs', '--', 'services', relative, '--json'))
r = run('dotnet test again, unchanged', 'dotnet', 'test', 'tests/Shop.Tests', '-v', 'q', '--no-build')
ok &= answer('a query after it', run('the query again', 'dotnet', 'run', '--file', f'{relative}/query.cs', '--', 'services', relative, '--json'))

run(f'dotnet tool install Kronikol.Tool {version}', 'dotnet', 'tool', 'install', 'Kronikol.Tool', '--version', version, '--tool-path', str(work / 'tool'), '--add-source', 'https://api.nuget.org/v3/index.json', cwd=work)
tool = str(work / 'tool' / ('kronikol.exe' if os.name == 'nt' else 'kronikol'))
r = run(f'kronikol merge "{relative}/*" -o combined/TestRunReport.html', tool, 'merge', str(reports / '*'), '-o', 'combined/TestRunReport.html'); say('  stderr: ' + r.stderr.strip()[:600]); ok &= r.returncode == 0 and 'damaged' not in r.stderr
ok &= answer('a query in combined/', run('dotnet run --file combined/query.cs -- services combined --json', 'dotnet', 'run', '--file', 'combined/query.cs', '--', 'services', 'combined', '--json'))
r = run(f'kronikol merge {relative} -o TestRunReport.html, in the root', tool, 'merge', relative, '-o', 'TestRunReport.html'); ok &= r.returncode == 0
say(f"  Directory.Build.props in the root: {(repo / 'Directory.Build.props').exists()}")
ok &= answer('a query in the root', run('dotnet run --file query.cs -- services . --json', 'dotnet', 'run', '--file', 'query.cs', '--', 'services', '.', '--json'))
say(f'\n{version}: {"EVERY ANSWER PARSES" if ok else "SOMETHING IS WRONG"}')
