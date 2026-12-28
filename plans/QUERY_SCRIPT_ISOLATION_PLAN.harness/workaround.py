"""The switches of the plan's section 9, in the repository of sdks.py that has every setting at once: workaround.py <dotnet> <query.cs> <answer> <packages> <work>"""
import sys, pathlib, shutil
dotnet, script, answer, packages, work = sys.argv[1:6]; argv, sys.argv = sys.argv, ['sdks.py', '', dotnet, script, answer, packages, work, 'none']
source = (pathlib.Path(__file__).parent / 'sdks.py').read_text(encoding='utf-8').split('def one(job):')[0]; exec(compile(source.replace('__file__', repr(__file__)), 'sdks.py', 'exec'))
root = pathlib.Path(work, 'workaround'); shutil.rmtree(root, ignore_errors=True); write(root, {**EVERYTHING, f'{REPORTS}/query.cs': text}); before = {p for p in root.rglob('*') if p.is_file()}
for n in (1, 2):
    code, out, err, t = run(dotnet, root / REPORTS, ['run', '--file', 'query.cs', '-p:ImportDirectoryBuildProps=false', '-p:ImportDirectoryPackagesProps=false', '--', '--describe'], environment(dotnet, work, {'NUGET_PACKAGES': packages}))
    print(f'every setting at once, with the two switches, run {n}: exit {code}, {judge(want, code, out)}, {len([p for p in root.rglob("*") if p.is_file() and p not in before])} files written into the repository', flush=True)
