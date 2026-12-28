"""The script in folders with unusual names, under a repository whose three files would each show: odd.py <dotnet> <props> <work>"""
import json, os, pathlib, shutil, subprocess, sys, concurrent.futures as cf
dotnet, props, work = sys.argv[1], pathlib.Path(sys.argv[2]).read_text(encoding='utf-8'), pathlib.Path(sys.argv[3]).resolve()
shutil.rmtree(work, ignore_errors=True)
NAMES = ['plain', 'job@2', 'with space', "O'Brien", 'Program Files (x86)', '100% sure', 'a%20b', 'a%2520b', 'semi;colon', 'dollar$(x)', 'at@(y)', 'Ünïcødé 日本', 'UPPER.and.dots', 'tilde~1', 'plus+equals=']
def one(name):
    root = work / name; at = root / 'bin' / 'Reports'; at.mkdir(parents=True)
    for f, p in (('Directory.Build.props', 'P'), ('Directory.Packages.props', 'K'), ('Directory.Build.targets', 'T')): (root / f).write_text(f'<Project><PropertyGroup><{p}>repository</{p}></PropertyGroup></Project>')
    (at / 'Directory.Build.props').write_text(props, encoding='utf-8'); (at / 'query.cs').write_text('#:property PublishAot=false\nSystem.Console.WriteLine("answer");\n')
    (at / 'x').mkdir(); (at / 'x/x.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
    env = {**os.environ, 'DOTNET_NOLOGO': '1', 'DOTNET_CLI_TELEMETRY_OPTOUT': '1', 'MSBUILDDISABLENODEREUSE': '1'}
    def ask(cwd, *args):
        out = subprocess.run([dotnet, *args, '-getProperty:P,K,T'], cwd=cwd, env=env, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=240)
        try: return tuple(json.loads(out.stdout[out.stdout.index('{'):])['Properties'].values())
        except Exception: return (out.stdout + out.stderr)[-200:]
    script, project = ask(at, 'build', 'query.cs'), ask(at / 'x', 'msbuild', 'x.csproj')
    ok = script == ('', '', '') and project == ('repository',) * 3
    return f'{"right" if ok else "WRONG"}  {name:22}' + ('' if ok else f' script {script}, project {project}')
with cf.ThreadPoolExecutor(3) as pool:
    for line in pool.map(one, NAMES): print(line, flush=True)
