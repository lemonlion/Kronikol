"""One deliberate mistake at a time in a copy of src/Kronikol, built alone and dropped into a copy of the test output, to see
which facts go red. Usage: python mutate.py <repo> <results.txt> [id ...]   (build tests/Kronikol.Tests first)"""
import concurrent.futures as cf, os, pathlib, re, shutil, subprocess, sys
repo, results = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve()
R, S, M, I, C, H, F, L = ('Tracking/CaptureRedaction.cs', 'History/InteractionShape.cs', 'CallGraph/MessageTable.cs', 'Ingestion/IngestPipeline.cs',
                       'PlantUml/SequenceCollapser.cs', 'History/HistoryRunContext.cs', 'InternalFlow/FlowSpan.cs', 'Ingestion/MalformedLine.cs')
MUTANTS = [
 # what is cleaned
 ('M01', "a call's address is stored as sent", R, '        var uri = RedactUri(log.Uri);\n', '        var uri = log.Uri;\n'),
 ('M02', "an address's user name and password are kept", R, "path.Contains('@') ? AddressUserInfo().Replace(path, _ => ReplacementInUrl) : path", 'path'),
 ('M03', "a phase variant's address is stored as sent", R, 'var uri = RedactUri(variant.Uri);', 'var uri = variant.Uri;'),
 ('M04', "a phase variant's label is stored as sent", R, 'var label = RedactLabel(variant.Method);', 'string? label = null;'),
 ('M05', "an older rule's mark is stored as sent", R, 'if (mark is null || mark.Absent)', 'if (true)'),
 ('M06', "a mark's label is stored as sent", R, 'var label = RedactLabel(mark.Method);', 'string? label = null;'),
 ('M07', "an action's label is stored as sent", R, 'if (RedactLabel(log.Method) is { } label)', 'if (RedactLabel(HttpMethod.Get) is { } label)'),
 ('M08', "an action's note is stored as sent", R, 'var quotes = log.IsUserAction || log.Error is not null;', 'var quotes = log.Error is not null;'),
 ('M09', "a failed call's note is stored as sent", R, 'var quotes = log.IsUserAction || log.Error is not null;', 'var quotes = log.IsUserAction;'),
 ('M10', 'a URL in a header is stored as sent', R, 'var value = RedactUrlsIn(header.Value);', 'var value = header.Value;'),
 ('M11', 'a URL in an error is stored as sent', R, 'var error = RedactUrlsIn(RedactContentText(log.Error));', 'var error = RedactContentText(log.Error);'),
 ('M12', "a span's name is drawn as it came", F, 'Redacted(NameOf(activity))', 'NameOf(activity)'),
 ('M13', "an ingested span's name is drawn as it came", I, 'Kronikol.InternalFlow.FlowSpan.Redacted(span.Name)', 'span.Name'),
 ('M14', 'the ledger is quoted as it is', H, 'verdicts = Redacted(verdicts, redaction);', ';'),
 ('M15', 'a torn line is quoted under a policy', L, 'redacting ? $"{Source}:{LineNumber}: {Message}" : ToString()', 'ToString()'),
 ('M16', 'a torn line is never quoted', L, 'redacting ? $"{Source}:{LineNumber}: {Message}" : ToString()', '$"{Source}:{LineNumber}: {Message}"'),
 # which names
 ('M17', 'a name matches in its one spelling', R, "name.AsSpan().IndexOfAny('-', '_') < 0 ? name : name.Replace(\"-\", \"\").Replace(\"_\", \"\")", 'name'),
 ('M18', "a name's escapes are not read", R, "name.Contains('%') ? Uri.UnescapeDataString(name) : name", 'name'),
 ('M19', "Azure's two header names are not on the list", R, '        "ocp-apim-subscription-key",\n        "x-functions-key",\n', ''),
 ('M20', 'a cleared list still redacts', R, 'QueryParameters.Contains(', 'DefaultSecretQueryParameters.Contains('),
 ('M21', 'a list of headers of its own drops the parameters', R, 'Headers = new HashSet<string>(headers ?? DefaultSecretHeaders, SpellingComparer.Instance);', 'Headers = new HashSet<string>(headers ?? DefaultSecretHeaders, SpellingComparer.Instance); if (headers is not null) QueryParameters.Clear();'),
 # how an address is read
 ('M22', "parameters are looked for in the path", R, ': path;\n        var redactedRest', ': WithoutSecretValues(path);\n        var redactedRest'),
 ('M23', "what follows a '#' is not read", R, "written.AsSpan().IndexOfAny('?', '#')", "written.AsSpan().IndexOf('?')"),
 ('M24', 'user info goes before the parameters', R, '        var touched = false;\n        var replaced = QueryInText()', '        text = WithoutUserInfo(text, inText: true);\n        var touched = false;\n        var replaced = QueryInText()'),
 ('M25', 'the parameter goes, not its value', R, '.Append(query, kept, next - kept).Append(ReplacementInUrl);', '.Append(query, kept, name.Index + 1 - kept);'),
 ('M26', "a '?' ends a value", R, '[GeneratedRegex(@"[&#]|\\\\u0026", ', '[GeneratedRegex(@"[&#?]|\\\\u0026", '),
 ('M27', 'a value that is not secret is skipped whole', R, 'name = ParameterName().Match(query, next);', "name = ParameterName().Match(query, query.IndexOfAny(['&', '#'], next) is var skip && skip < 0 ? query.Length : skip);"),
 ('M28', "an escaped address's parameters are not read", R, '(?:[?&#]|%3F|%26|%23|\\\\u0026)(?:amp;)?', '(?:[?&#]|\\\\u0026)(?:amp;)?'),
 ('M29', "an escaped value runs on to the next plain '&'", R, '[&#]|\\\\u0026|%2[236]', '[&#]|\\\\u0026'),
 ('M30', "an escaped address's user name and password are kept", R, 'text.Contains("%40", StringComparison.Ordinal) ? EscapedUserInfo().Replace(text, _ => ReplacementInUrl) : text', 'text'),
 ('M31', 'a quote ends a value in an address of its own', R, '[GeneratedRegex(@"[&#]|\\\\u0026", ', '[GeneratedRegex(@"[&#\']|\\\\u0026", '),
 ('M32', "a quote ends an address's password", R, '@"(?<=://)[^/?#]+(?=@)"', '@"(?<=://)[^/?#\']+(?=@)"'),
 ('M33', "an '&' ends an address's password", R, '@"(?<=://)[^/?#]+(?=@)"', '@"(?<=://)[^/?#&]+(?=@)"'),
 ('M34', 'a password in a query runs on past the parameter', R, '@"(?<=://)[^/?#&]+(?=@)"', '@"(?<=://)[^/?#]+(?=@)"'),
 # how text is read
 ('M35', 'text needs no "?" before a parameter', R, '@"(?:[?#]|%3F|%23)(?:', '@"(?:[?&#]|%3F|%23)(?:'),
 ('M36', 'an apostrophe never ends an address in text', R, """'(?=[^\\s""<>\\\\]*(?:&|\\\\u0026))""", "'"),
 ('M37', 'an "&amp;" is not read', R, '(?:amp;)?', ''),
 ('M38', "JSON's \\u0026 is not read", R, '%23|\\\\u0026)(?:amp;)?', '%23)(?:amp;)?'),
 ('M51', 'an apostrophe always ends an address in text', R, """|'(?=[^\\s""<>\\\\]*(?:&|\\\\u0026))""", ''),
 ('M52', "an escaped value runs past an escaped quote", R, '%2[236]', '%2[36]'),
 ('M53', "JSON's other escapes end an address", R, '\\\\u(?:0026|0027|002B)', '\\\\u0026'),
 ('M54', "a clone URL as Python escapes it is not read", R, '%3A(?:%2F%2F|//)', '%3A%2F%2F'),
 ('M55', "a span's lane shows its name", F, 'Redacted(SpanSource.Of(activity))', 'SpanSource.Of(activity)'),
 ('M56', 'a verdict does not say that what differs is redacted', H, '"; what differs is redacted"', '""'),
 ('M57', 'a second policy forgets which call it was', R, 'log.SentAs ?? RecordedUri', 'RecordedUri'),
 ('M58', "calls a tap redacted are drawn as one", C, 'request.SentAs is null && target.Contains("=[REDACTED]", StringComparison.Ordinal) ? response?.Content : null', '(string?)null'),
 # what is written
 ('M39', 'a replacement is written as it is', R, 'private string ReplacementInUrl => ', 'private string ReplacementInUrl => true ? Replacement ?? "" : '),
 ('M40', 'no replacement at all throws', R, '(Replacement ??= "")', 'Replacement'),
 ('M41', 'a rebuilt address is always canonicalized', R, 'DangerousDisablePathAndQueryCanonicalization = asWritten', 'DangerousDisablePathAndQueryCanonicalization = false'),
 ('M42', "an S3 key's escapes are undone", R, ' || again.ToString() != from.ToString()', ''),
 ('M43', 'calls that differed in what was replaced are drawn as one', C, 'request.SentAs?.ToString(System.Globalization.CultureInfo.InvariantCulture)', '""'),
 ('M50', "an address is read as it was typed", R, "uri.IsAbsoluteUri && !uri.OriginalString.StartsWith('/') ? uri.AbsoluteUri : uri.OriginalString", 'uri.OriginalString'),
 # R1
 ('M44', "the fragment's paths hold values", S, "        var query = path.IndexOf('?');\n        if (query < 0)\n            return path;", "        var query = path.IndexOf('?');\n        if (true)\n            return path;"),
 ('M45', "rules 6 and 7's path holds values", S, 'var path7 = WithoutQueryValues(uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString);', 'var path7 = uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString;'),
 ('M46', "the fragment drops a query's names too", S, 'return keys.Length == 0 ? path[..query] : path[..(query + 1)] + string.Join("&", keys);', 'return path[..query];'),
 ('M47', "a card's host holds user info", M, "authority = authority[(authority.LastIndexOf('@') + 1)..];", ''),
 ('M48', 'user info ends at the first "@"', M, "authority.LastIndexOf('@')", "authority.IndexOf('@')"),
 ('M49', "ingest's diagnostic prints the address", I, 'for a call to {record.ServiceName}:', 'for a call to {record.ServiceName} {record.Uri}:'),
]
CLASSES = ['Tracking.UrlCredentialTests', 'Tracking.UrlCredentialFilesTests', 'Tool.RedactQueryFlagTests', 'CallGraph.MessageTableTests', 'History.HistoryRawCallsTests']
tests = repo/'tests/Kronikol.Tests/bin/Debug'
env = dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off', MSYS_NO_PATHCONV='1')
def one(m):
    id, what, file, old, new = m
    root = tests.parent/'mut'/id
    shutil.rmtree(root, ignore_errors=True)
    shutil.copytree(repo/'src/Kronikol', root/'src/Kronikol', ignore=shutil.ignore_patterns('bin', 'obj'))
    f = root/'src/Kronikol'/file
    text = f.read_text(encoding='utf-8')
    if text.count(old) != 1: return id, what, f'NOT APPLIED ({text.count(old)} matches)', []
    f.write_text(text.replace(old, new), encoding='utf-8', newline='\n')
    b = subprocess.run(['dotnet', 'build', str(root/'src/Kronikol/Kronikol.csproj'), '-c', 'Debug', '-m:1', '--nologo', '-v', 'q', '-p:GeneratePackageOnBuild=false', '-o', str(root/'out')], capture_output=True, text=True, env=env)
    if b.returncode: return id, what, 'DOES NOT BUILD ' + ' '.join(sorted(set(re.findall(r'error \w+: [^\[]+', b.stdout)))[:2]), []
    run = tests/f'mut-{id}'
    shutil.rmtree(run, ignore_errors=True); shutil.copytree(tests/'net10.0', run)
    shutil.copy2(root/'out/Kronikol.dll', run/'Kronikol.dll')
    args = [str(run/'Kronikol.Tests.exe'), '-noLogo', '-noColor', '-maxThreads', '2'] + [a for c in CLASSES for a in ('-class', 'Kronikol.Tests.' + c)]
    r = subprocess.run(args, capture_output=True, text=True, encoding='utf-8', errors='replace', env=env, cwd=run)
    red = sorted({re.sub(r'\(.*', '', x) for x in re.findall(r'^\s+Kronikol\.Tests\.(\S.*?) \[FAIL\]', r.stdout, re.M)})
    total = re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', r.stdout)
    shutil.rmtree(run, ignore_errors=True); shutil.rmtree(root, ignore_errors=True)
    return id, what, f'{total.group(3)} of {total.group(1)} red' if total else 'NO RESULT', red
base = subprocess.run([str(tests/'net10.0/Kronikol.Tests.exe'), '-noLogo', '-noColor', '-maxThreads', '4'] + [a for c in CLASSES for a in ('-class', 'Kronikol.Tests.' + c)], capture_output=True, text=True, encoding='utf-8', errors='replace', env=env, cwd=tests/'net10.0')
if not re.search(r'Errors: 0, Failed: 0,', base.stdout): sys.exit('the facts are red before any mistake is made: ' + ', '.join(re.findall(r'^\s+(\S.*?) \[FAIL\]', base.stdout, re.M)))
print('no mistake', re.search(r'Total: \d+', base.stdout).group(), 'none red', flush=True)
wanted = set(sys.argv[3:])
with cf.ThreadPoolExecutor(4) as ex:
    lines = []
    for id, what, said, red in ex.map(one, [m for m in MUTANTS if not wanted or m[0] in wanted]):
        lines.append(f"{id}  {what:52} {said:16} {', '.join(x.split('.', 1)[1] for x in red) if red else '*** NOT CAUGHT ***' if ' red' in said else ''}")
        print(lines[-1][:230], flush=True)
results.write_text('\n'.join(lines) + '\n', encoding='utf-8')
