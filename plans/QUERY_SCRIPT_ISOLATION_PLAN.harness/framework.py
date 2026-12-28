"""The MSBuild of Visual Studio (.NET Framework) on what lies in or below the folder: framework.py <MSBuild.exe> <props> <work>. Values with and without the file."""
import concurrent.futures as cf, json, pathlib, shutil, subprocess, sys
msbuild, props, work = sys.argv[1], pathlib.Path(sys.argv[2]).read_text(encoding='utf-8'), pathlib.Path(sys.argv[3]).resolve(); shutil.rmtree(work, ignore_errors=True)
def say(n, more=''): return f'<Project><PropertyGroup><{n}>$({n})+$(MSBuildThisFileDirectory)</{n}>{more}</PropertyGroup></Project>'
PROJECT = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>'
def one(folder):
    root = work / folder; at = root / 'tests'; project = at / 'x/x.csproj'; project.parent.mkdir(parents=True); project.write_text(PROJECT)
    for f, n, more in (('Directory.Build.props', 'P', '<UseArtifactsOutput>true</UseArtifactsOutput>'), ('Directory.Packages.props', 'K', ''), ('Directory.Build.targets', 'T', '')): (root / f).write_text(say(n, more))
    def ask():
        out = subprocess.run([msbuild, project.name, '-nologo', '-nr:false', '-getProperty:P,K,T,ArtifactsPath,OutputPath,DirectoryBuildPropsPath'], cwd=project.parent, capture_output=True, encoding='utf-8', errors='replace', timeout=200)
        try: return json.loads(out.stdout[out.stdout.index('{'):])['Properties']
        except Exception: return out.stdout[-300:] + out.stderr[-300:]
    before = ask(); (at / 'Directory.Build.props').write_text(props, encoding='utf-8'); after = ask()
    return f'{"right" if before == after and isinstance(before, dict) and before["P"] else "WRONG"}  {folder}' + ('' if before == after else f'\n   {before}\n   {after}')
with cf.ThreadPoolExecutor(2) as pool:
    for line in pool.map(one, ['plain', "O'Brien (x86)", 'My%20Shop', 'job@2']): print(line, flush=True)
