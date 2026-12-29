"""Puts every deliberate break into the source of a worktree, each behind Mut.At(n), and writes the list of them. python breaks.py <worktree>, which has to be a throwaway checkout"""
import io, os, sys
root = sys.argv[1]
H, Q, T, R = 'src/Kronikol/History/', 'src/Kronikol/Query/', 'src/Kronikol.Tool/', 'src/Kronikol/Reports/'
F, O, L, B, N = H + 'HistoryLedger.FoundSuite.cs', H + 'HistoryLedger.FoundSuite.Owner.cs', H + 'HistoryLedger.cs', H + 'HistoryBridges.cs', H + 'HistoryQuarantine.cs'
text, names, bad = {}, {}, []
def at(n, what, path, a, b):
    if path not in text:
        t = io.open(os.path.join(root, path), encoding='utf-8', newline='').read()
        text[path] = [t.replace('\r\n', '\n'), '\r\n' if '\r\n' in t else '\n']
    t = text[path][0]
    if t.count(a) != 1: bad.append(f'{n}: {t.count(a)} of {a[:100]!r} in {path}'); return
    if n in names: bad.append(f'{n} twice'); return
    text[path][0] = t.replace(a, b.replace('@', f'Mut.At({n})')); names[n] = what

# ── FoundSuite.cs: the ledger's side
at(1, 'no permission needed', F, '|| run.Aliases is not { Count: > 0 } && !own.Entries', '|| !@ && run.Aliases is not { Count: > 0 } && !own.Entries')
at(2, 'whoever wrote the line', F, '=> VersionOf(generator) is not { } version ||', '=> @ || VersionOf(generator) is not { } version ||')
at(10, 'report alone: a line that says so', F, 'if (LinesThatSay(run.Suite).Exists(', 'if (!@ && LinesThatSay(run.Suite).Exists(')
at(11, 'report alone: a line that says other ids', F, 'line.Aliases!.Keys.Any(ids.ContainsKey)', 'line.Aliases!.Keys.Any(id => @ || ids.ContainsKey(id))')
at(12, 'report alone: whatever the ledger holds', F, "_found?.FirstFromBefore() is { } first && ", "_found?.FirstFromBefore() is var first && (@ || first is not null) && ")
at(13, 'report alone: a suite with runs after', F, '?.Entries.Exists(e => e.Line > first) != true ?', '?.Entries.Exists(e => !@ && e.Line > first) != true ?')
at(14, 'report alone: a suite with runs before', F, 'e.Line > first)', 'Mut.At(14) || e.Line > first)') if False else None
at(15, 'every line of the suite asked', F, '.Where(ordinal => lines.Entries[ordinal].HasAliases)', '.Where(ordinal => !@ && lines.Entries[ordinal].HasAliases)')
at(16, 'bridges on every line', F, 'if (run.Bridge is { Count: > 0 })\n            run =', 'if (run.Bridge is { Count: > 0 } && !@)\n            run =')
at(49, 'ids on every line', F, 'return run.Aliases is { Count: > 0 }\n', 'return Mut.At(49) ? run : Mut.At(50) ? run with { Aliases = null } : run.Aliases is { Count: > 0 }\n')
names[50] = 'ids on no line'
at(51, 'ids: not where another claims the runs', F, '_found?.Unrivalled().Latest(window)', '(@ ? _found : _found?.Unrivalled())?.Latest(window)')
at(52, 'ids: however far back', F, 'internal HistoryRun LineOf(HistoryRun run, IEnumerable<string> streams, int window, HistoryAliases? renames)\n    {\n', 'internal HistoryRun LineOf(HistoryRun run, IEnumerable<string> streams, int window, HistoryAliases? renames)\n    {\n        if (@) window = 0;\n')
# ── the reading
at(3, 'a run the suite has a line of', F, '!recorded.Contains(id)', '(@ || !recorded.Contains(id))')
at(4, 'the run being read', F, '!run.IsRecordedAs(id)', '(@ || !run.IsRecordedAs(id))')
at(5, 'a repeated unnamed line', F, '!unnamed.Repeats.Contains(u)', '(@ || !unnamed.Repeats.Contains(u))')
at(6, 'own lines first', F, 'own.Entries[o].Line < unnamed.Entries[u].Line)', '(@ || own.Entries[o].Line < unnamed.Entries[u].Line))')
at(7, 'a repeated own line', F, 'if (!unnamed && from.Repeats', 'if (!@ && !unnamed && from.Repeats')
at(8, 'when a line ended', F, 'if (from.Ends.TryGetValue(ordinal, out var ended))', 'if (from.Ends.TryGetValue(ordinal, out var ended) && !@)')
at(17, 'lines of the suite: another project\'s', F, 'return _own.Entries.Count > 0 || FromBefore().Any();', 'return @ || _own.Entries.Count > 0 || FromBefore().Any();')
at(18, 'runs from before, the oldest first', F, 'return Enumerable.Range(0, _from.Count).Reverse().Where(place => _from[place].Unnamed && IsRead(place, source));', 'return @ ? Enumerable.Range(0, _from.Count).Where(place => _from[place].Unnamed && IsRead(place, source)) : Enumerable.Range(0, _from.Count).Reverse().Where(place => _from[place].Unnamed && IsRead(place, source));')
at(19, 'one project: whatever is left out', F, 'return _from.Count(line => line.Unnamed) == _unnamed.Entries.Count - _unnamed.Repeats.Count\n', 'return (@ || _from.Count(line => line.Unnamed) == _unnamed.Entries.Count - _unnamed.Repeats.Count)\n')
at(21, 'one project: beside another\'s tests', F, 'OwnerOf(entry.Id, source) == Owner.Folder || File.Roster(', '@ || OwnerOf(entry.Id, source) == Owner.Folder || File.Roster(')
at(22, 'prune: every run from before', F, 'IsAmongTheLast: window <= 0 || n < window)', 'IsAmongTheLast: @ || window <= 0 || n < window)')
at(23, 'a repeated line is a run', F, 'is not null : !Lines.Repeats.Contains(place);', 'is not null : @ || !Lines.Repeats.Contains(place);')
at(47, 'ids the suite\'s lines say', F, 'foreach (var run in File.LinesThatSay(Suite, source).Append(_run))', 'foreach (var run in (Mut.At(47) ? [] : File.LinesThatSay(Suite, source)).Append(Mut.At(48) ? _run with { Aliases = null } : _run))')
names[48] = 'ids this run says'
at(24, 'said: renames not followed', F, 'were[was] = !IsRenamed(id) ? id :', 'were[was] = @ || !IsRenamed(id) ? id :')
at(25, 'said: renames followed to the end', F, 'LastOrDefault(now => _holders?.ContainsKey(now) == true)', 'LastOrDefault(now => !@ && _holders?.ContainsKey(now) == true)')
at(31, 'a rename to an id the line holds', F, 'if (held.Contains(next))', 'if (!@ && held.Contains(next))')
at(32, 'a rename to a scenario of its own', F, 'its = ids.Contains(next) ? next :', 'its = !@ && ids.Contains(next) ? next :')
at(33, 'a rename to an id its runs say', F, ': were.GetValueOrDefault(next) ?? its;', ': (@ ? null : were.GetValueOrDefault(next)) ?? its;')
at(26, 'a rename past its own scenario', F, 'were.GetValueOrDefault(next)', 'were.GetValueOrDefault(next)') if False else None
at(27, 'the end of the renames', F, 'return its ?? last;', 'return @ ? last : its ?? last;')
at(28, 'a renamed id is its first', F, '                if (!IsRenamed(id))\n                    return were.GetValueOrDefault(id, id);', '                if (@ || !IsRenamed(id))\n                    return were.GetValueOrDefault(id, id);')
at(34, 'partial as it was recorded', F, 'if (runs[i].RecordedRoster is not null || Suite is null)', 'if (!@ && (runs[i].RecordedRoster is not null || Suite is null))')
at(35, 'partial against a partial run', F, 'if (runs[i].Partial != true)', 'if (@ || runs[i].Partial != true)')
at(120, 'judged again in a ledger of one project', F, 'if (alone && runs.TrueForAll(', 'if (!Mut.At(120) && (Mut.At(121) || alone) && runs.TrueForAll(')
names[121] = 'as recorded beside another project\'s runs'
at(122, 'as recorded in a line of several projects', F, 'run.RecordedRoster is not { } hash || File.Roster(hash)?.Count == run.Results.Length)', '@ || run.RecordedRoster is not { } hash || File.Roster(hash)?.Count == run.Results.Length)')
at(123, 'as recorded after a run with a suite', F, '&& runs.FindLastIndex(run => run.RecordedRoster is not null) <', '&& (@ ? -1 : runs.FindLastIndex(run => run.RecordedRoster is not null)) <')
at(36, 'no rules of the runs from before', F, '.Where(place => _from[place].Unnamed && _unnamed.RuleAt', '.Where(place => !@ && _from[place].Unnamed && _unnamed.RuleAt')
at(37, 'rules however far back', F, 'Latest(Lines.RulesWindow)', 'Latest(@ ? 0 : Lines.RulesWindow)')
at(38, 'no patterns of the runs from before', F, '?? _unnamed.Templates.GetValueOrDefault(hash);', '?? (@ ? null : _unnamed.Templates.GetValueOrDefault(hash));')
at(124, 'a folder of two: any run', F, 'Owner.Scenarios => IsLikeIt(content.Ids, Known(source)) && !IsClaimed(roster, source),', 'Owner.Scenarios => Mut.At(124) || IsLikeIt(content.Ids, Known(source)) && (Mut.At(125) || !IsClaimed(roster, source)),')
names[125] = 'a folder of two: one another claims'
at(126, 'CI: not by most of the project', F, '_ => content.Ids.Count(ids.Contains) * 2 > Known(source).Most ||', '_ => !Mut.At(126) && content.Ids.Count(ids.Contains) * 2 > (Mut.At(127) ? _holders!.Count : Known(source).Most) ||')
names[127] = 'CI: by the run\'s own tests'
at(128, 'CI: not by next to nothing else', F, '|| content.Ids.Count > 0 && AreNearlyAllIn(', '|| !Mut.At(128) && (Mut.At(129) || content.Ids.Count > 0) && AreNearlyAllIn(')
names[129] = 'CI: a line without a test'
at(130, 'other projects\' tests of a line', F, 'if (!whole && !ids.Contains(id))', 'if (!@ && !whole && !ids.Contains(id))')
at(131, 'every holder of a shared name', F, 'if (several && Array.IndexOf(', 'if (!@ && several && Array.IndexOf(')
at(132, 'a shared name is the first one\'s', F, 'candidates.Add(several ? all :', 'candidates.Add(several && !@ ? all :')
at(133, 'a test held twice is another\'s', F, '(inLine[id], _holders?.GetValueOrDefault(id, 1) ?? 1)', '(inLine[id], @ ? 1 : _holders?.GetValueOrDefault(id, 1) ?? 1)')
at(134, 'a test another claims', F, 'claimed.Contains(roster.Ids[i]) ? [] : null', '!@ && claimed.Contains(roster.Ids[i]) ? [] : null')
at(135, 'a line of nothing but claimed tests', F, 'if (candidates.Count > 0 && candidates.TrueForAll(', 'if (!@ && candidates.Count > 0 && candidates.TrueForAll(')
at(39, 'results that differ', F, 'all.Length > 0 && all.All(p => run.ResultAt(p) == run.ResultAt(all[0])) ?', 'all.Length > 0 && (@ || all.All(p => run.ResultAt(p) == run.ResultAt(all[0]))) ?')
at(40, 'the whole line', F, 'return (Whole ? run :', 'return (Whole || @ ? run :')
# ── whose a line is
at(60, 'no folders', O, 'if (HistoryRunBuilder.FolderOf(id) is not { } folder)', 'if (@ || HistoryRunBuilder.FolderOf(id) is not { } folder)')
at(45, 'this run\'s folder', O, '.Append(HistoryRunBuilder.FolderOf(_run.Id))', '.Append(@ ? null : HistoryRunBuilder.FolderOf(_run.Id))')
at(46, 'folders of the suite\'s lines', O, '_own.Entries.Select(e => HistoryRunBuilder.FolderOf(e.Id))', '_own.Entries.Where(_ => !@).Select(e => HistoryRunBuilder.FolderOf(e.Id))')
at(61, 'folders of other suites\' lines', O, 'OtherSuites().SelectMany(suite => suite.Value.Entries).Select(e =>', 'OtherSuites().Where(_ => !@).SelectMany(suite => suite.Value.Entries).Select(e =>')
at(62, 'own folder: another suite ran there', O, 'var shared = Folders().Others.Contains(folder)\n', 'var shared = !@ && Folders().Others.Contains(folder)\n')
at(63, 'own folder: the runs show two', O, '|| isWhole && recorded.FindIndex(', '|| !Mut.At(63) && (Mut.At(64) || isWhole) && recorded.FindIndex(')
names[64] = 'own folder: by a few tests of this project'
at(65, 'own folder: small runs of other tests', O, 'contents[hash].Count * 2 > project.Most && contents[hash].Count(project.Ids.Contains) * 2 <=', '(@ || contents[hash].Count * 2 > project.Most) && contents[hash].Count(project.Ids.Contains) * 2 <=')
at(66, 'own folder: tests that were replaced', O, 'is >= 0 and var other && other < first;', 'is >= 0 and var other && (@ || other < first);')
at(67, 'own folder: none of its tests', O, 'if (!contents.Values.Any(held => held.Overlaps(ids)))', 'if (!@ && !contents.Values.Any(held => held.Overlaps(ids)))')
at(68, 'own folder: a new test alone', O, 'return shared || isWhole ? Owner.Another', 'return @ || shared || isWhole ? Owner.Another')
at(69, 'a folder of another suite', O, '&& !others.Contains(f.Key))', '&& (@ || !others.Contains(f.Key)))')
at(70, 'the last run of a folder, however small', O, 'File.Roster(hash)!.Count * 2 >= most)', '@ || File.Roster(hash)!.Count * 2 >= most)')
at(71, 'a folder another claims', O, 'if (!IsClaimed(File.Roster(last)!, source))', 'if (@ || !IsClaimed(File.Roster(last)!, source))')
at(72, 'new-clone rule beside a folder it knows', O, 'if (alike.Count == 0 && own.All(', 'if (!Mut.At(74) && (Mut.At(72) || alike.Count == 0) && own.All(')
names[74] = 'no new-clone rule'
at(73, 'new-clone rule with runs of its own', O, 'own.All(folder => OwnerOfItsOwn(', 'own.All(folder => @ || OwnerOfItsOwn(')
at(75, 'new-clone rule over two projects', O, 'if (!alike.TrueForAll(', 'if (!@ && !alike.TrueForAll(')
at(44, 'known: not by its own lines', O, '.Take(Window)\n                .Where(hash => File.Roster(hash) is not null)', '.Take(@ ? 0 : Window)\n                .Where(hash => File.Roster(hash) is not null)')
at(42, 'known: not by its own folders', O, 'Folders().Own.Where(folder => OwnerOfItsOwn(folder, source) == Owner.Folder)', 'Folders().Own.Where(folder => !Mut.At(42) && (Mut.At(43) || OwnerOfItsOwn(folder, source) == Owner.Folder))')
names[43] = 'known: by a folder of two'
at(76, 'size counted in positions', O, 'runs.Select(ids => ids.Count).Append(_holders?.Count ?? 0).Max()', '_own.Entries.Select(e => e.Roster is { } h && @ ? File.Roster(h)?.Count ?? 0 : 0).Concat(runs.Select(ids => ids.Count)).Append(_holders?.Count ?? 0).Max()')
at(77, 'a small part of the project', O, '=> held.Count * 2 > project.Most &&', '=> (@ || held.Count * 2 > project.Most) &&')
at(78, 'half as many is enough', O, 'held.Count * 2 > project.Most && AreNearlyAllIn', 'held.Count * 2 > project.Most && AreNearlyAllIn') if False else None
at(79, 'more than half is nearly all', O, '>= held.Count * NearlyAll;', '>= held.Count * (@ ? 0.51 : NearlyAll);')
at(80, 'claims: a rename of the other\'s', O, 'suite.Contains(id) || IsRenamed(id) && ', 'suite.Contains(id) || !@ && IsRenamed(id) && ')
at(81, 'claims: a tie is this one\'s', O, 'count > 0 && count >= ours);', 'count > 0 && (Mut.At(81) ? count > ours : Mut.At(82) || count >= ours));')
names[82] = 'claims: any test in common'
at(83, 'claims in a line: as many tests', O, '.Where(theirs => theirs.Count >= ours.Count ||', '.Where(theirs => Mut.At(84) || !Mut.At(83) && theirs.Count >= ours.Count ||')
names[84] = 'claims in a line: of one that is not there'
at(85, 'claims in a line: tests of its own', O, '|| !theirs.IsSubsetOf(ours))', '|| !@ && !theirs.IsSubsetOf(ours))')
# ── ids and quarantine
at(53, 'ids: said already', B, '&& !said.Contains(pair.Key))', '&& (@ || !said.Contains(pair.Key)))')
at(54, 'ids: never recorded', B, 'needed.Contains(pair.Key) &&', '(@ || needed.Contains(pair.Key)) &&')
at(55, 'ids: what a rename leads to', B, 'foreach (var id in renames is null ? [] : needed.ToArray())', 'foreach (var id in renames is null || @ ? [] : needed.ToArray())')
at(56, 'quarantine: one that lapsed', N, 'var entries = _entries.FindAll(e => e.AppliesOn(date));', 'var entries = _entries.FindAll(e => @ || e.AppliesOn(date));')
at(57, 'quarantine: the earlier id first', N, '            holding[entry.StableId] = entry;\n        return holding;', '            if (@) holding.TryAdd(entry.StableId, entry); else holding[entry.StableId] = entry;\n        return holding;') if False else None
# ── the ledger's lookups
at(90, 'the suite\'s runs without the earlier', L, '_found is { } found && string.Equals(found.Suite, suite', '!@ && _found is { } found && string.Equals(found.Suite, suite')
at(91, 'not judged again', L, '_found?.Judge(prior, this, alone);', 'if (!@) _found?.Judge(prior, this, alone);')
at(92, 'judged as if alone', L, '                    alone = false;', '                    alone = @;')
at(93, 'the suite\'s runs without a window', L, '.Take(Window > 0 ? Window : int.MaxValue)', '.Take(!@ && Window > 0 ? Window : int.MaxValue)')
at(94, 'the last runs, of all branches together', L, 'var before = read.GetValueOrDefault(Entries[place].Stream);', 'var before = @ ? read.Values.Sum() : read.GetValueOrDefault(Entries[place].Stream);')
at(95, 'lines of the suite: its own alone', L, 'lines.Found?.HasLines() != false;', '(@ ? lines.Entries.Count > 0 && lines.Found is null : lines.Found?.HasLines() != false);')
at(96, 'what goes with a position', H + 'HistoryModel.cs', 'p < values.Count && only?.ContainsKey(i) != true ?', 'p < values.Count && (@ || only?.ContainsKey(i) != true) ?')
at(97, 'prune: each kind by a window of its own', H + 'HistoryLedgerCut.cs', 'suite.Where(run => run.Suite.Length == 0 && ofAProject', 'suite.Where(run => !@ && run.Suite.Length == 0 && ofAProject')
at(98, 'prune: a ledger of both kinds not looked for', H + 'HistoryLedgerWriter.cs', 'cut.HoldsRunsOfASuiteAndOfNone ? HistoryLedger', '!@ && cut.HoldsRunsOfASuiteAndOfNone ? HistoryLedger')
at(190, 'the oldest part of a line', H + 'HistoryJson.cs', 'PeekString(line, line.Contains(oldest, StringComparison.Ordinal) ? oldest : "\\"generator\\":\\"")', 'PeekString(line, !Mut.At(190) && line.Contains(oldest, StringComparison.Ordinal) ? oldest : "\\"generator\\":\\"") ?? (Mut.At(191) ? PeekString(line, "\\"generator\\":\\"") : null)')
names[191] = 'a part that names no version'
at(192, 'the oldest part of a run', F, 'IsFromBeforeSuitesWereFound(run.OldestGenerator ?? run.Generator)', 'IsFromBeforeSuitesWereFound((@ ? null : run.OldestGenerator) ?? run.Generator)')
# ── a run in process
C = H + 'HistoryRunContext.cs'
at(100, 'a suite set by hand says ids', C, '?? (string.IsNullOrWhiteSpace(options.SuiteName) && RunSuite', '?? ((@ || string.IsNullOrWhiteSpace(options.SuiteName)) && RunSuite')
at(101, 'no run says ids', C, 'EarlierIds = suiteIsNewlyFound ??', 'EarlierIds = !@ && suiteIsNewlyFound !=  false && suiteIsNewlyFound == true || !@ && suiteIsNewlyFound is null &&')
at(102, 'an ingest is told', C, '&& !options.SuiteMayBeMissing)', '&& (@ || !options.SuiteMayBeMissing))')
at(103, 'told with a suite', C, 'if (suite is null && location.Path is not null', 'if ((Mut.At(103) || suite is null) && (Mut.At(104) || location.Path is not null)')
names[104] = 'told without a history'
at(105, 'the line of a run in process', C, 'var ledgerRun = ledger is null ? run', 'var ledgerRun = ledger is null || @ ? run')
at(106, 'the ledger as the run reads it', C, 'ledger = ledger.For(run, roster, aliases, options.HistoryPartialThreshold);', 'if (!Mut.At(106)) ledger = ledger.For(run, roster, Mut.At(107) ? null : aliases, options.HistoryPartialThreshold);')
names[107] = 'the ledger as read without the renames'
at(108, 'the renames at the line', C, 'ledger.LineOf(run, StreamsReadAgainst(run, verdicts), window, aliases);', 'ledger.LineOf(run, StreamsReadAgainst(run, verdicts), window, @ ? null : aliases);')
A = H + 'HistoryAnalyzer.cs'
at(109, 'quarantine: under today\'s id alone', A, 'quarantine?.Holding(saying,', 'quarantine?.Holding(@ ? [] : saying,')
at(110, 'ids: by this run alone', A, 'aliases = HistoryAliases.With(aliases, saying);', 'aliases = HistoryAliases.With(aliases, @ ? [current] : saying);')
at(111, 'stable never failed', A, ': failures == 0 ? $"passed in every', ': @ || failures == 0 ? $"passed in every')
# ── the probe
S = R + 'RunSuite.cs'
at(140, 'the name as typed', S, 'return Suite(depsFiles.FirstOrDefault(file => string.Equals(file, name, StringComparison.Ordinal))\n                     ?? depsFiles.FirstOrDefault(file => string.Equals(file, name, StringComparison.OrdinalIgnoreCase)));',
   "var beside = (Mut.At(141) ? null : depsFiles.FirstOrDefault(file => string.Equals(file, name, StringComparison.Ordinal))) ?? depsFiles.FirstOrDefault(file => string.Equals(file, name, StringComparison.OrdinalIgnoreCase));\n        return Mut.At(140) && beside is not null ? name : Mut.At(142) && beside is null ? name : Mut.At(143) ? beside : Suite(beside);")
names[141] = 'any case before the exact one'; names[142] = 'a file that is not beside the tests'; names[143] = 'a runner\'s name'
at(144, 'the separator', S, "Split(';',", "Split(@ ? ':' : ';',")
at(145, 'a single-file program', S, 'if (bundled && Suite(entryAssembly) is { } program)', 'if (!@ && bundled && Suite(entryAssembly) is { } program)')
at(146, 'a suite that was found before', S, 'answer is { Name: { } found, NameBefore: null } &&', 'answer is { Name: { } found } && (@ || answer.NameBefore is null) &&')
at(147, 'whatever the suite is called', S, '&& string.Equals(suite, found, StringComparison.Ordinal);', '&& (@ || string.Equals(suite, found, StringComparison.Ordinal));')
# ── the queries
G, J, I = Q + 'QueryCommand.Search.cs', Q + 'QueryCommand.History.cs', Q + 'ReportIndex.cs'
at(150, 'diff: ids that do not come out', G, 'GroupBy(s => string.Equals(s.StableIdUnder(named.Suite), s.StableId, StringComparison.Ordinal) ?', 'GroupBy(s => @ || string.Equals(s.StableIdUnder(named.Suite), s.StableId, StringComparison.Ordinal) ?')
at(151, 'diff: a few in common', G, 'if (withNone.Keys.Count(unnamed.ContainsKey) * 2 <=', 'if (!@ && withNone.Keys.Count(unnamed.ContainsKey) * 2 <=')
at(152, 'history: the one suite', J, 'is [var only] && ledger.LatestRun(only) is { } last && ledger.For(', 'is [var only] && !Mut.At(152) && ledger.LatestRun(only) is { } last && (Mut.At(153) || ledger.For(')
if J in text: text[J][0] = text[J][0].replace('.IsOneProjects)\n', '.IsOneProjects))\n')
names[153] = 'history: the one suite over another\'s runs'
at(154, 'history --run: the runs from before', J, 'if (ledger.LatestRun(suite) is { } newest)', 'if (!@ && ledger.LatestRun(suite) is { } newest)')
at(155, 'history <report> --run: the runs from before', J, 'ledger = ledger.For(runs[0].Run, runs[0].Roster, ReportHistory.AliasesBeside(ledgerPath));', 'if (!@) ledger = ledger.For(runs[0].Run, runs[0].Roster, ReportHistory.AliasesBeside(ledgerPath));')
at(156, 'a report from before', J, 'if (suite is null || HistoryLedger.IsFromBeforeSuitesWereFound(index.KronikolVersion))', 'if (suite is null || !@ && HistoryLedger.IsFromBeforeSuitesWereFound(index.KronikolVersion))')
at(157, 'a report whose ids do not come out', J, 'scenarios.Where(s => string.Equals(s.StableIdUnder(suite), s.StableId, StringComparison.Ordinal))', 'scenarios.Where(s => @ || string.Equals(s.StableIdUnder(suite), s.StableId, StringComparison.Ordinal))')
at(158, 'a report without its fragment', J, 'run = ledger.WithEarlierIds(run, roster);', 'if (!@) run = ledger.WithEarlierIds(run, roster);')
at(159, 'rules of the runs from before', J, 'ledger.For(run, roster).RulesOf(run.Suite));', '(@ ? ledger : ledger.For(run, roster)).RulesOf(run.Suite));')
at(160, 'who wrote an imported report', J, 'Generator = index.KronikolVersion,', 'Generator = @ ? null : index.KronikolVersion,')
at(162, 'the name an id is from', I, 'StableIdName is { } key\n            ?', 'StableIdName is { } key && !@\n            ?')
at(163, 'an id keyed by its outline', I, 'this is { KeyedByOutline: true, OutlineId: { } outline } ? outline : Name', '!@ && this is { KeyedByOutline: true, OutlineId: { } outline } ? outline : Name')
at(164, 'the feature\'s name an id is from', I, 'Compute(suite, FeatureStableIdName ?? FeatureName, !Mut', 'Compute(suite, @ ? FeatureName : FeatureStableIdName ?? FeatureName, !Mut')
# ── the commands
K, M, E = T + 'HistoryCommand.cs', T + 'HistoryCommand.Maintenance.cs', T + 'MergeCommand.cs'
at(170, 'record: the ledger as the run reads it', K, 'var asRead = HistoryLedgerReader.Read(ledger, DefaultWindow).Ledger?.For(', 'var asRead = @ ? HistoryLedgerReader.Read(ledger, DefaultWindow).Ledger : HistoryLedgerReader.Read(ledger, DefaultWindow).Ledger?.For(')
at(171, 'record: the renames at the line', K, 'DefaultWindow, LoadAliasesOrNull(ledger));', 'DefaultWindow, @ ? null : LoadAliasesOrNull(ledger));')
at(172, 'record: the line', K, 'if (asRead is not null)\n                line = asRead.LineOf(', 'if (asRead is not null && !@)\n                line = asRead.LineOf(')
at(173, 'record: the rules', K, 'held.For(f.Fragment.Run, f.Fragment.Roster).RulesOf(', '(@ ? held : held.For(f.Fragment.Run, f.Fragment.Roster)).RulesOf(')
at(174, 'import: the ledger as the run reads it', M, 'var asRead = held?.For(', 'var asRead = @ ? held : held?.For(')
at(175, 'import: the renames at the line', M, 'DefaultWindow, LoadAliasesOrNull(ledgerPath));', 'DefaultWindow, @ ? null : LoadAliasesOrNull(ledgerPath));')
at(176, 'import: the line', M, 'if (asRead is not null)\n                line = asRead.LineOf(', 'if (asRead is not null && !@)\n                line = asRead.LineOf(')
at(177, 'import: a report without raw calls', M, '[.. attempts.Select(attempt => held is null\n', '[.. attempts.Select(attempt => held is null || @ && attempt.RawCalls is null\n')
at(178, 'import: who read a CTRF document', M, 'Generator = Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch ?? Env("branchName")', 'Generator = @ ? null : Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch ?? Env("branchName")')
at(179, 'import: who read Allure results', M, 'Generator = Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch, Commit', 'Generator = @ ? null : Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch, Commit')
at(180, 'gate: a newer report', M, 'if (NewerThanTool(index.KronikolVersion))', 'if (!@ && NewerThanTool(index.KronikolVersion))')
at(181, 'doctor: runs from before', M, 'Line(true, $"{Counted(before, "run")}', 'Line(!@, $"{Counted(before, "run")}')
at(182, 'doctor: today\'s runs without', M, 'Line(false, $"{Counted(nameless, "run")}', 'Line(@, $"{Counted(nameless, "run")}')
at(183, 'doctor: a quarantine from before', M, 'if (moved.Count > 0)', 'if (!@ && moved.Count > 0)')
at(184, 'rename: a quarantine left behind', M, 'if (LoadQuarantineOrNull(ledgerPath)?.Entries.Any(', 'if (!@ && LoadQuarantineOrNull(ledgerPath)?.Entries.Any(')
at(185, 'merge: what the ids would be', E, 'IdsWithNoSuite = its.Suite is null ||', 'IdsWithNoSuite = @ || its.Suite is null ||')
at(186, 'merge: of shards from before', E, 'its.Suite is null || History.HistoryLedger.IsFromBeforeSuitesWereFound(merged.KronikolVersion) ?', 'its.Suite is null || !@ && History.HistoryLedger.IsFromBeforeSuitesWereFound(merged.KronikolVersion) ?')
at(187, 'ids: of a feature that names its suite', R + 'ScenarioStableId.cs', '=> For(null, FeatureKey(feature), scenario);', '=> @ ? For(null, feature, scenario) : For(null, FeatureKey(feature), scenario);')
at(188, 'an ingest', 'src/Kronikol/Ingestion/IngestPipeline.cs', 'options with { SuiteMayBeMissing = true }', 'options with { SuiteMayBeMissing = !@ }')

# ── a run that still has no suite
at(200, 'no suite: every line as it is', F, 'if (roster is null || !_lines.Any(suite =>', 'if (@ || roster is null || !_lines.Any(suite =>')
at(201, 'no suite: its own project takes its tests away', O, '_others ??= Rivals(source).FindAll(suite => HadBy(', '_others ??= Rivals(source).FindAll(suite => @ || HadBy(')
at(202, 'no suite: a test both have', O, 'theirs.ExceptWith(HadBy([.. _holders!.Keys], roster));', 'if (!Mut.At(202)) theirs.ExceptWith(Mut.At(205) ? _holders!.Keys : HadBy([.. _holders!.Keys], roster));')
names[205] = 'no suite: a test both had, renamed'
at(203, 'no suite: a line of nothing', O, 'if (positions.Length == 0)\n                return null;', 'if (positions.Length == 0 && !@)\n                return null;')
at(204, 'no suite: partial as it was recorded', F, 'if (!Mut.At(34) && (runs[i].RecordedRoster is not null || Suite is null))', 'if (!Mut.At(34) && (runs[i].RecordedRoster is not null || !@ && Suite is null))')

if bad: sys.exit('\n'.join(bad))
# The random worlds flush a ledger a hundred times each: in a sweep nothing is lost by leaving that to the system.
for path in list(text):
    text[path][0] = text[path][0].replace('Flush(flushToDisk: true)', 'Flush(flushToDisk: !Mut.NoFsync)')
for path, (t, nl) in text.items():
    io.open(os.path.join(root, path), 'w', encoding='utf-8', newline='').write(t.replace('\n', nl))
io.open(os.path.join(root, 'src/Kronikol/Mut.cs'), 'w', encoding='utf-8').write('''namespace Kronikol;

/// <summary>Deliberate breaks.</summary>
internal static class Mut
{
    private static readonly int Set = int.TryParse(System.Environment.GetEnvironmentVariable("KRONIKOL_MUTANT"), out var n) ? n : 0;
    internal static bool At(int n) => Set == n;
    internal static readonly bool NoFsync = System.Environment.GetEnvironmentVariable("KRONIKOL_NO_FSYNC") == "1";
}
''')
io.open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'breaks.tsv'), 'w', encoding='utf-8').write(''.join(f'{n}\t{w}\n' for n, w in sorted(names.items())))
print(len(names), 'breaks')
