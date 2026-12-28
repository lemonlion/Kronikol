"""One repository with every setting of cases.py at once, on each SDK, as the script is today and with the file beside it.
sdks.py <sdks folder> <installed dotnet> <query.cs> <answer> <packages> <work> [sdk ...]"""
import sys, pathlib, shutil, concurrent.futures as cf
from probe import *
from cases import *
sdks, installed, script, answer, packages, work = sys.argv[1:7]
want = pathlib.Path(answer).read_bytes(); text = pathlib.Path(script).read_text(encoding='utf-8')
beside = (pathlib.Path(__file__).parent / 'beside.props').read_text(encoding='utf-8')
EVERYTHING = {**{k: v.replace('</packageSources>', '<add key="old" value="http://feed.shop.example/v3/index.json" /></packageSources>') for k, v in TWO.items()}, 'SharedAssemblyInfo.cs': '[assembly: System.Reflection.AssemblyCompany("Shop")]\n',
  P: cpm(STYLECOP + '<GlobalPackageReference Include="MinVer" Version="6.0.0" />'),
  D: props('''<PropertyGroup><TargetFrameworks>net8.0;net9.0</TargetFrameworks><MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>
<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><UseArtifactsOutput>true</UseArtifactsOutput><ArtifactsPath>$(MSBuildThisFileDirectory)artifacts</ArtifactsPath>
<RuntimeIdentifier>linux-arm64</RuntimeIdentifier></PropertyGroup>
<ItemGroup><PackageReference Include="StyleCop.Analyzers" PrivateAssets="all" /><Using Include="Xunit" /><Compile Include="$(MSBuildThisFileDirectory)SharedAssemblyInfo.cs" /></ItemGroup>
<Target Name="Policy" BeforeTargets="CoreCompile"><Warning Code="SHOP001" Text="Every project names an Owner." Condition="'$(Owner)' == ''" /></Target>'''),
  'Directory.Build.targets': props('<Target Name="RepositoryPolicy" BeforeTargets="CoreCompile"><Error Text="Every project sets RepositoryPolicy." /></Target>')}
def one(job):
    v, form = job
    own = pathlib.Path(sdks, v, 'dotnet.exe'); dotnet = str(own) if own.exists() else installed
    root = pathlib.Path(work, f'sdks-{v}-{form}'); shutil.rmtree(root, ignore_errors=True)
    files = {**EVERYTHING, f'{REPORTS}/query.cs': text, 'global.json': '{"sdk":{"version":"%s","rollForward":"disable"}}' % v}
    if form == 'beside': files[f'{REPORTS}/Directory.Build.props'] = beside
    write(root, files); before = {p for p in root.rglob('*') if p.is_file()}
    code, out, err, t = run(dotnet, root / REPORTS, ['run', '--file', 'query.cs', '--', '--describe'], environment(dotnet, work, {'NUGET_PACKAGES': packages}), timeout=400)
    new = [p for p in root.rglob('*') if p.is_file() and p not in before]
    return f'{v:9} {form:7} exit {code}  {judge(want, code, out):9} {len(new)} files written into the repository  {codes(out)}'
jobs = [(v, f) for v in (sys.argv[7:] or ['10.0.100', '10.0.116', '10.0.204', '10.0.300', '10.0.405', '11.0.101']) for f in ('now', 'beside')]
with cf.ThreadPoolExecutor(2) as pool:
    for r in pool.map(one, jobs): print(r, flush=True)
