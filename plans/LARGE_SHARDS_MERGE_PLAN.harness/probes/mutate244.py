# Mutation run for #244 R1 (plans/LARGE_SHARDS_MERGE_PLAN.md section 7): each mutant must turn a fact red.
# Usage: python -u mutate244.py <worktree> <results-file> [ids...]
import pathlib
import subprocess
import sys
import time

WT = pathlib.Path(sys.argv[1])
OUT = pathlib.Path(sys.argv[2])
ONLY = set(sys.argv[3:])

W = 'src/Kronikol/Reports/Merge/JsonWindow.cs'
S = 'src/Kronikol/Reports/Merge/MergeableReportReader.Streaming.cs'
R = 'src/Kronikol/Reports/Merge/MergeableReportReader.cs'
U = 'src/Kronikol/Reports/Merge/Utf8TextStreams.cs'
G = 'src/Kronikol/Reports/ReportGenerator.cs'
C = 'src/Kronikol.Tool/MergeCommand.cs'
N = 'src/Kronikol/Reports/Merge/MergeableReportRenderer.cs'
Q = 'src/Kronikol/Query/ReportScanner.cs'
L = 'LargeShardReaderTests'
O = 'MergeStreamedOutputsTests'

OOM_CATCH = '''        catch (OutOfMemoryException)
        {
            error.WriteLine(phase.OutOfMemory());
            return 1;
        }
'''

OOM_RETHROW = '''        catch (OutOfMemoryException)
        {
            throw;
        }
'''

MUTANTS = [
    ('M1', 'drop the refill-grow', [(W, '            Grow();\n', '            throw new FormatException("no growth");\n')], f'{L}.T4|{L}.T3'),
    ('M2', "buffer an unknown key's tokens instead of skipping them",
     [(S, 'seen.SawRelationships = true;\n                        window.SkipValue(ref reader);',
       'seen.SawRelationships = true;\n                        window.ReadWholeValue(ref reader); using (JsonDocument.ParseValue(ref reader)) { }')], f'{L}.T1_'),
    ('M3', 'grow the window with checked arithmetic, no cap',
     [(W, 'if (_size >= _cap)', 'if (false)'), (W, 'var size = (int)Math.Min((long)_size * 2, _cap);', 'var size = checked(_size * 2);')],
     f'{L}.T12|{L}.T1b'),
    ('M4', 'check each gate as its key is met',
     [(S, '                    seen.Note(name, window, ref reader);\n                    break;',
       '                    seen.Note(name, window, ref reader);\n                    if (seen.MergeableVersion is { } mv && mv.ValueKind == JsonValueKind.Number && mv.GetInt32() != MergeableFormatVersion) throw new FormatException("mergeableFormatVersion " + mv.GetInt32());\n                    break;')],
     f'{L}.T5'),
    ('M5', 'ignore gates met after features',
     [(S, 'if (tentative && (seen.Failure() != decided!.Failure() || seen.InfersAssertions != decided.InfersAssertions))', 'if (false)')], f'{L}.T5'),
    ('M6', 'build a feature from the fields met before its scenarios',
     [(S, 'if (!FeatureFields.Contains(member))', 'if (!FeatureFields.Contains(member) || batch.Scenarios.Count > 0)')], f'{L}.T6'),
    ('M7', 'keep the first of a repeated scenarios',
     [(S, '        batch.Reset();\n        if (window.Peek(ref reader) != JsonTokenType.StartArray)',
       '        if (batch.Scenarios.Count > 0) { window.SkipValue(ref reader); return; }\n        batch.Reset();\n        if (window.Peek(ref reader) != JsonTokenType.StartArray)')], f'{L}.T6'),
    ('M7b', 'keep the first of a repeated features',
     [(S, '                        features = ReadFeatures(window, ref reader, decided.InfersAssertions);',
       '                        { if (features.Count == 0) features = ReadFeatures(window, ref reader, decided.InfersAssertions); else window.SkipValue(ref reader); }')], f'{L}.T6'),
    ('M8', 'add background calls where they are met',
     [(S, '        var features = new List<Feature>();\n        foreach (var batch in batches)', '        all.Absorb(background);\n        var features = new List<Feature>();\n        foreach (var batch in batches)'),
      (S, '        all.Absorb(background);\n\n        return new MergeableReport', '\n        return new MergeableReport')], f'{L}.T6'),
    ('M9', "stop at the root's end", [(S, '        ReadToEnd(window, ref reader);\n\n        if (!seen.SawFeatures)', '\n        if (!seen.SawFeatures)')], f'{L}.T7b'),
    ('M10', 'treat the end of the stream inside a value as the end',
     [(W, '        if (!Read(ref reader))\n            throw new JsonException("The report ends inside a value.");', '        if (!Read(ref reader))\n            return;')], f'{L}.T7_'),
    ('M11', 'read UTF-16 as UTF-8', [(R, 'return Utf8TextStreams.FromMarkedText(file);', 'return Utf8TextStreams.Sanitize(file);')], f'{L}.T8_'),
    ('M12', 'drop the replacement pass', [(R, 'return Utf8TextStreams.Sanitize(content.Stream);', 'return content.Stream;')], f'{L}.T8b|{L}.T8_'),
    ('M13', 'replace a lone surrogate instead of throwing', [(U, 'throwOnInvalidBytes: true', 'throwOnInvalidBytes: false')], f'{L}.T8c'),
    ('M14', 'write the plain file unindented',
     [(G, 'JsonSerializer.Serialize(destination, model, TestRunReportJsonOptions);', 'JsonSerializer.Serialize(destination, model, CompactReportJsonOptions);')], f'{O}.T10'),
    ('M15', 'no out-of-memory catch around reading, merging and rendering',
     [(C, OOM_CATCH + '        catch (FormatException ex)', '        catch (FormatException ex)')], f'{O}.T11'),
    ('M15b', 'no out-of-memory catch around the data file (rethrown)',
     [(C, OOM_CATCH + '        if (dataFile is null)', OOM_RETHROW + '        if (dataFile is null)')], f'{O}.T11'),
    ('M15c', 'no out-of-memory catch around the files beside',
     [(C, OOM_CATCH + '        catch (Exception ex)', '        catch (Exception ex)')], f'{O}.T11'),
    ('M17', 'MergeFiles does not name an element of the wrong kind',
     [(N, 'or InvalidOperationException or Kronikol.Compression.ReportDecodeException', 'or Kronikol.Compression.ReportDecodeException')],
     f'{L}.A_feature_or_scenario'),
    ('M18', "no cap on the scanner's window", [(Q, 'if (buffer.Length >= cap)', 'if (false)')], 'ScannerWindowCapTests'),
    ('M19', 'no second pass when a gate key met after features changes the answer',
     [(S, 'return first.Report ?? Walk(open, first.Restart).Report!;', 'return first.Report ?? throw new FormatException("restart");')], f'{L}.T5'),
    ('M20', 'no prescan for a gate key not met before features',
     [(S, 'decided = known ?? (seen.Complete ? seen.Copy() : Prescan(open));', 'decided = known ?? seen.Copy();')], f'{L}.T5'),
    ('M21', "a value's error thrown at once rather than held", [(S, '                Held = exception;\n', '                throw;\n')], f'{L}.T6|{L}.T5'),
    ('M22', 'Parse without the throwing encoder',
     [(R, 'public static MergeableReport Parse(string json) => Read(() => Utf8TextStreams.Encode(new StringReader(json)));',
       'public static MergeableReport Parse(string json) => Read(() => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));')],
     f'{L}.T8c'),
]


def run(args, timeout):
    try:
        done = subprocess.run(args, cwd=WT, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=timeout)
        return done.returncode, done.stdout + done.stderr
    except subprocess.TimeoutExpired:
        return 'timeout', ''


def build():
    rc, out = run(['dotnet', 'build', 'src/Kronikol.Tool/Kronikol.Tool.csproj', '-f', 'net10.0', '-v', 'q', '-nologo'], 1200)
    if rc != 0:
        return False, out
    rc, out = run(['dotnet', 'build', 'tests/Kronikol.Tests/Kronikol.Tests.csproj', '-f', 'net10.0', '-p:BuildProjectReferences=false', '-v', 'q', '-nologo'], 1200)
    return rc == 0, out


with OUT.open('a', encoding='utf-8') as log:
    for mid, what, edits, flt in MUTANTS:
        if ONLY and mid not in ONLY:
            continue
        originals = {}
        start = time.time()
        try:
            for path, old, new in edits:
                p = WT / path
                text = originals.get(path) or p.read_text(encoding='utf-8')
                originals.setdefault(path, text)
                current = (WT / path).read_text(encoding='utf-8')
                n = current.count(old)
                if n != 1:
                    raise RuntimeError(f'{path}: expected 1 match, found {n}: {old[:60]!r}')
                with open(p, 'w', encoding='utf-8', newline='') as f:
                    f.write(current.replace(old, new))
            ok, out = build()
            if not ok:
                errors = [l for l in out.splitlines() if 'error CS' in l][:3]
                verdict = 'BUILD FAILED ' + ' | '.join(errors)
            else:
                rc, out = run(['dotnet', 'test', 'tests/Kronikol.Tests/Kronikol.Tests.csproj', '-f', 'net10.0', '--no-build', '--filter', flt,
                               '--logger', 'console;verbosity=normal', '-nologo'], 900)
                failed = sorted({l.strip().split(' [')[0] for l in out.splitlines() if l.strip().startswith('Failed Kronikol')})
                if rc == 'timeout':
                    verdict = 'CAUGHT (timeout)'
                elif rc != 0 and failed:
                    verdict = f'CAUGHT by {len(failed)}: ' + '; '.join(f.replace('Failed Kronikol.Tests.Reports.Merge.', '').replace('Failed Kronikol.Tests.', '')[:110] for f in failed[:4])
                elif rc != 0:
                    verdict = 'RED WITHOUT A FAILED FACT (rc=%s): ' % rc + ' '.join(out.splitlines()[-3:])
                else:
                    verdict = 'SURVIVED'
        except Exception as e:  # noqa: BLE001
            verdict = f'ERROR {e}'
        finally:
            for path, text in originals.items():
                with open(WT / path, 'w', encoding='utf-8', newline='') as f:
                    f.write(text)
        line = f'{mid}\t{what}\t{flt}\t{verdict}\t{time.time() - start:.0f}s'
        print(line, flush=True)
        log.write(line + '\n')
        log.flush()
    ok, _ = build()
    log.write(f'final rebuild of the unmutated tree: {"ok" if ok else "FAILED"}\n')
