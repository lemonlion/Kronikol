"""One deliberate mistake at a time in the two taps and the command line, edited in place and put back, each built with the
test project that covers it. Usage: python taps.py <repo> <results.txt>   (nothing else may build in the worktree meanwhile)"""
import os, pathlib, re, subprocess, sys
repo, results = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve()
P, O, T = 'src/Kronikol.Extensions.ProxyTap/', 'src/Kronikol.Extensions.Otlp/', 'src/Kronikol.Tool/'
PT, OT, CT = ('ProxyTap', ['ProxyTapUrlCredentialTests', 'ProxyTapRegistrationTests']), ('Otlp', ['OtlpTapUrlCredentialTests', 'OtlpTapStallTests']), ('', ['Tool.RedactQueryFlagTests'])
MUTANTS = [
 ('T1', 'ProxyTap hands its sink the record as sent', P+'ProxyTap.cs', 'if (_options.HeaderPolicy == HeaderCapturePolicy.All)\n        {\n            _options.Sink.Log(log);', 'if (true)\n        {\n            _options.Sink.Log(log);', PT),
 ('T2', "ProxyTap's own list of parameters is not read", P+'ProxyTap.cs', 'redaction.QueryParameters.UnionWith(_options.SecretQueryParameters);', 'redaction.QueryParameters.UnionWith(CaptureRedaction.DefaultSecretQueryParameters);', PT),
 ('T3', 'the policy that records everything is redacted', P+'ProxyTap.cs', 'if (_options.HeaderPolicy == HeaderCapturePolicy.All)\n        {\n            _options.Sink.Log(log);', 'if (false)\n        {\n            _options.Sink.Log(log);', PT),
 ('T4', "registration does not copy ProxyTap's list", P+'ProxyTapServiceCollectionExtensions.cs', '        to.SecretQueryParameters.UnionWith(from.SecretQueryParameters);\n', '', PT),
 ('T5', 'the OTLP receiver hands its sink the span as exported', O+'OtlpTap.cs', '_options.Redaction is { } redaction ? redaction.Apply(log) : log', 'log', OT),
 ('T6', 'the OTLP receiver redacts when told not to', O+'OtlpTap.cs', '_options.Redaction is { } redaction ? redaction.Apply(log) : log', '(_options.Redaction ?? CaptureRedaction.Secrets()).Apply(log)', OT),
 ('T7', "registration does not copy the receiver's policy", O+'OtlpTapServiceCollectionExtensions.cs', '        to.Redaction = from.Redaction;\n', '', OT),
 ('T8', '--keep-query is ignored', T+'RedactionArgs.cs', '        policy.QueryParameters.ExceptWith(keptQuery);\n', '', CT),
 ('T9', '--redact-query is ignored', T+'RedactionArgs.cs', '        policy.QueryParameters.UnionWith(query);\n', '', CT),
 ('T10', 'export keeps its old policy', T+'ExportCommand.cs', 'RedactionArgs.Policy(redactHeaders, redactQuery, keepQuery)', 'new CaptureRedaction(CaptureRedaction.DefaultSecretHeaders.Concat(redactHeaders))', CT),
]
env = dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off')
lines = []
for id, what, file, old, new, (project, classes) in MUTANTS:
    f = repo/file; text = f.read_text(encoding='utf-8')
    name = 'Kronikol.Tests' + ('.' + project if project else '')
    if text.count(old) != 1: said, red = f'NOT APPLIED ({text.count(old)} matches)', []
    else:
        try:
            f.write_text(text.replace(old, new), encoding='utf-8', newline='\n')
            b = subprocess.run(['dotnet', 'build', str(repo/f'tests/{name}/{name}.csproj'), '-c', 'Debug', '-m:3', '--nologo', '-v', 'q'], capture_output=True, text=True, env=env)
            if b.returncode: said, red = 'DOES NOT BUILD ' + ' '.join(sorted(set(re.findall(r'error \w+: [^\[]+', b.stdout)))[:1]), []
            else:
                out = repo/f'tests/{name}/bin/Debug/net10.0'
                r = subprocess.run([str(out/f'{name}.exe'), '-noLogo', '-noColor', '-maxThreads', '2'] + [a for c in classes for a in ('-class', f'{name}.{c}')], capture_output=True, text=True, encoding='utf-8', errors='replace', env=env, cwd=out)
                red = sorted({re.sub(r'\(.*', '', x) for x in re.findall(r'^\s+Kronikol\.Tests\.(\S.*?) \[FAIL\]', r.stdout, re.M)})
                total = re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', r.stdout)
                said = f'{total.group(3)} of {total.group(1)} red' if total else 'NO RESULT'
        finally:
            f.write_text(text, encoding='utf-8', newline='\n')
    lines.append(f"{id:4} {what:56} {said:14} {', '.join(x.split('.', 1)[1] for x in red) if red else '*** NOT CAUGHT ***' if ' red' in said else ''}")
    print(lines[-1][:240], flush=True)
results.write_text('\n'.join(lines) + '\n', encoding='utf-8')
