"""R1's deliberate breaks (plans/HISTORY_READING_PLAN.md 10.1), for breaks-build.py and breaks-run.py: M = [(name, classes, [(file, kind, old, new)])], and HINTS, the facts to try first."""
M = [
 ('verdict-by-a-skip', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', 'IsVerdict(Result) && !IsVerdict(later.Result)',
   'false'),
 ]),
 ('a-pass-is-a-try', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', '(IsFailure(earlierResult) ? 0 : 1)',
   '0'),
 ]),
 ('the-first-verdict', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 's', '(Process, Position, Result, RanAgain) = (process, position, later.Result, later.RanAgain);',
   ''),
 ]),
 ('bypassed-is-none', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'IsFailure(result) || result is HistoryFormat.Passed or HistoryFormat.Bypassed;',
   'IsFailure(result) || result is HistoryFormat.Passed || result == HistoryFormat.Bypassed && !{M};'),
 ]),
 ('tests-not-compared', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', 'held[h].Tests.Contains(test)',
   'false'),
 ]),
 ('any-of-the-alike', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', 'open.OrderBy(h => Unlike(held[h].Result, again[a].Result)).First()',
   'open[0]'),
 ]),
 ('ids-hold-by-none', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', '.GroupBy(test => test).Any(test => test.Skip(1).Any());',
   '.GroupBy(test => test).Any(test => !{M} && test.Skip(1).Any());'),
 ]),
 ('one-and-one-are-one', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', '!idsHold || again[0].Test is not { } one || held[0].Tests.Count == 0 || held[0].Tests.Contains(one)',
   'true'),
 ]),
 ('ids-of-no-test', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'ran.Where(r => r.Result != HistoryFormat.NotATest && r.Test is not null)',
   'ran.Where(r => ({M} || r.Result != HistoryFormat.NotATest) && r.Test is not null)'),
 ]),
 ('no-tests-paired', 'RunProcessesTests MergePutsProcessesBackTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'Where(i => ran[i].Result != HistoryFormat.NotATest).ToLookup(',
   'Where(i => {M} || ran[i].Result != HistoryFormat.NotATest).ToLookup('),
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'Where(h => held[h].Result != HistoryFormat.NotATest && !held[h].IsAnothers',
   'Where(h => ({M} || held[h].Result != HistoryFormat.NotATest) && !held[h].IsAnothers'),
 ]),
 ('ran-again-unheard', 'RunProcessesTests MergePutsProcessesBackTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', 'row.RanAgain != true',
   'true'),
 ]),
 ('settled-unheard', 'MergePutsProcessesBackTests RunProcessesTests EarlierProcessTests RecordOfProcessesTests ProcessesToldApartTests ProcessesThatDiedTests ImportOfProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', 'row.RanAgain == false',
   'false'),
 ]),
 ('a-skip-of-its-own', 'MergePutsProcessesBackTests RunProcessesTests EarlierProcessTests RecordOfProcessesTests ProcessesToldApartTests ProcessesThatDiedTests ImportOfProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'open = [.. alike.Where(h => !taken.Contains(h))];',
   'open = [.. ({M} ? (IEnumerable<int>)open : alike).Where(h => !taken.Contains(h))];'),
 ]),
 ('error-forgotten', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'if (IsFailure(Result))\n                Failure',
   'if (!{M} && IsFailure(Result))\n                Failure'),
 ]),
 ('ids-tell-nothing-apart', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'if (idsHold || pairs.Any(p => p is not null))',
   'if (!{M} && (idsHold || pairs.Any(p => p is not null)))'),
 ]),
 ('an-unknown-id-is-another', 'RunProcessesTests ProcessesToldApartTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'r', 'Settle([.. heldLeft.Where(h => held[h].Tests.Count == 0)], ',
   'Settle([.. heldLeft.Where(h => held[h].Tests.Count == 0 && !{M})], '),
 ]),
 ('tests-of-the-first-alone', 'RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 's', '_tests.Add(test);',
   ''),
 ]),
 ('one-rule-for-all', 'RunProcessesTests', [
  ('src/Kronikol/History/HistoryLedgerWriter.cs', 'r', ': Reaches(run) ? HistoryBridges.CellUnder(run, foldRule, i, lines[n]) : none;',
   ': Reaches(run) ? HistoryBridges.CellUnder(run, foldRule, i, lines[n]) : {M} ? new HistoryBridges.Cell(run.ShapeSetAt(i), run.ShapeOrderedAt(i), lines[n]) : none;'),
 ]),
 ('the-first-ones-rule', 'RunProcessesTests', [
  ('src/Kronikol/History/HistoryLedgerWriter.cs', 'r', '?? HistoryBridges.WidestRule(rows.Select(row => oldestFirst[row.Process].Run));',
   '?? ({M} ? HistoryBridge.RuleOf(oldestFirst[0].Run) : HistoryBridges.WidestRule(rows.Select(row => oldestFirst[row.Process].Run)));'),
 ]),
 ('threshold-lost', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/HistoryLedgerWriter.cs', 'r', 'FirstOrDefault(threshold => threshold is not null)',
   'FirstOrDefault(threshold => threshold is not null && !{M})'),
 ]),
 ('calls-of-none', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/HistoryModel.cs', 'e', 'ShapeSetAt(position) is not ""',
   'true'),
 ]),
 ('unknown-calls-are-none', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/History/HistoryRunBuilder.cs', 'e', 'scenario.CallsUnknown ? ("", "", 0) : InteractionShape.Fingerprint(scenarioCalls)',
   'InteractionShape.Fingerprint(scenarioCalls)'),
 ]),
 ('a-blank-bridged', 'RunProcessesTests MergePutsProcessesBackTests HistoryPatternBridgeTests HistoryBridgeTests', [
  ('src/Kronikol/History/HistoryBridges.cs', 'e', 'ownSet[i].Length == 0',
   'false'),
 ]),
 ('hash-unread', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'Agree(ResultsHash, other.ResultsHash)',
   'true'),
 ]),
 ('hash-of-the-ids-alone', 'RunProcessesTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'test.Failed ? "F" : "-"',
   '"-"'),
 ]),
 ('hash-in-the-order-given', 'RunProcessesTests ProcessesToldApartTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', '+ test.StableId).Order(StringComparer.Ordinal)',
   '+ test.StableId).OrderBy(id => {M} ? "" : id, StringComparer.Ordinal)'),
 ]),
 ('hash-of-what-is-no-test', 'MergePutsProcessesBackTests RecordOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'f.Scenarios.Where(s => !s.NotATest)',
   'f.Scenarios.Where(s => {M} || !s.NotATest)'),
 ]),
 ('hosts-are-one', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'HistoryHost.IsOne(Host, other.Host)',
   'true'),
 ]),
 ('any-second', 'MergePutsProcessesBackTests RunProcessesTests EarlierProcessTests RecordOfProcessesTests ProcessesToldApartTests ProcessesThatDiedTests ImportOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'At == other.At',
   'true'),
 ]),
 ('kept-before-top', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'if (_folders.Find(folder => folder.Mark.IsOne(mark)) is { } onTop)',
   'if (!{M} && _folders.Find(folder => folder.Mark.IsOne(mark)) is { } onTop)'),
 ]),
 ('named-by-each', 'RunProcessesTests MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'Of(holder) is not { } its\n        ||',
   '{M} || Of(holder) is not { } its\n        ||'),
 ]),
 ('a-host-is-any', 'MergePutsProcessesBackTests RecordOfProcessesTests', [
  ('src/Kronikol/History/HistoryHost.cs', 'e', 'a.Zip(b).All(parts => string.Equals(parts.First, parts.Second, StringComparison.Ordinal))',
   'true'),
 ]),
 ('no-day', 'EarlierProcessTests RecordOfProcessesTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', '(one - other).Duration() <= OneRun',
   'true'),
 ]),
 ('any-run-before', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', '!string.Equals(last.Run, run, StringComparison.Ordinal)',
   'false'),
 ]),
 ('a-list-of-its-own', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'last.EarlierProcesses.Append(last.Itself())',
   'last.EarlierProcesses.Where(_ => !{M}).Append(last.Itself())'),
 ]),
 ('a-folder-that-is-gone', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'process with { Directory = FolderOf(process) }',
   'process with { Directory = FolderOf(process) ?? ({M} ? process.Directory : null) }'),
 ]),
 ('a-folder-by-the-clock', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'r.Manifest.Process == process.Number && IsIt(r)',
   '({M} || r.Manifest.Process == process.Number) && IsIt(r)'),
 ]),
 ('ran-again-unsaid', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'RanAgain(f) ? f with { RanAgainBy = number } : f',
   'RanAgain(f) && !{M} ? f with { RanAgainBy = number } : f'),
 ]),
 ('again-by-another-report', 'EarlierProcessTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'string.Equals(Report, report, StringComparison.Ordinal)',
   'true'),
 ]),
 ('again-by-another-host', 'MergePutsProcessesBackTests RunProcessesTests EarlierProcessTests RecordOfProcessesTests ProcessesToldApartTests ProcessesThatDiedTests ImportOfProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'HistoryHost.IsOne(Host, host)',
   'true'),
 ]),
 ('a-skip-ran-it-again', 'EarlierProcessTests RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'goesTo[i] is { } at && RunProcesses.IsVerdict(held[at].Ran.Result) && !RunProcesses.IsVerdict(ran[i].Result)',
   'false'),
 ]),
 ('a-skip-is-handed-on', 'EarlierProcessTests RunProcessesTests ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'process.Tests.Where((_, i) => !IsLeftAsItWas(i))',
   'process.Tests.Where((_, i) => {M} || !IsLeftAsItWas(i))'),
 ]),
 ('ids-hold-unsaid', 'RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'TestIdsHold = idsHold\n',
   'TestIdsHold = idsHold && !{M}\n'),
 ]),
 ('ids-hold-not-written', 'RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (p.TestIdsHold)',
   'if (p.TestIdsHold && !{M})'),
 ]),
 ('ids-hold-unheard-by-a-merge', 'RunProcessesTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'processes.Any(p => p.Named?.TestIdsHold == true)',
   'false'),
 ]),
 ('ids-hold-unheard-by-record', 'RunProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'e', 'processes.Any(process => process.Named?.TestIdsHold == true)',
   'false'),
 ]),
 ('a-guess-is-kept', 'RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (idsHold && !known)',
   'if (idsHold && !known && !{M})'),
 ]),
 ('a-guess-is-half-kept', 'RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', '[.. Left, .. Failures.Where(IsGivenBack)',
   '[.. Left, .. Failures.Where(f => !{M} && IsGivenBack(f))'),
 ]),
 ('evidence-of-what-stands', 'RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', '.Concat(processes[p].Failures.Select(f => (f.StableId, f.Test)))',
   '.Concat(processes[p].Failures.Where(_ => !{M}).Select(f => (f.StableId, f.Test)))'),
 ]),
 ('whole-errors', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'FailureText.Truncate(f.Error, ErrorLimit)',
   'f.Error'),
 ]),
 ('every-error', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'n >= MaxErrors',
   'false'),
 ]),
 ('a-hundred-failures', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', '.ThenBy(f => f.Name, StringComparer.Ordinal)\n',
   '.ThenBy(f => f.Name, StringComparer.Ordinal).Take({M} ? 100 : int.MaxValue)\n'),
 ]),
 ('no-suite-unsaid', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (p.Suite != suite) json["suite"]',
   'if (p.Suite != suite && (!{M} || p.Suite is not null)) json["suite"]'),
 ]),
 ('scenarios-in-every-file', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (ids && p.Left is { } left)',
   'if ((ids || {M}) && p.Left is { } left)'),
 ]),
 ('skipped-are-passed', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'PassedAlone = Left.Count(ran => RunProcesses.IsVerdict(ran.Result) &&',
   'PassedAlone = Left.Count(ran => ({M} || RunProcesses.IsVerdict(ran.Result)) &&'),
 ]),
 ('failed-are-passed', 'EarlierProcessTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', '&& !RunProcesses.IsFailure(ran.Result)),',
   '&& ({M} || !RunProcesses.IsFailure(ran.Result))),'),
 ]),
 ('skipped-unsaid', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (p.SkippedAlone > 0)',
   'if (p.SkippedAlone > 0 && !{M})'),
 ]),
 ('unknown-is-whole', 'MergePutsProcessesBackTests RunProcessesTests EarlierProcessTests RecordOfProcessesTests ProcessesToldApartTests ProcessesThatDiedTests ImportOfProcessesTests RunIdentityTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'PassedAlone is null or > 0',
   'PassedAlone is > 0'),
 ]),
 ('numbers-stand-still', 'ProcessesToldApartTests EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'before.Count == 0 ? 1 : before[^1].Number + 1',
   'before.Count == 0 || {M} ? 1 : before[^1].Number + 1'),
 ]),
 ('a-line-for-each-member', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'when writer.Options.Indented &&',
   'when writer.Options.Indented && !{M} &&'),
 ]),
 ('error-text-in-the-fragment', 'EarlierProcessTests', [
  ('src/Kronikol/History/HistoryRunContext.cs', 'r', 'HostErrorKeys ? null : HistoryRunBuilder.HashedErrorKey',
   'HostErrorKeys || {M} ? null : HistoryRunBuilder.HashedErrorKey'),
 ]),
 ('report-in-every-fragment', 'EarlierProcessTests', [
  ('src/Kronikol/History/HistoryRunContext.cs', 'e', 'says ? ReportName : null',
   'ReportName'),
 ]),
 ('every-id-shared', 'EarlierProcessTests', [
  ('src/Kronikol/History/HistoryRunBuilder.cs', 'e', '!string.IsNullOrWhiteSpace(hostRunId) || CiRunId(ci) is not null',
   'true'),
 ]),
 ('every-report-in-the-data', 'EarlierProcessTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/ReportGenerator.cs', 'r', 'earlierProcesses.Where(p => p.Wrote(',
   'earlierProcesses.Where(p => {M} || p.Wrote('),
 ]),
 ('nobody-before', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', '(before, processId) = (claim.Before(request), claim.ProcessId);',
   '(before, processId) = ({M} ? (IReadOnlyList<EarlierProcess>)[] : claim.Before(request), claim.ProcessId);'),
 ]),
 ('forgotten-by-the-second-report', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', '(before, processId, drawnAs) = (claim.Before(request),',
   '(before, processId, drawnAs) = ({M} ? (IReadOnlyList<EarlierProcess>)[] : claim.Before(request),'),
 ]),
 ('read-before-the-staged', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'if (keeps)\n                            PublishWhatWasStagedWhole(runs);',
   'if (keeps && !{M})\n                            PublishWhatWasStagedWhole(runs);'),
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'outcome = Rotate(request, runs, onTop);',
   'if ({M}) PublishWhatWasStagedWhole(runs);\n                        outcome = Rotate(request, runs, onTop);'),
 ]),
 ('not-the-kept-one', 'EarlierProcessTests ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'RetainedRuns(directory).Where(run => OfThisRun(run.Manifest)).ToList();',
   'RetainedRuns(directory).Where(run => !{M} && OfThisRun(run.Manifest)).ToList();'),
 ]),
 ('the-newest-by-the-clock', 'ProcessesThatDiedTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', '.MaxBy(its => its.Process);',
   '.MaxBy(its => {M} ? its.At.ToUnixTimeSeconds() : (long?)its.Process);'),
 ]),
 ('not-its-fragment', 'ProcessesThatDiedTests EarlierProcessTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'var (byFragment, byReport) = (ByItsFragment(directory)',
   'var (byFragment, byReport) = ({M} ? null : ByItsFragment(directory)'),
 ]),
 ('not-its-report', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', ', ByItsReport());',
   ', {M} ? null : ByItsReport());'),
 ]),
 ('the-fragments-report-unread', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'e', 'process.Report is not null',
   'false'),
 ]),
 ('a-fragment-of-no-report', 'ProcessesThatDiedTests EarlierProcessTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', ': process with { Report = ReportIn(folder, request) }',
   ': {M} ? process : process with { Report = ReportIn(folder, request) }'),
 ]),
 ('kept-without-its-manifest', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'if (onTop is not null)',
   'if (onTop is not null && !{M})'),
 ]),
 ('an-older-ones-fragment', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'if (its.Ran is null && its.Files',
   'if (!{M} && its.Ran is null && its.Files'),
 ]),
 ('kept-of-any-run', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'manifest.Run != run',
   'false'),
 ]),
 ('kept-of-any-name', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'Path.Combine(folder, name + extension)',
   'Path.Combine(folder, ({M} ? "TestRunReport" : name) + extension)'),
 ]),
 ('a-suite-beneath', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'ProcessMark.Of(run, named, host), (named.Suite,',
   'ProcessMark.Of(run, named, host), ({M} ? top.Suite : named.Suite,'),
 ]),
 ('a-host-beneath', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', ' named.Host));',
   ' {M} ? null : named.Host));'),
 ]),
 ('at-the-end', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'f.Scenarios.OrderBy(s => s.FirstRanAt)',
   'f.Scenarios.OrderBy(s => {M} ? 0 : s.FirstRanAt)'),
 ]),
 ('counted-twice', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'if (processes.IsElsewhere(mark, given) ||',
   'if (!{M} && processes.IsElsewhere(mark, given) ||'),
 ]),
 ('written-twice', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', '!processes.SpeaksFor(mark, given)',
   'false'),
 ]),
 ('unreadable-is-whole', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'if (one.Mark is { } unreadable)',
   'if (!{M} && one.Mark is { } unreadable)'),
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'when (IsUnreadable(exception)) { processes.Remove(one.Mark!, given[i]); }',
   'when (IsUnreadable(exception)) { if (!{M}) processes.Remove(one.Mark!, given[i]); }'),
 ]),
 ('nothing-said', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 's', 'said.Add($"{given.Path}: {missing}");',
   ''),
 ]),
 ('always-said', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'if (parts.Count == 0)\n            return null;',
   'if (parts.Count == 0 && !{M})\n            return null;'),
 ]),
 ('kept-read-twice', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'copyOf[i] is null && !beneath.Contains(Path.GetFullPath(given[i].Path))).ToList();',
   'copyOf[i] is null && ({M} || !beneath.Contains(Path.GetFullPath(given[i].Path)))).ToList();'),
 ]),
 ('beneath-on-any-day', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'known.TryGetValue(file, out var report) && IsOfTheRun(report, homes[i].Run!, given[i])',
   'known.ContainsKey(file)'),
 ]),
 ('kept-after-it', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', '&& !IsBefore(manifest, folder))',
   '&& !{M} && !IsBefore(manifest, folder))'),
 ]),
 ('before-by-the-clock', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'manifest?.Process is { } theirs && number is { } ours ?',
   '!{M} && manifest?.Process is { } theirs && number is { } ours ?'),
 ]),
 ('a-whole-run', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'before.Where(p => p.From is null && p.Named!.RanAlone)',
   'before.Where(p => !{M} && p.From is null && p.Named!.RanAlone)'),
 ]),
 ('put-back-beside-the-whole', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'return dropped.Count == 0 ? report :',
   'return {M} || dropped.Count == 0 ? report :'),
 ]),
 ('nothing-to-put-together', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'g.Report.EarlierProcesses.Count == 0 && !g.Report.Features.Any(f => f.Scenarios.Any(s => s.CallsUnknown))',
   'g.Report.EarlierProcesses.Count == 0 && ({M} || !g.Report.Features.Any(f => f.Scenarios.Any(s => s.CallsUnknown)))'),
 ]),
 ('a-kept-report-of-another-run', 'MergePutsProcessesBackTests EarlierProcessTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', '(kept.RunIds.Count == 0 || kept.RunIds.Contains(run, StringComparer.Ordinal))',
   '({M} || kept.RunIds.Count == 0 || kept.RunIds.Contains(run, StringComparer.Ordinal))'),
 ]),
 ('began-with-the-last', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'processes.Min(p => p.Report.StartTime)',
   'top.StartTime'),
 ]),
 ('tries-lost', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'row.Attempt ?? scenario.Attempt',
   'scenario.Attempt'),
 ]),
 ('any-folder-called-runs', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', '&& HistoryRunId.Names(Path.GetFileName(folder), run) && Path.GetDirectoryName(runs)',
   '&& ({M} || HistoryRunId.Names(Path.GetFileName(folder), run)) && Path.GetDirectoryName(runs)'),
 ]),
 ('an-older-report-unnamed', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'foreach (var (kept, report, mark) in left.OrderBy(',
   'foreach (var (kept, report, mark) in left.Where(_ => !{M}).OrderBy('),
 ]),
 ('put-back-without-its-id', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'WrittenStableId = failure.StableId,',
   'WrittenStableId = {M} ? null : failure.StableId,'),
 ]),
 ('put-back-as-if-whole', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'CallsUnknown = true,',
   'CallsUnknown = !{M},'),
 ]),
 ('marks-overrule', 'RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'ranAgain && allAreHere ? null : ranAgain',
   'ranAgain'),
 ]),
 ('marks-unread', 'MergePutsProcessesBackTests RunProcessesTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'process.Named?.RanAgain(rows, allAreHere)',
   'null'),
 ]),
 ('copies-put-together-twice', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'copyOf[copy] = left[n];',
   'copyOf[copy] = {M} ? null : left[n];'),
 ]),
 ('the-first-copy-given', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'alike.OrderByDescending(i => kept[i].Count).ToList()',
   'alike.OrderByDescending(i => {M} ? 0 : kept[i].Count).ToList()'),
 ]),
 ('like-is-a-copy-given', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'Ran(given[i].Report).SequenceEqual(Ran(given[left[n]].Report))',
   'true'),
 ]),
 ('copies-dropped-unsaid', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'reports.GetValueOrDefault(copyOf[i] ?? i) ?? []',
   'reports.GetValueOrDefault({M} ? i : copyOf[i] ?? i) ?? []'),
 ]),
 ('all-held-at-once', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'isGiven ? report : later.Lightened(report)',
   'isGiven || {M} ? report : later.Lightened(report)'),
 ]),
 ('stands-without-its-steps', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'scenarios[n][row.Position].Scenario.IsLightened) ? process with',
   'scenarios[n][row.Position].Scenario.IsLightened) && !{M} ? process with'),
 ]),
 ('light-by-the-id-alone', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', '(alike.Count() <= later.Rows || later.Tests',
   '({M} || alike.Count() <= later.Rows || later.Tests'),
 ]),
 ('oldest-first', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'kept.OrderByDescending(one => one.Number ?? 0).ThenByDescending(one => one.Mark?.At)',
   '({M} ? kept.OrderBy(one => one.Number ?? 0) : kept.OrderByDescending(one => one.Number ?? 0)).ThenByDescending(one => one.Mark?.At)'),
 ]),
 ('copies-among-processes', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'MergeableReportMerger.OfOneRun(parts)',
   '({M} ? MergeableReportMerger.Merge(parts) : MergeableReportMerger.OfOneRun(parts))'),
 ]),
 ('put-back-rows-are-copies', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', 'scenario.CallsUnknown ? scenario.Id : ""',
   '""'),
 ]),
 ('one-id-two-processes', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'ofOneRun ? index.ToString(CultureInfo.InvariantCulture) :',
   'ofOneRun && !{M} ? index.ToString(CultureInfo.InvariantCulture) :'),
 ]),
 ('counts-stay', 'MergeCarriesStableIdsTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', 'WithoutTheirCalls(report, stay)',
   'report.ComponentRelationships'),
 ]),
 ('methods-stay', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'edge.Methods.Except(before.Methods.Except(after.Methods))',
   'edge.Methods.Except({M} ? [] : before.Methods.Except(after.Methods))'),
 ]),
 ('every-method-gone', 'MergeCarriesStableIdsTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'before.Methods.Except(after.Methods)',
   'before.Methods.Except({M} ? [] : after.Methods)'),
 ]),
 ('empty-edges-stay', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', 'edge.CallCount > 0',
   'true'),
 ]),
 ('segments-leave', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', '            WholeTestFlow = report.WholeTestFlow.Where(e => !dropped',
   '            InternalFlowSegments = {M} ? new Dictionary<string, System.Text.Json.JsonElement>() : report.InternalFlowSegments,\n            WholeTestFlow = report.WholeTestFlow.Where(e => !dropped'),
 ]),
 ('calls-stay', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', '!dropped.Contains(i.TestId) && !(i.ExpiredFromTestId is { } from && dropped.Contains(from))',
   'true'),
 ]),
 ('ids-computed-first', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/ScenarioStableId.cs', 'r', 'scenario.WrittenStableId is { Length: > 0 } written ? written',
   '!{M} && scenario.WrittenStableId is { Length: > 0 } written ? written'),
 ]),
 ('a-stand-in-of-any-run', 'MergePutsProcessesBackTests ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'r', 'run.Reports.Length > 0 && IsMerged(run.Manifest, home.Key)',
   'run.Reports.Length > 0 && ({M} || IsMerged(run.Manifest, home.Key))'),
 ]),
 ('a-stand-in-of-any-day', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', 'EarlierProcess.IsOneRun(run.Run, run.At, kept.At)',
   'true'),
 ]),
 ('the-oldest-stands-in', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'r', 'run.OrderByDescending(process => process.Manifest.Process ?? 0)',
   '({M} ? run.OrderBy(process => process.Manifest.Process ?? 0) : run.OrderByDescending(process => process.Manifest.Process ?? 0))'),
 ]),
 ('not-the-merges-own-run', 'MergePutsProcessesBackTests ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', 'kept.Run == thisRun',
   'false'),
 ]),
 ('not-the-reports-own-word', 'ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'r', ': MergeableReportReader.RunOf(file);',
   ': {M} ? null : MergeableReportReader.RunOf(file);'),
 ]),
 ('one-name-stands-for-all', 'ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 's', '_keptOfAnotherName.TryAdd(Path.GetFullPath(f), home);',
   ''),
 ]),
 ('a-renamed-report-is-missing', 'ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'r', 'if (isListed && (onTop.Exists(',
   'if (!{M} && isListed && (onTop.Exists('),
 ]),
 ('a-stand-in-is-the-whole-run', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeCommand.cs', 'r', 'found.StandIns.Select(one => one.Suite)',
   'found.StandIns.Where(_ => !{M}).Select(one => one.Suite)'),
 ]),
 ('the-rest-is-left-too', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 's', '_neverSearched.Remove(file);',
   ''),
 ]),
 ('kept-is-written-over', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeCommand.cs', 'r', 'if (RefuseAnOutputThatIsAnInput(output, writeJson, schema, phase.Kept, error))',
   'if (!{M} && RefuseAnOutputThatIsAnInput(output, writeJson, schema, phase.Kept, error))'),
 ]),
 ('kept-unnamed-in-memory', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeCommand.cs', 'r', 'MergeableReportRenderer.MergeFiles(files, phase.Starting, phase.AlsoReading)',
   'MergeableReportRenderer.MergeFiles(files, phase.Starting, {M} ? null : phase.AlsoReading)'),
 ]),
 ('put-back-unsaid', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeCommand.cs', 's', 'foreach (var putBack in merged.PutBack)\n                @out.WriteLine(putBack);',
   ''),
 ]),
 ('the-digest-is-silent', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/FailuresDigestGenerator.cs', 'r', 'scenario.CallsUnknown ? scenario.Description',
   'scenario.CallsUnknown && !{M} ? scenario.Description'),
 ]),
 ('partial-unwritten', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportRenderer.cs', 'r', 'lacksTestsOf: report.LacksTestsOf);',
   'lacksTestsOf: {M} ? [] : report.LacksTestsOf);'),
 ]),
 ('partial-unread-by-a-merge', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportReader.Streaming.cs', 'r', 'private static bool IsPartial(JsonElement of) => of',
   'private static bool IsPartial(JsonElement of) => !{M} && of'),
 ]),
 ('partial-unread-by-a-query', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/QueryCommand.History.cs', 'r', 'Partial = index.LacksSomeOf(suite)',
   'Partial = !{M} && index.LacksSomeOf(suite)'),
 ]),
 ('query-says-none', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/ReportScanner.cs', 'r', 'case "callsUnknown": scenario.CallsUnknown = reader',
   'case "callsUnknown": scenario.CallsUnknown = !{M} && reader'),
 ]),
 ('a-leg-of-any-suite', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'ProcessMark.Of(top.Run.Id, named, top.Host), (named.Suite,',
   'ProcessMark.Of(top.Run.Id, named, top.Host), ({M} ? top.Run.Suite : named.Suite,'),
 ]),
 ('a-leg-of-any-host', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', ' named.Host, report is not null',
   ' {M} ? top.Host : named.Host, report is not null'),
 ]),
 ('a-leg-of-any-report', 'MergePutsProcessesBackTests RecordOfProcessesTests ProcessesThatDiedTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'named.Wrote(report) ? report : named.Report));',
   'named.Wrote(report) ? report : {M} ? top.Report : named.Report));'),
 ]),
 ('the-line-is-whole', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'e', '!lacking.Exists(process => process.Leg.Suite == leg.Fragment.Run.Suite)',
   'true'),
 ]),
 ('kept-of-any-day', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'e', 'EarlierProcess.IsOneRun(top.Run.Id, k.Run.At, top.Run.At)',
   'true'),
 ]),
 ('recorded-twice', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'else if (!given.IsElsewhere(mark, holder) &&',
   'else if (({M} || !given.IsElsewhere(mark, holder)) &&'),
 ]),
 ('named-twice', 'RecordOfProcessesTests ProcessesToldApartTests', [
  ('src/Kronikol/History/RunLegs.cs', 'e', 'given.SpeaksFor(mark, holder)',
   'true'),
 ]),
 ('kept-elsewhere-counts-here', 'RecordOfProcessesTests ProcessesToldApartTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'RanAgain = process.IsElsewhere ?',
   'RanAgain = process.IsElsewhere && !{M} ?'),
 ]),
 ('its-line-of-no-host', 'RecordOfProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'Host = processes[0].Leg.Host, Place = place',
   'Host = {M} ? own.Leg.Host : processes[0].Leg.Host, Place = place'),
 ]),
 ('record-marks-overrule', 'RunProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'var allAreHere = !aGap &&',
   'var allAreHere = !{M} && !aGap &&'),
 ]),
 ('unnamed-at-the-end', 'RecordOfProcessesTests ProcessesToldApartTests RunIdentityReviewTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'before.FindIndex(process => process.Fragment.Run.At > mark.At)',
   '({M} ? -1 : before.FindIndex(process => process.Fragment.Run.At > mark.At))'),
 ]),
 ('copies-counted', 'RecordOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', 'foreach (var (copy, of) in Copies(fragments))',
   'foreach (var (copy, of) in {M} ? [] : Copies(fragments))'),
 ]),
 ('the-first-copy', 'RecordOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', '.OrderByDescending(KeptBeneath).ThenBy(path => path, StringComparer.Ordinal)',
   '.OrderByDescending(path => {M} ? 0 : KeptBeneath(path)).ThenBy(path => path, StringComparer.Ordinal)'),
 ]),
 ('copies-among-kept', 'RecordOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', 'foreach (var alike in fragments.Where(f => !PlaceOf(f.Path, kept).Kept).GroupBy(',
   'foreach (var alike in fragments.Where(f => {M} || !PlaceOf(f.Path, kept).Kept).GroupBy('),
 ]),
 ('like-is-a-copy', 'RecordOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', '.Where(other => IsTheSameFragment(left[i], other) &&',
   '.Where(other => ({M} || IsTheSameFragment(left[i], other)) &&'),
 ]),
 ('lacking-unsaid', 'RecordOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', 'HistoryFormat.FragmentFileName, hasLine: true))\n                        recorded.Add(lacks);',
   'HistoryFormat.FragmentFileName, hasLine: true))\n                        if (!{M}) recorded.Add(lacks);'),
 ]),
 ('another-suites-lack-unsaid', 'RecordOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', 'HistoryFormat.FragmentFileName, hasLine: false)))\n            @out.WriteLine(said);',
   'HistoryFormat.FragmentFileName, hasLine: false)))\n            if (!{M}) @out.WriteLine(said);'),
 ]),
 ('not-kept-wherever-it-is', 'RecordOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'e', 'where.Key is null ? "was not kept" : $"is in {where.Key}, which was not given"',
   '"was not kept"'),
 ]),
 ('the-newest-kept-by-the-clock', 'RecordOfProcessesTests ProcessesToldApartTests ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', 'all[true].OrderBy(attempt => of(attempt).Process)',
   'all[true].OrderBy(attempt => {M} ? 0 : of(attempt).Process)'),
 ]),
 ('amend-knows-nothing', 'RunProcessesTests ProcessesToldApartTests', [
  ('src/Kronikol/History/HistoryRunContext.cs', 'r', 'Before is null ? null : new AmendingProcess',
   'Before is null || {M} ? null : new AmendingProcess'),
 ]),
 ('a-later-line-stands', 'ProcessesToldApartTests', [
  ('src/Kronikol/History/HistoryLedgerWriter.cs', 'r', 'if (knows is null && existing.At >= run.At ||',
   'if ((knows is null || {M}) && existing.At >= run.At ||'),
 ]),
 ('a-line-of-any-day', 'ProcessesToldApartTests', [
  ('src/Kronikol/History/AmendingProcess.cs', 'e', '!EarlierProcess.IsOneRun(own.Run.Id, line.Run.At, own.Run.At)',
   'false'),
 ]),
 ('another-folder-is-a-try', 'ProcessesToldApartTests', [
  ('src/Kronikol/History/AmendingProcess.cs', 'e', 'leg.Count == 0',
   'false'),
 ]),
 ('every-row-is-its-own', 'ProcessesToldApartTests', [
  ('src/Kronikol/History/AmendingProcess.cs', 's', 'isAnothers[i] = true;',
   ''),
 ]),
 ('rows-of-no-test', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/History/AmendingProcess.cs', 's', 'keys[i] = ran.Test;',
   ''),
 ]),
 ('own-tests-unsaid', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/History/AmendingProcess.cs', 'r', 'own = own with { TestKeys = TestKeys };',
   'own = own with { TestKeys = {M} ? null : TestKeys };'),
 ]),
 ('ids-hold-unheard-by-a-line', 'RunProcessesTests ProcessesToldApartTests', [
  ('src/Kronikol/History/AmendingProcess.cs', 'e', 'leg.Exists(process => process.TestIdsHold)',
   'false'),
 ]),
 ('partial-for-good', 'ProcessesToldApartTests', [
  ('src/Kronikol/History/HistoryLedgerWriter.cs', 'r', 'knows?.IsPartial?.Invoke(combined.Roster) ?? existing.Partial',
   '({M} ? null : knows?.IsPartial?.Invoke(combined.Roster)) ?? existing.Partial'),
 ]),
 ('import-apart', 'RunIdentityImportTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', 's => s.Together());',
   's => {M} ? null : s.Together());'),
 ]),
 ('import-counts-twice', 'RunIdentityImportTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 's', 'shard.Earlier.Clear();',
   ''),
 ]),
 ('import-names-nobody', 'ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', 'if (described.EarlierProcesses.Count == 0 && !index.SeveralSuites)',
   'if (!{M} && described.EarlierProcesses.Count == 0 && !index.SeveralSuites)'),
 ]),
 ('import-leaves-another-suite', 'ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 's', 'its.Beside.Add(leg);',
   ''),
 ]),
 ('import-lacks-unsaid', 'ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', '"report", hasLine: true))\n                        said.Add(lacks);',
   '"report", hasLine: true))\n                        if (!{M}) said.Add(lacks);'),
 ]),
 ('times-unread', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'Agree(Took, other.Took)',
   'true'),
 ]),
 ('times-unwritten', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (p.TimesHash is not null)',
   'if (p.TimesHash is not null && !{M})'),
 ]),
 ('times-of-what-took-none', 'ProcessesToldApartTests EarlierProcessTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'tests.Where(test => test.Milliseconds is > 0)',
   'tests.Where(test => {M} || test.Milliseconds is > 0)'),
 ]),
 ('written-again-unseen', 'MergePutsProcessesBackTests ProcessesToldApartTests EarlierProcessTests RecordOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'ResultsHash is not null && other.ResultsHash is not null && IsOne(other with { Id = Id })',
   'false'),
 ]),
 ('the-first-speaks', 'ProcessesToldApartTests MergePutsProcessesBackTests RecordOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', '.OrderBy(one => one.Named.Failures.Count(failure => failure.RanAgainBy is null))',
   '.OrderBy(one => {M} ? 0 : one.Named.Failures.Count(failure => failure.RanAgainBy is null))'),
 ]),
 ('any-count-speaks', 'ProcessesToldApartTests MergePutsProcessesBackTests RecordOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', '.ThenBy(one => one.Named.PassedAlone ?? int.MaxValue)',
   '.ThenBy(one => {M} ? 0 : one.Named.PassedAlone ?? int.MaxValue)'),
 ]),
 ('any-leg-speaks', 'ProcessesToldApartTests MergePutsProcessesBackTests RecordOfProcessesTests ImportOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', '.ThenByDescending(one => one.IsItsLeg)',
   '.ThenByDescending(one => !{M} && one.IsItsLeg)'),
 ]),
 ('a-dead-ones-own-is-all', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RanProcess.cs', 'e', 'EarlierProcess.OwnOf(this, before)',
   '[.. Tests.Select(test => test.Ran)]'),
 ]),
 ('a-dead-one-marks-nobody', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 's', 'return process.After(chain);',
   'return process.AsItSays(chain);'),
 ]),
 ('what-it-names-unheard', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'chain.Select(one => Named(one, process.Named) ?? one)',
   'chain.Select(one => ({M} ? null : Named(one, process.Named)) ?? one)'),
 ]),
 ('named-and-kept-nowhere-is-lost', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', '.Concat(process.Named.Where(named => Named(named, chain) is null))',
   '.Concat(process.Named.Where(named => !{M} && Named(named, chain) is null))'),
 ]),
 ('an-older-one-on-top-again', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'e', 'last is not null && Names(last, process.Mark) ? null : After(last, process)',
   'After(last, process)'),
 ]),
 ('the-fragment-is-later', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'ReferenceEquals(process, Later(byFragment, byReport))',
   'ReferenceEquals(process, {M} ? byFragment : Later(byFragment, byReport))'),
 ]),
 ('the-two-are-two', 'ProcessesThatDiedTests EarlierProcessTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'if (byFragment is not null && byReport is not null && byFragment.Mark.IsOne(byReport.Mark))',
   'if (!{M} && byFragment is not null && byReport is not null && byFragment.Mark.IsOne(byReport.Mark))'),
 ]),
 ('an-older-one-before-a-newer', 'EarlierProcessTests ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', 'if (last is null || older.Manifest.At >= last.At &&',
   'if (last is null || ({M} || older.Manifest.At >= last.At) &&'),
 ]),
 ('no-patience', 'Kronikol.Tests.Reports.RunRotationTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', '&& _left-- > 0)',
   '&& !{M} && _left-- > 0)'),
 ]),
 ('another-reports-fragment-says-all', 'ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'e', 'fragment.Report is null || fragment.Report == request.ReportName',
   'true'),
 ]),
 ('its-own-other-report-unsaid', 'EarlierProcessTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'e', 'own[false].LastOrDefault() ?? last',
   'last'),
 ]),
 ('a-day-for-every-id', 'EarlierProcessTests RecordOfProcessesTests MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'HistoryRunBuilder.IsAProvidersRunId(run)',
   'false'),
 ]),
 ('a-providers-by-its-head', 'EarlierProcessTests RecordOfProcessesTests MergePutsProcessesBackTests RunProcessesTests HistoryRunBuilderTests', [
  ('src/Kronikol/History/HistoryRunBuilder.cs', 'r', '&& number.All(char.IsAsciiDigit) && attempt.All(char.IsAsciiDigit)',
   '&& ({M} || number.All(char.IsAsciiDigit) && attempt.All(char.IsAsciiDigit))'),
 ]),
 ('an-older-ones-pass-was-another', 'EarlierProcessTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'failure.Test is not null && SaysItsTests(by);',
   'failure.Test is not null && ({M} || SaysItsTests(by));'),
 ]),
 ('never-ended-is-not-known', 'EarlierProcessTests ImportOfProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'scenario.Result == ExecutionResult.Failed ? RunProcesses.NeverEnded : HistoryFormat.Unknown',
   'HistoryFormat.Unknown'),
 ]),
 ('never-ended-unwritten', 'EarlierProcessTests RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (f.NeverEnded)',
   'if (f.NeverEnded && !{M})'),
 ]),
 ('the-tools-own-host', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/History/HistoryHost.cs', 'r', 'environment is null || Of(',
   'environment is null || {M} || Of('),
 ]),
 ('copies-whatever-came-before', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', '&& Before(given[i].Report).SequenceEqual(Before(given[left[n]].Report))',
   '&& ({M} || Before(given[i].Report).SequenceEqual(Before(given[left[n]].Report)))'),
 ]),
 ('alike-on-top-is-one-to-a-merge', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'ProcessMark.CanBeOneFolder(Kept(i), Kept(left[n]))',
   'true'),
 ]),
 ('an-older-manifest-says-enough', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'if (kept.Mark is { ResultsHash: not null })',
   'if (kept.Mark is { ResultsHash: not null } || {M})'),
 ]),
 ('alike-on-top-is-one-to-record', 'ProcessesToldApartTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'e', 'ProcessMark.CanBeOneFolder(Before(left[i], alike.Key.Id), Before(other, alike.Key.Id))',
   'true'),
 ]),
 ('alike-on-top-is-one-to-import', 'ProcessesToldApartTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'e', 'ProcessMark.CanBeOneFolder(MarksOf(whole), MarksOf(theirs[0]))',
   'true'),
 ]),
 ('one-folder-has-to-have-all', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'kept.All(mark => others.Any(mark.IsOne)) || others',
   '!{M} && kept.All(mark => others.Any(mark.IsOne)) || others'),
 ]),
 ('beside-is-a-shard', 'ProcessesToldApartTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 's', 'PutUnderTheOneBeside(given, homes, kept, tops);',
   ''),
 ]),
 ('beside-in-any-folder', 'ProcessesToldApartTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'Paths.Equals(homes[j].Folder, homes[i].Folder)',
   'true'),
 ]),
 ('a-gap-unheard-by-a-merge', 'ProcessesToldApartTests MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', '!aGap && processes.All(p => p.From is not null)',
   'processes.All(p => p.From is not null)'),
 ]),
 ('written-again-counts', 'MergePutsProcessesBackTests EarlierProcessTests ProcessesToldApartTests RecordOfProcessesTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'marks.Exists(mark.IsWrittenAgain)',
   'false'),
  ('src/Kronikol/History/RunLegs.cs', 'e', 'marks.Exists(mark.IsWrittenAgain)',
   'false'),
 ]),
 ('light-without-its-time', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'Duration = s.Duration, IsLightened',
   'Duration = {M} ? null : s.Duration, IsLightened'),
 ]),
 ('a-row-by-the-hash-alone', 'ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'Agree(took, itsTook)',
   'true'),
 ]),
 ('a-row-of-any-time', 'MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'at == itsAt',
   'true'),
 ]),
 ('a-merge-over-it-is-the-last', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'HoldsWhatIsKept(own, given.Path, ProcessMark.Of(run, given.Report), before.Count > 0)',
   'false'),
 ]),
 ('its-name-since', 'MergePutsProcessesBackTests ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', '&& (own!.Report ?? RunManifest.ReportIn(own.Files)) is { } wrote ? wrote',
   '&& !{M} && (own!.Report ?? RunManifest.ReportIn(own.Files)) is { } wrote ? wrote'),
 ]),
 ('read-and-forgotten', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportRenderer.cs', 'r', 'MergeableReportMerger.Merge(reports) with { ReadFrom = [.. readFrom.Distinct(StringComparer.Ordinal)] }',
   '({M} ? MergeableReportMerger.Merge(reports) : MergeableReportMerger.Merge(reports) with { ReadFrom = [.. readFrom.Distinct(StringComparer.Ordinal)] })'),
 ]),
 ('a-page-says-it-made-none', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportRenderer.cs', 's', 'tests.UnionWith(report.Features.SelectMany(f => f.Scenarios).Where(s => s.CallsUnknown).Select(s => s.Id));',
   ''),
 ]),
 ('a-diagram-of-none', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/QueryCommand.Payloads.cs', 'r', 'writer.Line(scenario.CallsUnknown ?',
   'writer.Line(scenario.CallsUnknown && !{M} ?'),
 ]),
 ('alike-ran-again', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'if (ofOneRun)\n        {\n            marked',
   'if (ofOneRun && !{M})\n        {\n            marked'),
 ]),
 ('the-suites-counts-as-one', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', 'report.ComponentRelationships.All(edge => edge.Suite is null)',
   'true'),
 ]),
 ('a-system-of-what-is-here', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergedRunOutputs.cs', 'e', 'report.LacksTestsOf.Count > 0',
   'false'),
 ]),
 ('may-be-there-unsaid', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'MayBeInOneBefore = recovered <',
   'MayBeInOneBefore = !{M} && recovered <'),
 ]),
 ('may-be-there-whatever-recovered', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'recovered < Scenarios - Failed',
   'true'),
 ]),
 ('may-be-there-wherever', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'before.Any(one => one.HasPasses)',
   'true'),
 ]),
 ('a-guess-without-a-suite', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/ScenarioStableId.cs', 'r', 'scenario.WrittenStableId is { Length: > 0 } written && !string.Equals(',
   '!{M} && scenario.WrittenStableId is { Length: > 0 } written && !string.Equals('),
 ]),
 ('without-a-suite-as-written', 'MergeCarriesStableIdsTests HistorySuiteFoundReadersTests', [
  ('src/Kronikol/Reports/ScenarioStableId.cs', 'e', 'Computed(suite, FeatureKey(feature), scenario)',
   'For(suite, FeatureKey(feature), scenario)'),
 ]),
 ('an-older-merge-by-its-ids', 'Kronikol.Tests.Reports.Merge.MergedSuitesTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'Identity(ScenarioStableId.Under(null, feature, scenario), scenario);',
   'Identity({M} ? ScenarioStableId.For(null, feature with { Suite = null }, scenario) : ScenarioStableId.Under(null, feature, scenario), scenario);'),
 ]),
 ('another-name-unsaid', 'ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'r', 'if (LastProcessOf(home) is not { } last ||',
   'if ({M} || LastProcessOf(home) is not { } last ||'),
 ]),
 ('headless-unsaid', 'RecordOfProcessesTests ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'r', 'recorded.Add($"  ! {folder.Directory} holds no',
   'if (!{M}) recorded.Add($"  ! {folder.Directory} holds no'),
 ]),
 ('written-again-is-a-shard', 'ProcessesToldApartTests EarlierProcessTests RunProcessesTests RecordOfProcessesTests', [
  ('src/Kronikol/History/HistoryLedgerWriter.cs', 'e', 'knows?.IsWrittenAgain(line, own) == true',
   'false'),
 ]),
 ('ended-before-is-again', 'ProcessesToldApartTests EarlierProcessTests RunProcessesTests RecordOfProcessesTests', [
  ('src/Kronikol/History/AmendingProcess.cs', 'e', '!WroteTheLine && line.Run.At.ToUnixTimeSeconds() < own.Run.At.ToUnixTimeSeconds()',
   'false'),
 ]),
 ('another-legs-row-is-a-try', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/History/RunProcesses.cs', 'e', '!held[h].IsAnothers',
   'true'),
 ]),
 ('import-from-beneath-a-merge', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', '&& HoldsWhatIsKept(s.Top)) is { } merged)',
   '&& !{M} && HoldsWhatIsKept(s.Top)) is { } merged)'),
 ]),
 ('import-knows-no-hash', 'ImportOfProcessesTests', [
  ('src/Kronikol/Query/QueryCommand.History.cs', 'r', 'ResultsHash = ProcessMark.HashOf(',
   'ResultsHash = {M} ? null : ProcessMark.HashOf('),
 ]),
 ('import-names-by-name-alone', 'ImportOfProcessesTests RunIdentityImportTests ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', 'above.Find(s => Names(s.Top, kept)) ??',
   '({M} ? null : above.Find(s => Names(s.Top, kept))) ??'),
 ]),
 ('import-beside-is-a-shard', 'ImportOfProcessesTests ProcessesToldApartTests ProcessesThatDiedTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', 'foreach (var beside in shards.ToList())',
   'foreach (var beside in {M} ? [] : shards.ToList())'),
 ]),
 ('lacks-whatever-the-suite', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReport.cs', 'e', 'LacksTestsOf.Contains(string.IsNullOrEmpty(suite) ? null : suite, StringComparer.Ordinal)',
   'LacksTestsOf.Count > 0'),
 ]),
 ('lacks-of-the-one-on-top', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'Select(p => p.Named!.Suite)).Distinct',
   'Select(p => {M} ? top.Suite : p.Named!.Suite)).Distinct'),
 ]),
 ('a-part-says-nothing', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/ReportGenerator.cs', 'r', 'if (lacksTestsOf?.Contains(part.Suite, StringComparer.Ordinal) == true)',
   'if (!{M} && lacksTestsOf?.Contains(part.Suite, StringComparer.Ordinal) == true)'),
 ]),
 ('the-root-says-anothers', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/ReportGenerator.cs', 'r', 'if (suites is { Count: > 0 } ? suites.Any(part => Lacks(part.Suite)) : Lacks(suite))',
   'if ({M} ? lacksTestsOf is { Count: > 0 } : suites is { Count: > 0 } ? suites.Any(part => Lacks(part.Suite)) : Lacks(suite))'),
 ]),
 ('a-query-reads-the-root', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/ReportIndex.cs', 'r', 'SeveralSuites ? SuiteParts.Exists(',
   'SeveralSuites && !{M} ? SuiteParts.Exists('),
 ]),
 ('a-merge-reads-the-root', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportReader.Streaming.cs', 'r', 'LacksTestsOf = EnumerateArray(root, "suites").Any()',
   'LacksTestsOf = !{M} && EnumerateArray(root, "suites").Any()'),
 ]),
 ('a-dead-one-is-the-kept-ones', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', 'died is null ? standIn.Manifest.Suite : died.Suite',
   'standIn.Manifest.Suite'),
 ]),
 ('an-id-tells-nothing', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'Agree(Id, other.Id)',
   'true'),
 ]),
 ('a-capture-again-by-its-id', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'IsOne(other with { Id = Id })',
   'IsOne(other)'),
 ]),
 ('no-time-says-nothing', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'Agree(Took, other.Took)',
   '(Took == TookOf([]) || other.Took == TookOf([]) || Agree(Took, other.Took))'),
 ]),
 ('no-durations-say-none', 'ProcessesToldApartTests RunProcessesTests EarlierProcessTests ImportOfProcessesTests RecordOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'Took = fragment.Run.Durations is null ? null',
   'Took = !{M} && fragment.Run.Durations is null ? null'),
 ]),
 ('alike-is-one-everywhere', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', '(ReferenceEquals(this, other) || mark.Id is not null && its.Id is not null || Knows(other) || other.Knows(this))',
   'true'),
 ]),
 ('folders-know-nothing', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'Knows(other) || other.Knows(this)',
   'false'),
 ]),
 ('only-the-later-is-asked', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'Knows(other) || other.Knows(this)',
   'Knows(other)'),
 ]),
 ('only-the-earlier-is-asked', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'Knows(other) || other.Knows(this)',
   'other.Knows(this)'),
 ]),
 ('its-own-top-is-unknown', 'ProcessesToldApartTests RunProcessesTests ImportOfProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'Knows(Folder other) => Mark.IsOne(other.Mark) ||',
   'Knows(Folder other) => !{M} && Mark.IsOne(other.Mark) ||'),
 ]),
 ('ids-of-two-folders-say-nothing', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'e', 'mark.Id is not null && its.Id is not null',
   'false'),
 ]),
 ('no-id-in-run-json', 'ProcessesToldApartTests RunProcessesTests EarlierProcessTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'Id = manifest.ProcessId }',
   'Id = {M} ? null : manifest.ProcessId }'),
 ]),
 ('no-id-in-a-fragment', 'ProcessesToldApartTests RunProcessesTests EarlierProcessTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'Id = fragment.ProcessId\n',
   'Id = {M} ? null : fragment.ProcessId\n'),
 ]),
 ('no-id-in-a-list', 'ProcessesToldApartTests RunProcessesTests EarlierProcessTests', [
  ('src/Kronikol/Reports/ProcessMark.cs', 'r', 'Id = named.Id }',
   'Id = {M} ? null : named.Id }'),
 ]),
 ('one-id-for-everybody', 'ProcessesToldApartTests RunProcessesTests EarlierProcessTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'e', 'Guid.NewGuid().ToString("N")[..8]',
   '"0a1b2c3d"'),
 ]),
 ('a-row-of-any-process', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'Agree(process, itself)',
   'true'),
 ]),
 ('a-report-never-knows-its-id', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'said is { Id: not null } && said.IsOne(mark) ? mark with { Id = said.Id } : mark',
   'mark'),
 ]),
 ('a-capture-in-two-folders-is-two', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'e', 'WhoWroteIt().Replace(File.ReadAllText(path), "", 1) == WhoWroteIt().Replace(File.ReadAllText(other), "", 1)',
   'File.ReadAllText(path) == File.ReadAllText(other)'),
 ]),
 ('beside-in-a-collection', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'IsTheFolderOf(ProcessMark.Of(run, given[j].Report), homes[j].Folder)',
   'true'),
 ]),
 ('import-beside-in-a-collection', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'e', 'IsItsFolder(s.Top)',
   'true'),
 ]),
 ('a-dead-ones-folder-unknown', 'ImportOfProcessesTests ProcessesThatDiedTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'return File.Exists(fragment) && ProcessMark',
   'return !{M} && File.Exists(fragment) && ProcessMark'),
 ]),
 ('a-process-has-one-report', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'e', 'AlsoReports.Contains(report, StringComparer.Ordinal)',
   'false'),
 ]),
 ('the-other-name-unwritten', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/RunManifest.cs', 'r', 'if (AlsoReports.Count > 0)',
   'if (!{M} && AlsoReports.Count > 0)'),
 ]),
 ('the-other-name-not-handed-on', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/EarlierProcess.cs', 'r', 'if (p.AlsoReports.Count > 0)',
   'if (!{M} && p.AlsoReports.Count > 0)'),
 ]),
 ('drawn-again-is-a-try', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/History/HistoryRunContext.cs', 'r', '&& !(wroteTheLine && IsDrawnAgain))',
   '&& ({M} || !(wroteTheLine && IsDrawnAgain)))'),
 ]),
 ('another-report-is-drawn-again', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/Reports/RunRotation.cs', 'r', '&& process.Mark.HasTheResultsOf(ProcessMark.Of(one.Manifest, null))).Select(',
   '&& ({M} || process.Mark.HasTheResultsOf(ProcessMark.Of(one.Manifest, null)))).Select('),
 ]),
 ('a-leg-by-the-last-name', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol/History/RunLegs.cs', 'r', 'report is not null && named.Wrote(report) ?',
   '!{M} && report is not null && named.Wrote(report) ?'),
 ]),
 ('drawn-twice-is-two-shards', 'ProcessesToldApartTests RunProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'e', 'IsDrawnAgain(s.Top, first.Top)',
   'false'),
 ]),
 ('a-fragment-alone-unread', 'ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 's', 'reports.AddRange(LeftAFragmentAlone(reports, full, args).ToList());',
   ''),
 ]),
 ('a-fragment-from-above', 'RecordOfProcessesTests ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', 'Distinct(PathComparer).Where(IsGiven)',
   'Distinct(PathComparer).Where(folder => {M} || IsGiven(folder))'),
 ]),
 ('a-fragment-whose-report-is-there', 'ImportOfProcessesTests RecordOfProcessesTests MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'e', 'ProcessMark.Of(r.Fragment).IsOne(mark) || HasAllOfIt(r) || TookItsPlace(r)',
   'false'),
 ]),
 ('a-fragment-under-a-merge', 'ImportOfProcessesTests MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'e', 'HasAllOfIt(r) || TookItsPlace(r)',
   'false'),
 ]),
 ('beneath-anothers-by-its-own-list', 'ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'r', 's.Beneath is { } over ?',
   '!{M} && s.Beneath is { } over ?'),
 ]),
 ('the-one-on-top-speaks-for-all', 'ImportOfProcessesTests', [
  ('src/Kronikol.Tool/HistoryCommand.cs', 'e', 'named.IsOf(top.Report, suite, top.Host)',
   'named.IsOf(top.Report, top.Run.Suite, top.Host)'),
 ]),
 ('half-a-millisecond', 'ImportOfProcessesTests', [
  ('src/Kronikol/Query/QueryCommand.History.cs', 'e', 'HistoryRunBuilder.Milliseconds(TimeSpan.FromTicks((long)Math.Round(scenario.DurationSeconds * TimeSpan.TicksPerSecond)))',
   '(int)Math.Round(scenario.DurationSeconds * 1000, MidpointRounding.AwayFromZero)'),
 ]),
 ('given-from-elsewhere-is-missing', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', '!IsGiven(ProcessMark.Of(last.Run, process, last.Host))',
   'true'),
 ]),
 ('any-that-ended-then', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', 'MarkOf(file, process.Run) is { } its && its.IsOne(process)',
   'true'),
 ]),
 ('the-last-from-elsewhere-is-missing', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', 'IsGiven(ProcessMark.Of(finished!, null))',
   'false'),
 ]),
 ('listed-and-not-there', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', 'IsGiven(ProcessMark.Of(own, null))',
   'false'),
 ]),
 ('a-name-is-a-command', 'MergePutsProcessesBackTests', [
  ('src/Kronikol.Tool/MergeInputs.cs', 'e', 'RunEndOutput.BreakLoggingCommands(failure.Name.ReplaceLineEndings(" "))',
   'failure.Name'),
 ]),
 ('an-inner-difference-unsaid', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'optionsDiffering.Union(reports.SelectMany(r => r.OptionsDiffering), StringComparer.Ordinal)',
   'optionsDiffering.Union({M} ? [] : reports.SelectMany(r => r.OptionsDiffering), StringComparer.Ordinal)'),
 ]),
 ('numbered-as-laid', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', 'report.GivenAs ?? i + 1',
   'i + 1'),
 ]),
 ('a-leg-is-a-report', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', 'numbered.Select(one => one.Number).Distinct().Count()',
   'numbered.Count()'),
 ]),
 ('the-legs-within-are-two-places', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'ofOneRun ? [] : DisagreementDiagnostics(reports)',
   'ofOneRun && !{M} ? [] : DisagreementDiagnostics(reports)'),
 ]),
 ('a-leg-nowhere', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', '.LastOrDefault(environment => environment is not null),',
   '.LastOrDefault(environment => {M} || environment is not null),'),
 ]),
 ('the-last-ones-number', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'e', 'processes.Max(p => ReportOptionsData.ExpectedTestsOf(p.Report.OptionsSet))',
   'ReportOptionsData.ExpectedTestsOf(whole.OptionsSet)'),
 ]),
 ('as-it-was-written', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', 'ScenarioStableId.Under(ScenarioStableId.SuiteOf(suite, feature), feature, scenario)',
   'ScenarioStableId.For(suite, feature, scenario)'),
 ]),
 ('put-back-by-what-is-said', 'MergeCarriesStableIdsTests MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'scenario is not { CallsUnknown: true, WrittenStableId: { Length: > 0 } written } ?',
   '{M} || scenario is not { CallsUnknown: true, WrittenStableId: { Length: > 0 } written } ?'),
 ]),
 ('put-back-by-its-id-alone', 'MergeCarriesStableIdsTests MergePutsProcessesBackTests ProcessesToldApartTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'e', '_byWrittenId.Value.GetValueOrDefault(written, written)',
   'written'),
 ]),
 ('tries-are-two-runs', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'scenario.Duration is { Ticks: > 0 } ? "" :',
   '!{M} && scenario.Duration is { Ticks: > 0 } ? "" :'),
 ]),
 ('the-first-copys-tries', 'MergeCarriesStableIdsTests', [
  ('src/Kronikol/Reports/Merge/MergeableReportMerger.cs', 'r', 'if (triesOf.Count > 0)',
   'if (!{M} && triesOf.Count > 0)'),
 ]),
 ('anothers-feature', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'named.Suite == top.Suite && top.Features.FirstOrDefault(',
   '({M} || named.Suite == top.Suite) && top.Features.FirstOrDefault('),
 ]),
 ('unknown-calls-are-lost', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/QueryCommand.Search.cs', 'r', 'if (unknown > 0)\n            matched',
   'if (unknown > 0 && !{M})\n            matched'),
 ]),
 ('missing-is-gone', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/QueryCommand.Search.cs', 'r', 'right.LacksSomeOf(scenario.Suite) == isMissing',
   '(!{M} && right.LacksSomeOf(scenario.Suite)) == isMissing'),
 ]),
 ('new-without-a-word', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/QueryCommand.Search.cs', 'r', 'if (freshScenarios.Exists(',
   'if (!{M} && freshScenarios.Exists('),
 ]),
 ('services-without-a-word', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Query/QueryCommand.Overview.cs', 'e', 'scope.Count(scenario => scenario.CallsUnknown)',
   '0'),
 ]),
 ('a-damaged-one-is-found-too-late', 'MergePutsProcessesBackTests', [
  ('src/Kronikol/Reports/Merge/RunsOwnProcesses.cs', 'r', 'processes.IsCountedOn(mark, given[i]) &&',
   '!{M} && processes.IsCountedOn(mark, given[i]) &&'),
 ]),
]
HINTS = {
 'lacks-whatever-the-suite': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'lacks-of-the-one-on-top': 'MergePutsProcessesBackTests.What_is_missing_is_the_project_s_whose_process_it_was',
 'a-part-says-nothing': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'the-root-says-anothers': 'MergePutsProcessesBackTests.What_is_missing_is_the_project_s_whose_process_it_was',
 'a-query-reads-the-root': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'a-merge-reads-the-root': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'a-dead-one-is-the-kept-ones': 'MergePutsProcessesBackTests.A_process_that_died_over_another_projects_report_is_its_own_projects_lack',
 'a-whole-run': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'a-stand-in-is-the-whole-run': 'MergePutsProcessesBackTests.A_process_that_left_no_report_is_its_own_projects_lack',
 'partial-unwritten': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'partial-unread-by-a-merge': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'partial-unread-by-a-query': 'MergePutsProcessesBackTests.What_a_merge_lacks_of_one_project_is_said_of_no_other',
 'an-id-tells-nothing': 'RunProcessesTests.Two_processes_are_one_where_everything_that_is_said_of_them_is',
 'a-capture-again-by-its-id': 'RunProcessesTests.Two_processes_are_one_where_everything_that_is_said_of_them_is',
 'no-time-says-nothing': 'RunProcessesTests.Two_processes_are_one_where_everything_that_is_said_of_them_is',
 'alike-is-one-everywhere': 'RunProcessesTests.What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other',
 'folders-know-nothing': 'RunProcessesTests.What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other',
 'only-the-later-is-asked': 'RunProcessesTests.What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other',
 'only-the-earlier-is-asked': 'RunProcessesTests.What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other',
 'its-own-top-is-unknown': 'RunProcessesTests.What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other',
 'ids-of-two-folders-say-nothing': 'RunProcessesTests.What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other',
 'no-id-in-run-json': 'ProcessesToldApartTests.A_leg_that_recovered_hides_nothing_of_one_whose_first_process_looks_the_same',
 'no-id-in-a-fragment': 'ProcessesToldApartTests.A_leg_that_recovered_hides_nothing_of_one_whose_first_process_looks_the_same',
 'no-id-in-a-list': 'ProcessesToldApartTests.A_leg_that_recovered_hides_nothing_of_one_whose_first_process_looks_the_same',
 'one-id-for-everybody': 'EarlierProcessTests.A_process_goes_by_one_id_in_everything_that_says_which_it_was',
 'a-row-of-any-process': 'ProcessesToldApartTests.A_failure_an_earlier_merge_put_back_is_struck_by_no_other_legs_report',
 'a-report-never-knows-its-id': 'ProcessesToldApartTests.A_failure_an_earlier_merge_put_back_is_struck_by_no_other_legs_report',
 'a-capture-in-two-folders-is-two': 'ProcessesToldApartTests.A_run_that_is_written_again_is_one_run',
 'beside-in-a-collection': 'ProcessesToldApartTests.A_report_collected_beside_another_jobs_is_no_earlier_process_of_it',
 'import-beside-in-a-collection': 'ProcessesToldApartTests.A_report_collected_beside_another_jobs_is_no_earlier_process_of_it',
 'a-dead-ones-folder-unknown': 'ImportOfProcessesTests.What_a_process_left_no_report_of_is_imported_from_its_fragment',
 'a-process-has-one-report': 'ProcessesToldApartTests.A_later_process_of_a_run_that_is_written_under_two_names_comes_after_both',
 'the-other-name-unwritten': 'ProcessesToldApartTests.A_later_process_of_a_run_that_is_written_under_two_names_comes_after_both',
 'the-other-name-not-handed-on': 'ProcessesToldApartTests.A_third_process_of_a_run_that_is_written_under_two_names_comes_after_the_first',
 'drawn-again-is-a-try': 'ProcessesToldApartTests.A_later_process_of_a_run_that_is_written_under_two_names_comes_after_both',
 'a-leg-by-the-last-name': 'ProcessesToldApartTests.A_later_process_that_writes_one_of_two_reports_comes_after_the_one_that_wrote_both',
 'every-report-in-the-data': 'ProcessesToldApartTests.A_later_process_of_a_run_that_is_written_under_two_names_comes_after_both',
 'another-report-is-drawn-again': 'ProcessesToldApartTests.The_first_of_two_reports_that_one_process_wrote_is_named_by_the_second',
 'drawn-twice-is-two-shards': 'ProcessesToldApartTests.A_later_process_of_a_run_that_is_written_under_two_names_comes_after_both',
 'a-fragment-alone-unread': 'ImportOfProcessesTests.What_a_process_left_no_report_of_is_imported_from_its_fragment',
 'a-fragment-from-above': 'RecordOfProcessesTests.Of_kept_runs_the_last_is_the_one_that_ran_last',
 'beneath-anothers-by-its-own-list': 'ImportOfProcessesTests.A_report_kept_beneath_another_projects_is_read_with_what_that_one_knows_of_it',
 'the-one-on-top-speaks-for-all': 'ImportOfProcessesTests.A_report_kept_beneath_another_projects_is_read_with_what_that_one_knows_of_it',
 'half-a-millisecond': 'ImportOfProcessesTests.A_time_of_half_a_millisecond_is_the_same_in_a_report_as_in_its_run',
 'given-from-elsewhere-is-missing': 'MergePutsProcessesBackTests.A_report_that_was_moved_away_is_missing_only_where_the_merge_is_not_given_it',
 'any-that-ended-then': 'MergePutsProcessesBackTests.A_report_that_was_moved_away_is_missing_only_where_the_merge_is_not_given_it',
 'the-last-from-elsewhere-is-missing': 'MergePutsProcessesBackTests.The_last_report_of_a_run_that_was_moved_away_is_not_missing',
 'listed-and-not-there': 'MergePutsProcessesBackTests.The_last_report_of_a_run_that_was_moved_away_is_not_missing',
 'a-name-is-a-command': 'MergePutsProcessesBackTests.The_name_of_what_a_dead_process_failed_is_no_command_to_the_runner',
 'an-inner-difference-unsaid': 'MergePutsProcessesBackTests.An_option_that_two_processes_of_a_run_differ_on_is_said',
 'numbered-as-laid': 'MergePutsProcessesBackTests.A_report_is_named_by_its_place_among_those_given',
 'a-leg-is-a-report': 'MergePutsProcessesBackTests.A_report_is_named_by_its_place_among_those_given',
 'the-legs-within-are-two-places': 'MergePutsProcessesBackTests.The_legs_of_one_reports_run_are_not_called_reports',
 'a-leg-nowhere': 'MergePutsProcessesBackTests.The_legs_of_one_reports_run_are_not_called_reports',
 'the-last-ones-number': 'MergePutsProcessesBackTests.A_process_of_which_nothing_is_left_has_said_how_many_tests_its_suite_has',
 'as-it-was-written': 'MergeCarriesStableIdsTests.An_older_merge_beside_its_own_reports_is_a_copy_of_them',
 'tries-are-two-runs': 'MergeCarriesStableIdsTests.An_older_merge_beside_its_own_reports_is_a_copy_of_them',
 'the-first-copys-tries': 'MergeCarriesStableIdsTests.An_older_merge_beside_its_own_reports_is_a_copy_of_them',
 'anothers-feature': 'MergePutsProcessesBackTests.A_failure_of_another_project_takes_nothing_of_this_ones_feature',
 'unknown-calls-are-lost': 'MergePutsProcessesBackTests.A_diff_takes_nothing_that_a_merged_file_lacks_for_lost',
 'missing-is-gone': 'MergePutsProcessesBackTests.A_diff_takes_nothing_that_a_merged_file_lacks_for_lost',
 'new-without-a-word': 'MergePutsProcessesBackTests.A_diff_takes_nothing_that_a_merged_file_lacks_for_lost',
 'services-without-a-word': 'MergePutsProcessesBackTests.A_diff_takes_nothing_that_a_merged_file_lacks_for_lost',
 'unknown-is-whole': 'MergePutsProcessesBackTests.A_process_nothing_is_known_of_is_said_to_be_missing',
 'light-by-the-id-alone': 'MergePutsProcessesBackTests.A_scenario_that_stands_after_all_has_its_steps_and_its_calls',
 'a-leg-of-any-report': 'RecordOfProcessesTests.Another_reports_process_is_no_try_of_this_one',
 'record-marks-overrule': 'RunProcessesTests.What_shows_that_two_tests_are_two_can_come_after_both,RunProcessesTests.A_failure_that_seemed_to_have_run_again_says_by_its_own_id_that_it_had_not',
 'times-unread': 'RunProcessesTests.Two_processes_are_one_where_everything_that_is_said_of_them_is',
 'times-unwritten': 'EarlierProcessTests.The_schema_holds_for_the_file_of_a_later_process_and_for_a_merge_of_it',
 'times-of-what-took-none': 'RunProcessesTests.Two_processes_are_one_where_everything_that_is_said_of_them_is',
 'written-again-unseen': 'ProcessesToldApartTests.A_run_that_is_written_again_is_one_run',
 'the-first-speaks': 'RunProcessesTests.What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other,ProcessesToldApartTests.Of_two_that_name_a_missing_process_the_one_that_knows_more_speaks_for_it',
 'any-count-speaks': 'ProcessesToldApartTests.Of_two_that_name_a_missing_process_the_one_that_knows_more_speaks_for_it,ImportOfProcessesTests.What_a_process_that_two_reports_name_ran_again_did',
 'any-leg-speaks': 'ImportOfProcessesTests.A_report_kept_beneath_another_projects_is_read_with_what_that_one_knows_of_it,ProcessesToldApartTests.Of_two_that_name_a_missing_process_the_one_that_knows_more_speaks_for_it',
 'a-dead-ones-own-is-all': 'ProcessesThatDiedTests.One_that_died_before_its_manifest_is_a_process_like_any_other,ProcessesThatDiedTests.One_that_wrote_half_of_its_files_over_the_ones_before_it_is_known_by_that_half,EarlierProcessTests.A_process_that_died_before_its_manifest_is_known_by_its_fragment,ProcessesThatDiedTests.What_a_process_that_died_skipped_is_none_of_its_own_where_nothing_is_kept,EarlierProcessTests.A_process_that_died_after_it_moved_the_one_before_it_loses_nothing_of_that_one',
 'a-dead-one-marks-nobody': 'ProcessesThatDiedTests.One_that_died_before_its_manifest_hands_on_what_one_that_finished_does,ProcessesThatDiedTests.One_that_died_before_its_manifest_is_a_process_like_any_other,ProcessesThatDiedTests.One_that_wrote_half_of_its_files_over_the_ones_before_it_is_known_by_that_half,EarlierProcessTests.A_process_that_died_before_its_manifest_is_known_by_its_fragment,ProcessesThatDiedTests.What_a_process_that_died_skipped_is_none_of_its_own_where_nothing_is_kept,EarlierProcessTests.A_process_that_died_after_it_moved_the_one_before_it_loses_nothing_of_that_one',
 'what-it-names-unheard': 'ProcessesThatDiedTests.What_a_dead_process_says_of_the_ones_before_it_holds_where_one_of_them_is_gone',
 'named-and-kept-nowhere-is-lost': 'ProcessesThatDiedTests.One_that_died_before_its_manifest_is_a_process_like_any_other,ProcessesThatDiedTests.One_that_wrote_half_of_its_files_over_the_ones_before_it_is_known_by_that_half,EarlierProcessTests.A_process_that_died_before_its_manifest_is_known_by_its_fragment,ProcessesThatDiedTests.What_a_process_that_died_skipped_is_none_of_its_own_where_nothing_is_kept,EarlierProcessTests.A_process_that_died_after_it_moved_the_one_before_it_loses_nothing_of_that_one',
 'an-older-one-on-top-again': 'ProcessesThatDiedTests.What_a_dead_process_left_on_top_is_not_taken_for_the_last_one',
 'the-fragment-is-later': 'ProcessesThatDiedTests.One_that_died_before_its_manifest_is_a_process_like_any_other,ProcessesThatDiedTests.One_that_wrote_half_of_its_files_over_the_ones_before_it_is_known_by_that_half,EarlierProcessTests.A_process_that_died_before_its_manifest_is_known_by_its_fragment,ProcessesThatDiedTests.What_a_process_that_died_skipped_is_none_of_its_own_where_nothing_is_kept,EarlierProcessTests.A_process_that_died_after_it_moved_the_one_before_it_loses_nothing_of_that_one',
 'the-two-are-two': 'ProcessesThatDiedTests.One_that_died_before_its_manifest_is_a_process_like_any_other,ProcessesThatDiedTests.One_that_wrote_half_of_its_files_over_the_ones_before_it_is_known_by_that_half,EarlierProcessTests.A_process_that_died_before_its_manifest_is_known_by_its_fragment,ProcessesThatDiedTests.What_a_process_that_died_skipped_is_none_of_its_own_where_nothing_is_kept,EarlierProcessTests.A_process_that_died_after_it_moved_the_one_before_it_loses_nothing_of_that_one',
 'an-older-one-before-a-newer': 'EarlierProcessTests.A_process_of_an_older_Kronikol_hides_none_before_it,ImportOfProcessesTests.An_older_Kronikols_process_ran_when_its_clock_says,RecordOfProcessesTests.A_last_process_of_an_older_Kronikol_is_a_try_like_any_other',
 'another-reports-fragment-says-all': 'ProcessesThatDiedTests.The_folder_a_report_is_moved_to_is_that_of_the_process_that_wrote_it',
 'its-own-other-report-unsaid': 'ProcessesToldApartTests.The_first_of_two_reports_that_one_process_wrote_is_named_by_the_second',
 'a-day-for-every-id': 'ProcessesToldApartTests.The_steps_of_a_CI_run_are_one_run_however_far_apart_they_ended',
 'a-providers-by-its-head': 'ProcessesToldApartTests.Only_a_providers_own_id_is_one_runs_for_good',
 'an-older-ones-pass-was-another': 'EarlierProcessTests.A_failure_that_an_older_Kronikols_process_had_or_recovered_ran_again',
 'never-ended-is-not-known': 'EarlierProcessTests.A_test_that_never_ended_and_is_reported_as_failed_is_a_failure_that_is_named,ImportOfProcessesTests.A_process_with_a_test_that_never_ended_is_known_in_its_report,EarlierProcessTests.A_test_that_never_ended_goes_over_its_own_row_of_the_line',
 'never-ended-unwritten': 'EarlierProcessTests.A_test_that_never_ended_and_is_reported_as_failed_is_a_failure_that_is_named,ImportOfProcessesTests.A_process_with_a_test_that_never_ended_is_known_in_its_report,EarlierProcessTests.A_test_that_never_ended_goes_over_its_own_row_of_the_line',
 'the-tools-own-host': 'MergePutsProcessesBackTests.The_processes_of_a_suite_that_did_not_run_on_dotnet_are_told_apart_alike,MergePutsProcessesBackTests.One_of_another_language_that_left_its_report_alone_is_an_earlier_try',
 'copies-whatever-came-before': 'ProcessesToldApartTests.Two_shards_whose_last_processes_look_alike_are_two',
 'alike-on-top-is-one-to-a-merge': 'ProcessesToldApartTests.Two_shards_of_an_older_Kronikol_whose_last_processes_look_alike_are_two',
 'an-older-manifest-says-enough': 'ProcessesToldApartTests.Two_shards_of_an_older_Kronikol_whose_last_processes_look_alike_are_two',
 'alike-on-top-is-one-to-record': 'ProcessesToldApartTests.Two_shards_of_an_older_Kronikol_whose_last_processes_look_alike_are_two',
 'alike-on-top-is-one-to-import': 'ProcessesToldApartTests.Two_shards_of_an_older_Kronikol_whose_last_processes_look_alike_are_two',
 'one-folder-has-to-have-all': 'ProcessesToldApartTests.Two_shards_of_an_older_Kronikol_whose_last_processes_look_alike_are_two,ProcessesToldApartTests.One_report_given_twice_is_read_once',
 'beside-is-a-shard': 'ProcessesToldApartTests.A_report_beside_the_one_that_names_it_is_an_earlier_process',
 'beside-in-any-folder': 'ProcessesToldApartTests.A_report_given_in_a_folder_of_its_own_counts_as_it_is',
 'a-gap-unheard-by-a-merge': 'ProcessesToldApartTests.What_a_process_that_is_nowhere_ran_again_stands_in_none_of_the_folders_that_name_it',
 'written-again-counts': 'ProcessesToldApartTests.A_run_that_is_written_again_is_one_run',
 'light-without-its-time': 'MergePutsProcessesBackTests.The_reports_of_a_job_that_ran_its_suite_many_times_are_not_held_together,ProcessesToldApartTests.A_report_beside_the_one_that_names_it_is_an_earlier_process',
 'a-row-by-the-hash-alone': 'ProcessesToldApartTests.A_shards_own_report_beside_an_earlier_merge_that_put_its_failure_back_is_read_once',
 'a-row-of-any-time': 'ProcessesToldApartTests.A_merge_of_a_merge_loses_nothing_of_a_shard_that_ended_with_another',
 'a-merge-over-it-is-the-last': 'MergePutsProcessesBackTests.A_merge_in_the_place_of_a_jobs_report_is_no_process_after_the_ones_kept',
 'its-name-since': 'ProcessesThatDiedTests.A_report_that_was_renamed_where_it_stood_is_not_missing',
 'read-and-forgotten': 'MergePutsProcessesBackTests.A_merge_knows_every_file_it_read',
 'a-page-says-it-made-none': 'MergePutsProcessesBackTests.A_row_put_back_from_the_list_is_said_to_have_calls_that_are_not_here',
 'a-diagram-of-none': 'MergePutsProcessesBackTests.A_row_put_back_from_the_list_is_said_to_have_calls_that_are_not_here',
 'alike-ran-again': 'MergePutsProcessesBackTests.Two_rows_that_look_alike_are_both_kept_and_ran_in_no_two_shards,MergePutsProcessesBackTests.Rows_that_look_alike_from_two_processes_are_two_tests',
 'the-suites-counts-as-one': 'MergePutsProcessesBackTests.What_leaves_a_report_of_two_suites_leaves_its_own_suites_connections',
 'a-system-of-what-is-here': 'MergePutsProcessesBackTests.A_merge_that_knows_it_lacks_scenarios_describes_no_system',
 'may-be-there-unsaid': 'MergePutsProcessesBackTests.What_a_process_passed_is_said_to_be_missing_where_it_is_known_to_be',
 'may-be-there-whatever-recovered': 'MergePutsProcessesBackTests.What_a_process_passed_is_said_to_be_missing_where_it_is_known_to_be',
 'may-be-there-wherever': 'MergePutsProcessesBackTests.What_a_process_passed_is_said_to_be_missing_where_it_is_known_to_be',
 'a-guess-without-a-suite': 'MergeCarriesStableIdsTests.The_id_a_scenario_had_without_a_suite_is_given_where_the_file_says_enough',
 'without-a-suite-as-written': 'MergeCarriesStableIdsTests.The_id_a_scenario_had_without_a_suite_is_given_where_the_file_says_enough',
 'an-older-merge-by-its-ids': 'MergedSuitesTests.What_only_an_older_merge_holds_is_kept,MergedSuitesTests.An_older_merge_whose_results_differ_from_its_shards_is_kept_beside_them',
 'another-name-unsaid': 'ProcessesThatDiedTests.What_a_process_ran_that_left_its_fragment_alone_is_said,MergePutsProcessesBackTests.A_process_that_left_no_report_is_its_own_projects_lack',
 'headless-unsaid': 'ProcessesThatDiedTests.A_folder_whose_last_process_left_no_fragment_is_said_to_lack_it',
 'written-again-is-a-shard': 'ProcessesToldApartTests.A_run_that_is_written_again_is_one_run',
 'ended-before-is-again': 'ProcessesToldApartTests.A_run_goes_over_its_own_line_whatever_the_clock_says,ProcessesToldApartTests.Another_folders_process_is_a_shard_of_the_line',
 'another-legs-row-is-a-try': 'ProcessesToldApartTests.A_run_that_writes_its_own_line_takes_no_other_frameworks_result_for_its_own',
 'import-from-beneath-a-merge': 'MergePutsProcessesBackTests.A_merge_in_the_place_of_a_jobs_report_is_no_process_after_the_ones_kept',
 'import-knows-no-hash': 'EarlierProcessTests.A_test_that_never_ended_and_is_reported_as_failed_is_a_failure_that_is_named,ImportOfProcessesTests.A_process_with_a_test_that_never_ended_is_known_in_its_report,EarlierProcessTests.A_test_that_never_ended_goes_over_its_own_row_of_the_line',
 'import-names-by-name-alone': 'ImportOfProcessesTests.A_line_made_of_the_reports_is_the_one_made_of_the_fragments,ImportOfProcessesTests.What_the_kept_report_of_a_name_that_is_not_on_top_writes_down_is_imported,ProcessesThatDiedTests.A_report_that_was_renamed_where_it_stood_is_not_missing',
 'import-beside-is-a-shard': 'ProcessesToldApartTests.A_report_beside_the_one_that_names_it_is_an_earlier_process',
 'a-fragment-whose-report-is-there': 'MergePutsProcessesBackTests.A_merge_in_the_place_of_a_jobs_report_is_no_process_after_the_ones_kept,ImportOfProcessesTests.A_line_made_of_the_reports_is_the_one_made_of_the_fragments',
 'a-fragment-under-a-merge': 'MergePutsProcessesBackTests.A_merge_in_the_place_of_a_jobs_report_is_no_process_after_the_ones_kept',
 'put-back-by-what-is-said': 'MergeCarriesStableIdsTests.A_failure_put_back_without_its_report_has_the_id_its_run_gave_it,MergePutsProcessesBackTests.An_earlier_merge_left_among_the_inputs_changes_nothing',
 'put-back-by-its-id-alone': 'MergePutsProcessesBackTests.An_earlier_merge_left_among_the_inputs_changes_nothing',
 'no-patience': 'RunRotationTests.A_report_that_is_held_for_a_moment_is_kept',
 'no-durations-say-none': 'RecordOfProcessesTests.A_fragment_without_durations_is_its_processes_all_the_same',
 'unreadable-is-whole': 'MergePutsProcessesBackTests.What_a_damaged_report_failed_is_put_back_by_the_one_that_knows_most_of_it',
 'a-damaged-one-is-found-too-late': 'MergePutsProcessesBackTests.What_a_damaged_report_failed_is_put_back_by_the_one_that_knows_most_of_it',
}
