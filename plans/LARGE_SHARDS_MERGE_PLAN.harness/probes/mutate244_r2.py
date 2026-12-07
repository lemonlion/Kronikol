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

P = 'src/Kronikol/Reports/CompressedPage.cs'
X = 'src/Kronikol/Reports/report-export-function.js'
F = 'InternalFlowMapPiecesTests|CompressedPageTests'
MUTANTS = [
    ('R2M1', 'never carry the map in the pieces', [(P, 'if (Encoding.UTF8.GetByteCount(map) > (PieceBytesOverride.Value ?? PieceBytes))', 'if (false)')], F),
    ('R2M2', 'always carry the map in the pieces', [(P, 'if (Encoding.UTF8.GetByteCount(map) > (PieceBytesOverride.Value ?? PieceBytes))', 'if (true)')], F),
    ('R2M3', 'the plain page ignores the token', [(P, 'var gzipped = IsToken(z) ? InternalFlowHtmlGenerator.CompressToBase64(diagram(int.Parse(z.AsSpan(1), CultureInfo.InvariantCulture))) : Gzipped(z);', 'var gzipped = Gzipped(z);')], F),
    ('R2M4', 'writing a plain page back loses the map source', [(P, 'return (Raw(page, sources), sources);', 'return (Raw(page, new List<string>(sources)), sources);')], F),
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
