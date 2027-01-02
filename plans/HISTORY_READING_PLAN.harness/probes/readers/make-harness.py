# Turns the issue's fixture and its driver into one class of the probe, so every case runs in one process.
import os,re
S=os.environ['S']+'/'
src=open(os.environ['R']+'/plans/CALLS_AND_EVENTS_PLAN.harness/probes/merge-round-trip-fixture.cs',encoding='utf-8').read()
src=re.sub(r'^#:.*\n','',src,flags=re.M)
usings=re.findall(r'^using [^;(]+;\n',src,flags=re.M)
src=re.sub(r'^using [^;(]+;\n','',src,flags=re.M)
head,rest=src.split('if (args[0] == "read")\n    return Read(args[1], args[2], args[3..]);\n',1)
body,tail=rest.split('var featuresOut = rows.ToArray();',1)
end,helpers=tail.split('return 0;\n',1)
helpers=helpers.split('// ----',1)[1].split('\n',1)[1]
helpers,answers=helpers.split('sealed class Answers',1)
body=body.replace('at = DateTimeOffset.UtcNow','at = World.Clock()')
end=end.replace('DateTime.UtcNow','World.Clock().UtcDateTime')
# the tool is referenced here, so its internals are called and not reflected over
helpers=re.sub(r'    // The tool\'s own code path\..*?var read = HistoryLedgerReader',"""    var mergedVerdicts = ReadHistory(ledgerPath, merged);
    var read = HistoryLedgerReader""",helpers,flags=re.S)
helpers=re.sub(r'    var tuple = runOf\.Invoke.*?GetValue\(tuple\)!;\n    var mergedRun[^\n]*\n',"    var (mergedRoster, mergedRun) = RunOf(merged, ledger);\n",helpers,flags=re.S)
# each fragment is folded from where it was found, as record folds it (#246's order reads the place)
assert helpers.count('return HistoryFold.Attempts(attempts);')==1
helpers=helpers.replace('return HistoryFold.Attempts(attempts);','return FoundAt(HistoryFold.Attempts(attempts), f);')
helpers=helpers.replace('static int Read(string ledgerPath, string toolDll, string[] folders)','public static int Read(string ledgerPath, string[] folders)')
out=''.join(sorted(set(usings+['using Kronikol.Tool;\n'])))+'''
namespace Probe;

static partial class Fixture
{
public static async Task<int> Run(string[] args)
{
'''+body.replace('var (caseName, folder, ledger, runNumber) = (args[1], args[2], args[3], int.Parse(args[4]));','var (caseName, folder, ledger, runNumber) = (args[1], args[2], args[3], int.Parse(args[4]));\n    World.Fresh(folder);')+'var featuresOut = rows.ToArray();'+end+'return 0;\n}\n'+helpers+'''}

sealed class Answers'''+answers
open(S+'probe-src/Harness.g.cs','w',encoding='utf-8',newline='\n').write(out)
