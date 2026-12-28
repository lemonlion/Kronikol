"""What a Directory.Build.props beside the script sees on each SDK, before the script's own lines are read: names.py <sdks folder> <installed dotnet> <work> [sdk ...]"""
import sys, pathlib, shutil, concurrent.futures as cf
from probe import *
sdks, installed, work = sys.argv[1:4]
PROPS = '''<Project>
  <PropertyGroup>
    <_Seen>FileBasedProgram=$(FileBasedProgram) MSBuildProjectName=$(MSBuildProjectName) AssemblyName=$(AssemblyName) sameFolder=$([MSBuild]::ValueOrDefault('$(MSBuildProjectDirectory)', '').Equals($(MSBuildThisFileDirectory.TrimEnd('\\/'))))</_Seen>
  </PropertyGroup>
  <Target Name="Say" BeforeTargets="CoreCompile"><Warning Text="SEEN $(_Seen)" /></Target>
</Project>
'''
def one(v):
    own = pathlib.Path(sdks, v, 'dotnet.exe'); dotnet = str(own) if own.exists() else installed
    root = pathlib.Path(work, 'names-' + v); shutil.rmtree(root, ignore_errors=True)
    write(root, {'Reports/Directory.Build.props': PROPS, 'Reports/query.cs': '#:property PublishAot=false\nSystem.Console.WriteLine("answer");\n', 'global.json': '{"sdk":{"version":"%s","rollForward":"disable"}}' % v})
    code, out, err, t = run(dotnet, root / 'Reports', ['run', '--file', 'query.cs'], environment(dotnet, work))
    line = next((l for l in out.decode('utf-8', 'replace').splitlines() if 'SEEN' in l), out.decode('utf-8', 'replace')[:300])
    return f'{v:9} exit {code}  ' + line[line.find('SEEN') + 5:]
with cf.ThreadPoolExecutor(3) as pool:
    for r in pool.map(one, sys.argv[4:] or ['10.0.100', '10.0.116', '10.0.204', '10.0.300', '10.0.405', '11.0.101']): print(r, flush=True)
