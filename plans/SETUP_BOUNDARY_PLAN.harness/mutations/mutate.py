"""The mutants of plans/SETUP_BOUNDARY_PLAN.md section 5: each breaks one decision of the change, and the named facts have to catch it.

usage: python mutate.py <repository> <work dir> [M1 M7 ...]

One build holds them all: every mutant is compiled in, behind Mutant.Is("M7"), which reads the KRONIKOL_MUTANT environment variable, so the suites run
once per mutant with no build between. The repository's own files are never touched: the sources are copied to the work dir and changed there.
"""
import os
import pathlib
import re
import shutil
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

repo, work = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve()
only = set(sys.argv[3:])

STEPS, PIPE, DRAW = 'src/Kronikol/Tracking/StepCollector.cs', 'src/Kronikol/Ingestion/IngestPipeline.cs', 'src/Kronikol/PlantUml/PlantUmlCreator.cs'

# id: (what it breaks, file, the text as it is, the text with the mutant in it)
MUTANTS = {
    'M1': ("a boundary with no Given behind it no longer yields to a later StartAction()", STEPS,
           'if (startsAction && isFrame && afterSetup)', 'if (startsAction && isFrame && (afterSetup || Mutant.Is("M1")))'),
    'M2': ('any first Action step draws one, a Then too', STEPS,
           ': !state.ActedInFrame && string.Equals(phaseKeyword, "When", StringComparison.OrdinalIgnoreCase))', ': !state.ActedInFrame && Mutant.Is("M2") ? isFrame : Mutant.Is("M3") ? phaseKeyword == "When" : Mutant.Is("M4") ? string.Equals(phaseKeyword ?? keyword, "When", StringComparison.OrdinalIgnoreCase) : !state.ActedInFrame && string.Equals(phaseKeyword, "When", StringComparison.OrdinalIgnoreCase))'),
    'M3': ("LightBDD's upper case WHEN is not read", None, None, None),
    'M4': ("a step attribute's When first draws one too", None, None, None),
    'M5': ('none is drawn once an Action step has run: dropped', STEPS,
           'says == TestPhase.Action && !state.ActionStartDrawn && !state.ActionStepSeen', 'says == TestPhase.Action && !state.ActionStartDrawn && (!state.ActionStepSeen || Mutant.Is("M5"))'),
    'M6': ('the handler never notes an act', STEPS,
           'if (PhaseConfiguration.ResolvePhaseFromStepType(stepType) == TestPhase.Action)', 'if (!Mutant.Is("M6") && (Mutant.Is("M9") || PhaseConfiguration.ResolvePhaseFromStepType(stepType) == TestPhase.Action))'),
    'M7': ('a Then before any setup call is an act', STEPS,
           'state.ActedBeforeSetup |= !state.CallInSetupStep && !stepType.StartsWith("THEN", StringComparison.OrdinalIgnoreCase);',
           'state.ActedBeforeSetup |= (!state.CallInSetupStep || Mutant.Is("M20")) && (Mutant.Is("M7") || !stepType.StartsWith("THEN", StringComparison.OrdinalIgnoreCase));'),
    'M8': ('a Then after a setup call is no act', STEPS,
           'state.ActionStartDrawn |= state.CallInSetupStep;',
           'state.ActionStartDrawn |= (state.CallInSetupStep && !Mutant.Is("M20") && !(Mutant.Is("M8") && stepType.StartsWith("THEN", StringComparison.OrdinalIgnoreCase))) || (Mutant.Is("M22") && !stepType.StartsWith("THEN", StringComparison.OrdinalIgnoreCase));'),
    'M9': ("a word of the suite's own is an act", None, None, None),
    'M10': ('after an act the first call past setup no longer reads Action', STEPS,
            '''                state.ActionStartDrawn = true;
                TestPhaseContext.Current = TestPhase.Action;''', '''                if (!Mutant.Is("M21"))
                    state.ActionStartDrawn = true;
                if (!Mutant.Is("M10") || !state.ActedBeforeSetup)
                    TestPhaseContext.Current = TestPhase.Action;'''),
    'M11': ('ingest: from the steps, a boundary at the last Action step after a Setup one', PIPE,
            'firstAct.TryAdd(window.TestId, window.Start);', 'firstAct[window.TestId] = Mutant.Is("M11") || !firstAct.TryGetValue(window.TestId, out var earliest) ? window.Start : earliest;'),
    'M12': ("ingest: a Setup step after an act counts as one before the next", PIPE,
            'window.Phase == TestPhase.Setup && firstAct.ContainsKey(window.TestId))', 'window.Phase == TestPhase.Setup && firstAct.ContainsKey(window.TestId) && !(Mutant.Is("M12") && firstAct.Remove(window.TestId)))'),
    'M13': ("ingest: from the calls' phases, a boundary at a later act", PIPE,
            '''                        boundaries.Add((index, SetupBoundary(test.Key, record.Timestamp)));
                    setupSeen = false;
                    break;''', '''                        boundaries.Add((index, SetupBoundary(test.Key, record.Timestamp)));
                    if (Mutant.Is("M13") && !setupSeen)
                        continue;
                    setupSeen = Mutant.Is("M34") && setupSeen;
                    break;'''),
    'M14': ("ingest: the calls' phases are read past a Given that follows an act", PIPE,
            'if (MadeSince(record, late))', 'if (!Mutant.Is("M14") && (Mutant.Is("M15") ? record.Timestamp > late : Mutant.Is("M32") ? record.Timestamp >= late : MadeSince(record, late)))'),
    'M15': ('ingest: a call at the instant that Given began is still before it', None, None, None),
    'M16': ('ingest: that Given is the last one after an act, not the first', PIPE,
            'setupAfterAct.TryAdd(window.TestId, window.Start);', 'setupAfterAct[window.TestId] = Mutant.Is("M16") || !setupAfterAct.TryGetValue(window.TestId, out var first) ? window.Start : first;'),
    'M17': ('a call that is left out counts as a setup to box', DRAW,
            '!t.IsActionStart && !leftOut.Contains(i))', '!t.IsActionStart && (Mutant.Is("M17") || !leftOut.Contains(i)))'),
    'M18': ('the box is opened before it is known whether the call is drawn', DRAW,
            '            if (leftOut.Contains(traceIndex))\n', '''            if (Mutant.Is("M18") && hasSetupTraces && !builder.HasOpenPartition && !setupPartitionClosed)
                builder.OpenPartition(partitionLine);
            if (leftOut.Contains(traceIndex))
'''),
    'M19': ('the last setup call is one that is drawn, so the bar of a step whose call is left out falls outside', DRAW,
            '''            if (!t.IsOverrideStart && !t.IsOverrideEnd && !t.IsActionStart)
            {
                lastSetupTraceIndex = i;''', '''            if (!t.IsOverrideStart && !t.IsOverrideEnd && !t.IsActionStart && !(Mutant.Is("M19") && leftOut.Contains(i)))
            {
                lastSetupTraceIndex = i;'''),
    'M20': ("an act over another client after a setup call stops the handler's path alone, and not a step attribute", None, None, None),
    'M21': ("nor does an act over the setup's own client, where a When came before the setup", None, None, None),
    'M22': ("a When the last test left behind takes a step attribute's boundary", None, None, None),
    'M23': ("a step attribute's act inside a framework's step with no word is not noted", STEPS,
            'state.ActedInFrame |= says == TestPhase.Action && LastOpenFrame(state) is not null;', 'state.ActedInFrame |= says == TestPhase.Action && (Mutant.Is("M24") || LastOpenFrame(state) is not null) && !Mutant.Is("M23");'),
    'M24': ("a hook's counts as one too", None, None, None),
    'M25': ("ingest: a call its capturer did not phase is never an act", PIPE,
            'phase == TestPhase.Action || MadeSince(record, act))', 'phase == TestPhase.Action || (!Mutant.Is("M25") && (Mutant.Is("M27") ? act is not null : Mutant.Is("M26") ? record.Timestamp >= act : MadeSince(record, act))))'),
    'M26': ("ingest: its whole millisecond is compared with a finer step's start as it is", None, None, None),
    'M27': ("ingest: one made before the first act is an act too", None, None, None),
    'M28': ('an answer is drawn as its own variant says', DRAW,
            'else if (calls.TryGetValue(trace.RequestResponseId, out var callSkipped))\n                skip = callSkipped;',
            'else if (!Mutant.Is("M28") && calls.TryGetValue(trace.RequestResponseId, out var callSkipped))\n                skip = callSkipped || (Mutant.Is("M29") && skip);'),
    'M29': ('an answer its own variant leaves out is left out though its call is drawn', None, None, None),
    'M30': ('a boundary another replaced still ends a run of identical calls', DRAW,
            '!t.IsActionStart || i == boundary)', '!t.IsActionStart || i == boundary || Mutant.Is("M30"))'),
    'M31': ('a call after the boundary is left out by the setup variant', DRAW,
            '(i > actionStartIndex ? trace.ActionVariant : trace.SetupVariant) is { Skip: true };', '(i > actionStartIndex && !Mutant.Is("M31") ? trace.ActionVariant : trace.SetupVariant) is { Skip: true };'),
    'M32': ("ingest: a later Given's own call, written in whole milliseconds, is compared with its finer start as it is", None, None, None),
    'M33': ('ingest: an act none of whose calls were captured takes the boundary away', PIPE,
            'if (setupSeen && late is { } end)', 'if (setupSeen && !Mutant.Is("M33") && late is { } end)'),
    'M34': ('ingest: and adds one where an act has placed one', None, None, None),
}

SWITCH = '''namespace Kronikol;

/// <summary>Which mutant runs: mutate.py's own, in no release.</summary>
internal static class Mutant
{
    private static readonly string? Running = System.Environment.GetEnvironmentVariable("KRONIKOL_MUTANT");
    public static bool Is(string id) => Running == id;
}
'''

INGEST = ['Ingestion.IngestSetupBoundaryTests']
OTHERS = ['Tracking.StepBoundaryTests', 'Tracking.StepBoundaryHandlerTests', 'PlantUml.StepBoundaryDiagramTests', 'ReqNRoll.StepPhaseHooksTests',
          'BDDfy.BDDfyStepPhaseTests', 'Tracking.StepPhaseTests', 'Tracking.TestTrackingMessageHandlerTests']


def prepare():
    tree, mutated = work / 'tree', {m[1] for m in MUTANTS.values() if m[1]}
    # Tracked files and the change under test, with no build output. A second run copies what changed since the first, so the build is a short one.
    names = subprocess.run(['git', 'ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', '.', ':!plans', ':!examples', ':!docs'],
                           cwd=repo, capture_output=True, check=True).stdout.decode().split('\0')
    for name in filter(None, names):
        source, target = repo / name, tree / name
        if name in mutated or not source.is_file():
            continue
        if target.is_file() and target.stat().st_mtime >= source.stat().st_mtime and target.stat().st_size == source.stat().st_size:
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
    for path in mutated:
        text = (repo / path).read_bytes().decode('utf-8')
        for _, file, old, new in MUTANTS.values():
            if file == path:
                assert text.count(old) == 1, (path, text.count(old), old)
                text = text.replace(old, new)
        (tree / path).write_bytes(text.encode('utf-8'))
    (tree / 'src/Kronikol/Mutant.cs').write_bytes(SWITCH.encode('utf-8'))
    subprocess.run(['dotnet', 'build', 'tests/Kronikol.Tests/Kronikol.Tests.csproj', '-c', 'Debug', '-p:UseSharedCompilation=false', '-nodeReuse:false',
                    '-v:q', '-clp:ErrorsOnly'], cwd=tree, check=True)
    return tree / 'tests/Kronikol.Tests/bin/Debug/net10.0'


def run(out, mutant, classes):
    env = dict(os.environ, KRONIKOL_MUTANT=mutant, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off')
    args = [str(out / 'Kronikol.Tests.exe')] + [a for c in classes for a in ('-class', f'Kronikol.Tests.{c}')] + ['-maxThreads', '2']
    log = subprocess.run(args, cwd=out, env=env, capture_output=True).stdout.decode('utf-8', 'replace')
    failed = sorted({re.sub(r'\(.*', '', m).split('.')[-1] for m in re.findall(r'^\s*(Kronikol\.Tests\.\S+?.*) \[FAIL\]', log, re.M)})
    total = re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', log)
    return [int(n) for n in total.groups()] if total else None, failed


def judge(out, mutant):
    """The classes that pin the file the mutant is in, and the others only where those let it live. With no mutant, all of them."""
    file = MUTANTS[mutant][1] if mutant != 'none' else None
    if mutant != 'none' and file is None:
        file = next(f for i, (_, f, _, new) in MUTANTS.items() if new and f'Mutant.Is("{mutant}")' in new)
    first, rest = (INGEST, OTHERS) if file == PIPE else (OTHERS, INGEST)
    total, failed = run(out, mutant, first)
    if total and total[2] == 0:
        more, also = run(out, mutant, rest)
        total, failed = [a + b for a, b in zip(total, more)] if more else None, failed + also
    return total, failed


output = prepare()
chosen = ['none'] + [m for m in MUTANTS if not only or m in only]
with ThreadPoolExecutor(4) as pool:
    results = dict(zip(chosen, pool.map(lambda m: judge(output, m), chosen)))
caught = 0
for mutant in chosen:
    counts, failed = results[mutant]
    total, errors, failures = counts or ('no', '?', '?')
    what = 'no mutant' if mutant == 'none' else MUTANTS[mutant][0]
    verdict = 'BROKEN' if counts is None or (mutant == 'none' and failures) else 'CLEAN' if mutant == 'none' else 'CAUGHT' if failures else 'SURVIVED'
    caught += verdict == 'CAUGHT'
    print(f'{mutant:<5} {verdict:<9} {total} run, {failures} failed  {what}')
    for name in failed:
        print(f'        {name}')
print(f'{caught} of {len(chosen) - 1} caught')
