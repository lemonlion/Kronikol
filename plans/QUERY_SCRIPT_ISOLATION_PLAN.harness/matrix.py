"""Every case with every form of the script: matrix.py <dotnet> <sdk> <query.cs> <answer> <packages> <work> <form,...> <part>/<parts> [case ...]

Forms: now (as 5.35.2 writes it), issue (and ManagePackageVersionsCentrally=false), nowarn (and NoWarn=NU1507),
beside (as 5.35.2 writes it, with a Directory.Build.props of ours beside it)."""
import sys, pathlib, shutil
from probe import *
from cases import CASES
dotnet, sdk, script, answer, packages, work, forms, part = sys.argv[1:9]
want = pathlib.Path(answer).read_bytes()
text = pathlib.Path(script).read_text(encoding='utf-8')
LAST = '#:property TieredCompilationQuickJitForLoops=false\n'
assert text.count(LAST) == 1
OURS = '''<Project>
  <PropertyGroup>
    <ImportDirectoryPackagesProps>false</ImportDirectoryPackagesProps>
    <ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>
  </PropertyGroup>
</Project>
'''
def form(name):
    add = {'now': '', 'issue': '#:property ManagePackageVersionsCentrally=false\n', 'nowarn': '#:property NoWarn=NU1507\n', 'beside': ''}[name]
    files = {f'{REPORTS}/query.cs': text.replace(LAST, LAST + add)}
    if name == 'beside': files[f'{REPORTS}/Directory.Build.props'] = OURS
    return files
i, n = map(int, part.split('/'))
todo = [(c, f) for c in (sys.argv[9:] or CASES) for f in forms.split(',')][i::n]
for c, f in todo:
    root = pathlib.Path(work, f'{c}-{f}-{sdk}')
    shutil.rmtree(root, ignore_errors=True)
    write(root, {**CASES[c][1], **form(f), 'global.json': '{"sdk":{"version":"%s","rollForward":"disable"}}' % sdk})
    before = {str(p.relative_to(root)) for p in root.rglob('*') if p.is_file()}
    code, out, err, t = run(dotnet, root / REPORTS, ['run', '--file', 'query.cs', '--', '--describe'], environment(dotnet, work, {'NUGET_PACKAGES': packages}))
    new = sorted({str(p.relative_to(root)) for p in root.rglob('*') if p.is_file()} - before)
    verdict = judge(want, code, out)
    print(f'{c}\t{f}\t{sdk}\t{verdict}\t{code}\t{t:.0f}s\t{codes(out)}\t{len(new)} files written into the repository' + (': ' + new[0] if new else ''), flush=True)
    if verdict != 'clean': pathlib.Path(root, 'stdout.txt').write_bytes(out + b'\n--- stderr\n' + err)
