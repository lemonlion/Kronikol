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
at(1, 'no permission needed', F, '|| run.Aliases is not { Count: > 0 } && !SaysIds(run.Suite))', '|| !@ && run.Aliases is not { Count: > 0 } && !SaysIds(run.Suite))')
at(2, 'whoever wrote the line', F, '=> VersionOf(generator) is not { } version ||', '=> @ || VersionOf(generator) is not { } version ||')
at(14, 'report alone: a suite with runs before', F, 'e.Line > first)', 'Mut.At(14) || e.Line > first)') if False else None
at(15, 'every line of the suite asked', F, '.Where(ordinal => lines.Entries[ordinal].HasAliases && isAsked(', '.Where(ordinal => !@ && lines.Entries[ordinal].HasAliases && isAsked(')
at(16, 'bridges on every line', F, 'if (run.Bridge is { Count: > 0 })\n            run =', 'if (run.Bridge is { Count: > 0 } && !@)\n            run =')
at(49, 'ids on every line', F, 'return run.Aliases is { Count: > 0 }\n', 'return Mut.At(49) ? run : Mut.At(50) ? run with { Aliases = null } : run.Aliases is { Count: > 0 }\n')
names[50] = 'ids on no line'
at(51, 'ids: not where another claims the runs', F, '_found?.Unrivalled().Latest(window)', '(@ ? _found : _found?.Unrivalled())?.Latest(window)')
at(52, 'ids: however far back', F, 'internal HistoryRun LineOf(HistoryRun run, IEnumerable<string> streams, int window, HistoryAliases? renames)\n    {\n', 'internal HistoryRun LineOf(HistoryRun run, IEnumerable<string> streams, int window, HistoryAliases? renames)\n    {\n        if (@) window = 0;\n')
# ── the reading
at(3, 'a run the suite has a line of', F, '&& !_recorded.Contains(id) &&', '&& (@ || !_recorded.Contains(id)) &&')
at(4, 'the run being read', F, '&& !_run.IsRecordedAs(id);', '&& (@ || !_run.IsRecordedAs(id));')
at(5, 'a repeated unnamed line', F, '!unnamed.Repeats.Contains(u)', '(@ || !unnamed.Repeats.Contains(u))')
at(6, 'own lines first', F, 'own.Entries[o].Line < unnamed.Entries[u].Line)', '(@ || own.Entries[o].Line < unnamed.Entries[u].Line))')
at(7, 'a repeated own line', F, 'if (!unnamed && from.Repeats', 'if (!@ && !unnamed && from.Repeats')
at(8, 'when a line ended', F, 'if (from.Ends.TryGetValue(ordinal, out var ended))', 'if (from.Ends.TryGetValue(ordinal, out var ended) && !@)')
at(17, 'lines of the suite: another project\'s', F, 'return _own.Entries.Count > 0 || FromBefore().Any();', 'return @ || _own.Entries.Count > 0 || FromBefore().Any();')
at(18, 'runs from before, the oldest first', F, 'return Enumerable.Range(0, _from.Count).Reverse().Where(place => _from[place].Unnamed && IsRead(place, source));', 'return @ ? Enumerable.Range(0, _from.Count).Where(place => _from[place].Unnamed && IsRead(place, source)) : Enumerable.Range(0, _from.Count).Reverse().Where(place => _from[place].Unnamed && IsRead(place, source));')
at(19, 'one project: whatever is left out', F, 'MayBeOurs(entry) && (OwnerOf(entry.Id, source)', '(@ && entry.RosterFromBefore is not null || MayBeOurs(entry)) && (OwnerOf(entry.Id, source)')
at(21, 'one project: beside another\'s tests', F, 'OwnerOf(entry.Id, source) == Owner.Folder || File.Roster(', '@ || OwnerOf(entry.Id, source) == Owner.Folder || File.Roster(')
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
at(34, 'partial as it was recorded', F, ': isFromBefore || Suite is null)\n', ': !@ && (isFromBefore || !Mut.At(204) && Suite is null))\n')
at(35, 'partial against a partial run', F, 'if (runs[i].Partial != true)', 'if (@ || runs[i].Partial != true)')
at(120, 'judged again in a ledger of one project', F, 'var stands = IsAlone() && runs.TrueForAll(', 'var stands = !Mut.At(120) && (Mut.At(121) || IsAlone()) && runs.TrueForAll(')
names[121] = 'as recorded beside another project\'s runs'
at(122, 'as recorded in a line of several projects', F, 'run.RecordedRoster is not { } hash || File.Roster(hash)?.Count == run.Results.Length)', '@ || run.RecordedRoster is not { } hash || File.Roster(hash)?.Count == run.Results.Length)')
at(123, 'as recorded after a run with a suite', F, '&& runs.FindLastIndex(run => run.RecordedRoster is not null) <', '&& (@ ? -1 : runs.FindLastIndex(run => run.RecordedRoster is not null)) <')
at(36, 'no rules of the runs from before', F, '.Where(place => _from[place].Unnamed && _unnamed.Made', '.Where(place => !@ && _from[place].Unnamed && _unnamed.Made')
at(37, 'rules however far back', F, 'Latest(Lines.RulesWindow)', 'Latest(@ ? 0 : Lines.RulesWindow)')
at(38, 'no patterns of the runs from before', F, '?? _unnamed.Templates.GetValueOrDefault(hash);', '?? (@ ? null : _unnamed.Templates.GetValueOrDefault(hash));')
at(39, 'results that differ', F, 'all.Length > 0 && all.All(p => run.ResultAt(p) == run.ResultAt(all[0])) ?', 'all.Length > 0 && (@ || all.All(p => run.ResultAt(p) == run.ResultAt(all[0]))) ?')
at(40, 'the whole line', F, 'return (Whole ? run :', 'return (Whole || @ ? run :')
# ── whose a line is
at(60, 'no folders', O, 'if (HistoryRunBuilder.FolderOf(id) is not { } folder ||', 'if (@ || HistoryRunBuilder.FolderOf(id) is not { } folder ||')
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
# ── ids and quarantine
at(53, 'ids: said already', B, '&& !said.Contains(pair.Key))', '&& (@ || !said.Contains(pair.Key)))')
at(54, 'ids: never recorded', B, 'needed.Contains(pair.Key) &&', '(@ || needed.Contains(pair.Key)) &&')
at(55, 'ids: what a rename leads to', B, 'foreach (var id in renames is null ? [] : needed.ToArray())', 'foreach (var id in renames is null || @ ? [] : needed.ToArray())')
at(56, 'quarantine: one that lapsed', N, 'var entries = _entries.FindAll(e => e.AppliesOn(date));', 'var entries = _entries.FindAll(e => @ || e.AppliesOn(date));')
at(57, 'quarantine: the earlier id first', N, '            holding[entry.StableId] = entry;\n        return holding;', '            if (@) holding.TryAdd(entry.StableId, entry); else holding[entry.StableId] = entry;\n        return holding;') if False else None
# ── the ledger's lookups
at(90, 'the suite\'s runs without the earlier', L, '_found is { } found && string.Equals(found.Suite, suite', '!@ && _found is { } found && string.Equals(found.Suite, suite')
at(91, 'partial as recorded, whoever reads', L, '_found?.Judge(prior, this);', 'if (!@) _found?.Judge(prior, this);')
at(92, 'one project: a few tests from another folder', F, '&& _unnamed.Entries.TrueForAll(entry => OwnerOf(entry.Id, source) != Owner.Another);', '&& (@ || _unnamed.Entries.TrueForAll(entry => OwnerOf(entry.Id, source) != Owner.Another));')
at(93, 'the suite\'s runs without a window', L, '.Take(Window > 0 ? Window : int.MaxValue)', '.Take(!@ && Window > 0 ? Window : int.MaxValue)')
at(94, 'the last runs, of all branches together', L, 'var before = read.GetValueOrDefault(Entries[place].Stream);', 'var before = @ ? read.Values.Sum() : read.GetValueOrDefault(Entries[place].Stream);')
at(95, 'lines of the suite: its own alone', L, 'lines.Found?.HasLines() != false;', '(@ ? lines.Entries.Count > 0 && lines.Found is null : lines.Found?.HasLines() != false);')
at(96, 'what goes with a position', H + 'HistoryModel.cs', 'p < values.Count && only?.ContainsKey(i) != true ?', 'p < values.Count && (@ || only?.ContainsKey(i) != true) ?')
at(190, 'the oldest part of a line', H + 'HistoryJson.cs', 'return HistoryLedger.IsFromBeforeSuitesWereFound(PeekString(line, line.Contains(oldest, StringComparison.Ordinal) ? oldest : "\\"generator\\":\\""))', 'return HistoryLedger.IsFromBeforeSuitesWereFound(PeekString(line, !Mut.At(190) && line.Contains(oldest, StringComparison.Ordinal) ? oldest : "\\"generator\\":\\"") ?? (Mut.At(191) ? PeekString(line, "\\"generator\\":\\"") : null))')
names[191] = 'a part that names no version'
at(192, 'the oldest part of a run', F, 'IsFromBeforeSuitesWereFound(run.OldestGenerator ?? run.Generator)', 'IsFromBeforeSuitesWereFound((@ ? null : run.OldestGenerator) ?? run.Generator)')
# ── a run in process
C = H + 'HistoryRunContext.cs'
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
at(150, 'diff: ids that do not come out', 'src/Kronikol/Query/QueryCommand.Search.cs', 'string.Equals(scenario.StableIdUnder(scenario.Suite), scenario.StableId, StringComparison.Ordinal) ?', '@ || string.Equals(scenario.StableIdUnder(scenario.Suite), scenario.StableId, StringComparison.Ordinal) ?')
at(151, 'diff: a few in common', 'src/Kronikol/Query/QueryCommand.Search.cs', 'ids.Count(without.Contains) * 2 > Math.Min(ids.Count, without.Count))', '(@ || ids.Count(without.Contains) * 2 > Math.Min(ids.Count, without.Count)))')
at(152, 'history: the one suite', J, 'is [var only] && ledger.LatestRun(only) is { } last && ledger.For(', 'is [var only] && !Mut.At(152) && ledger.LatestRun(only) is { } last && (Mut.At(153) || ledger.For(')
if J in text: text[J][0] = text[J][0].replace('.IsOneProjects)\n', '.IsOneProjects))\n')
names[153] = 'history: the one suite over another\'s runs'
at(154, 'history --run: the runs from before', J, 'if (ledger.LatestRun(suite) is { } newest)', 'if (!@ && ledger.LatestRun(suite) is { } newest)')
at(155, 'history <report> --run: the runs from before', J, 'ledger = ledger.For(runs[0].Run, runs[0].Roster, HistoryAliases.Beside(ledgerPath));', 'if (!@) ledger = ledger.For(runs[0].Run, runs[0].Roster, HistoryAliases.Beside(ledgerPath));')
at(157, 'a report whose ids do not come out', J, 'scenarios.Where(s => string.Equals(s.StableIdUnder(suite), s.StableId, StringComparison.Ordinal))', 'scenarios.Where(s => @ || string.Equals(s.StableIdUnder(suite), s.StableId, StringComparison.Ordinal))')
at(159, 'rules of the runs from before', J, 'ledger.For(run, roster, aliases).RulesOf(run.Suite));', '(@ ? ledger : ledger.For(run, roster, aliases)).RulesOf(run.Suite));')
at(162, 'the name an id is from', I, 'StableIdName is { } key\n            ?', 'StableIdName is { } key && !@\n            ?')
at(163, 'an id keyed by its outline', I, 'this is { KeyedByOutline: true, OutlineId: { } outline } ? outline : Name', '!@ && this is { KeyedByOutline: true, OutlineId: { } outline } ? outline : Name')
at(164, 'the feature\'s name an id is from', I, 'Compute(suite, FeatureStableIdName ?? FeatureName, !Mut', 'Compute(suite, @ ? FeatureName : FeatureStableIdName ?? FeatureName, !Mut')
# ── the commands
K, M, E = T + 'HistoryCommand.cs', T + 'HistoryCommand.Maintenance.cs', T + 'MergeCommand.cs'
at(170, 'record: the ledger as the run reads it', K, 'var asRead = session.Ledger.For(run, roster,', 'var asRead = @ ? session.Ledger : session.Ledger.For(run, roster,')
at(171, 'record: the renames at the line', K, 'DefaultWindow, LoadAliasesOrNull(ledger));', 'DefaultWindow, @ ? null : LoadAliasesOrNull(ledger));')
at(172, 'record: the line', K, '            line = asRead.LineOf(', '            if (!@) line = asRead.LineOf(')
at(173, 'record: the rules', K, 'session.Ledger.For(f.Fragment.Run, f.Fragment.Roster, LoadAliasesOrNull(ledger)).RulesOf(', '(@ ? session.Ledger : session.Ledger.For(f.Fragment.Run, f.Fragment.Roster, LoadAliasesOrNull(ledger))).RulesOf(')
at(174, 'import: the ledger as the run reads it', M, 'var asRead = held?.For(', 'var asRead = @ ? held : held?.For(')
at(175, 'import: the renames at the line', M, 'DefaultWindow, LoadAliasesOrNull(ledgerPath));', 'DefaultWindow, @ ? null : LoadAliasesOrNull(ledgerPath));')
at(176, 'import: the line', M, 'if (asRead is not null)\n                line = asRead.LineOf(', 'if (asRead is not null && !@)\n                line = asRead.LineOf(')
at(178, 'import: who read a CTRF document', M, 'Generator = Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch ?? Env("branchName")', 'Generator = @ ? null : Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch ?? Env("branchName")')
at(179, 'import: who read Allure results', M, 'Generator = Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch, Commit', 'Generator = @ ? null : Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch, Commit')
at(180, 'gate: a newer report', M, 'if (NewerThanTool(index.KronikolVersion))', 'if (!@ && NewerThanTool(index.KronikolVersion))')
at(181, 'doctor: runs from before', M, 'Line(true, $"{Counted(before, "run")}', 'Line(!@, $"{Counted(before, "run")}')
at(182, 'doctor: today\'s runs without', M, 'Line(false, $"{Counted(nameless, "run")}', 'Line(@, $"{Counted(nameless, "run")}')
at(183, 'doctor: a quarantine from before', M, 'if (moved.Count > 0)', 'if (!@ && moved.Count > 0)')
at(184, 'rename: a quarantine left behind', M, 'if (LoadQuarantineOrNull(ledgerPath)?.Entries.Any(', 'if (!@ && LoadQuarantineOrNull(ledgerPath)?.Entries.Any(')
at(187, 'ids: of a feature that names its suite', R + 'ScenarioStableId.cs', '=> For(null, FeatureKey(feature), scenario);', '=> @ ? For(null, feature, scenario) : For(null, FeatureKey(feature), scenario);')
at(188, 'an ingest', 'src/Kronikol/Ingestion/IngestPipeline.cs', 'options with { SuiteMayBeMissing = true }', 'options with { SuiteMayBeMissing = !@ }')

# ── a run that still has no suite
at(200, 'no suite: every line as it is', F, 'if (roster is null || !_lines.Keys.Any(suite =>', 'if (@ || roster is null || !_lines.Keys.Any(suite =>')
at(203, 'no suite: a line of nothing', O, 'if (positions.Length == 0)\n                return null;', 'if (positions.Length == 0 && !@)\n                return null;')
names[204] = 'no suite: partial as it was recorded'

# ── the second review: a report says it itself, copies of a test on one line, quarantines, the newest run
G, V, C = R + 'ReportGenerator.cs', R + 'Merge/MergeableReportMerger.cs', H + 'HistoryLedgerCut.cs'
at(300, 'a suite set by hand is newly found', R + 'RunSuite.cs', 'string.IsNullOrWhiteSpace(options.SuiteName) && IsNewlyFound(suite) ?', '(@ || string.IsNullOrWhiteSpace(options.SuiteName)) && IsNewlyFound(suite) ?')
at(301, 'the data file does not say it', G, 'if (release is not null)\n            data["suiteFoundSince"]', 'if (release is not null && !@)\n            data["suiteFoundSince"]')
at(302, 'a merge of one suite does not say it', V, 'SuiteFoundSince = several ? null :', 'SuiteFoundSince = several || @ ? null :')
at(303, 'a merge does not say it of each part', V, 'suite.Select(of => of.Part.FoundSince).FirstOrDefault(since => since is not null), History', 'suite.Select(of => @ ? null : of.Part.FoundSince).FirstOrDefault(since => since is not null), History')
at(304, 'a part by the first report\'s version', V, 'History.HistoryVersions.Oldest(suite.Select(of => of.Part.KronikolVersion))', '(@ ? null : History.HistoryVersions.Oldest(suite.Select(of => of.Part.KronikolVersion)))')
at(305, 'query: a report is not asked', 'src/Kronikol/Query/QueryCommand.History.cs', 'if (suite is null || (!index.SeveralSuites ?', 'if (@ || suite is null || (!index.SeveralSuites ?')
at(306, 'query: a part\'s own version', 'src/Kronikol/Query/QueryCommand.History.cs', 'Generator = (index.SeveralSuites ?', 'Generator = (!@ && index.SeveralSuites ?')
at(308, 'merge: a report is not asked', 'src/Kronikol.Tool/MergeCommand.cs', 'RulesBefore(its.FoundSince is not null)', 'RulesBefore(!@ && its.FoundSince is not null)')
at(309, 'query: the newest run with a suite', 'src/Kronikol/Query/QueryCommand.History.cs', 'if (!Mut.At(154) && ledger.LatestRun(suite) is { } newest)', 'if ((options.Run is not null || !@) && !Mut.At(154) && ledger.LatestRun(suite) is { } newest)')
at(310, 'query: --sid of before', 'src/Kronikol/Query/QueryCommand.History.cs', '?? subjects.FirstOrDefault(s => ledger.RunsThatSay(run)', '?? subjects.FirstOrDefault(s => !@ && ledger.RunsThatSay(run)')
at(311, 'quarantine: one from before after a lapsed one', H + 'HistoryQuarantine.cs', '&& !made.Contains(now) &&', '&& (@ || !made.Contains(now)) &&')
at(312, 'quarantine: whatever the run says', H + 'HistoryAnalyzer.cs', '(run, id) => !ReferenceEquals(run, current) ||', '(run, id) => @ || !ReferenceEquals(run, current) ||')
at(313, 'quarantine: never by the run\'s word', F, '=> _found?.MayHaveHad(id) ?? true;', '=> !@ && (_found?.MayHaveHad(id) ?? true);')
at(314, 'release: today\'s id alone', 'src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'var ids = ledger?.EarlierIds() ?? [];', 'var ids = (@ ? null : ledger)?.EarlierIds() ?? [];')
at(315, 'release: the others lose it', 'src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'its.Where(known => known.Now != id &&', 'its.Where(known => !@ && known.Now != id &&')
at(316, 'rename: the hint by today\'s id', 'src/Kronikol.Tool/HistoryCommand.Maintenance.cs', 'EarlierIdsIn(ledgerPath).Where(known => known.Now == oldId)', 'EarlierIdsIn(ledgerPath).Where(known => !@ && known.Now == oldId)')
at(319, 'a rename of another suite\'s', O, 'if (!IsRenamed(id))\n                return !saidBy', 'if (@ || !IsRenamed(id))\n                return !saidBy')
at(320, 'claims: a tie is this one\'s', O, 'claim.Value.All >= look.Ours && (long)claim.Value.All * 2 * Math', '(@ ? claim.Value.All > look.Ours : claim.Value.All >= look.Ours) && (Mut.At(371) ? 1_000_000L : (long)claim.Value.All * 2) * Math')
at(321, 'claims in a line: as many tests', O, '|| HasAsGoodAClaim(claim, look, source))\n                .Select(', '|| !Mut.At(321) && HasAsGoodAClaim(claim, look, source))\n                .Select(')
at(323, 'a line without most of the project', O, 'if (look.Ours * 2 <= known.Most && (look.Tests', 'if (!@ && look.Ours * 2 <= known.Most && (look.Tests')
at(324, 'a small line of known tests', O, 'look.Known < look.Tests * NearlyAll) || (_isUnrivalled', '(@ || look.Known < look.Tests * NearlyAll)) || (_isUnrivalled')
at(325, 'copies: everything is accounted for', O, 'var isAccountedFor = held.Keys.All(id => known', 'var isAccountedFor = @ || held.Keys.All(id => known')
at(326, 'copies: nothing is accounted for', O, '(!IsMore(id) || isAccountedFor &&', '(!IsMore(id) || !Mut.At(326) && isAccountedFor &&')
at(327, 'copies: one leg', O, 'var legs = TimesOver([.. held.Where(', 'var legs = @ ? 1 : TimesOver([.. held.Where(')
at(328, 'copies: as many as the run has', O, 'bool IsMore(string id) => held[id] > legs * RowsOf(content.Now(id));', 'bool IsMore(string id) => @ ? held[id] > (_holders?.GetValueOrDefault(content.Now(id), 1) ?? 1) : held[id] > legs * RowsOf(content.Now(id));')
at(329, 'copies: a claimed one', O, 'bool IsOurs(string id) => !IsClaimed(id) &&', 'bool IsOurs(string id) => (@ || !IsClaimed(id)) &&')
at(330, 'copies: the first one\'s result', O, 'taken[i] = [.. its];', 'taken[i] = @ ? [i] : [.. its];')
at(331, 'copies: a claimed one held once', O, 'its.ForEach(i => taken[i] = []);', 'its.ForEach(i => taken[i] = @ ? null : []);')
at(332, 'a line in which nothing is known', O, 'if (taken.Count > 0 && taken.Values.All(candidates => candidates is []))', 'if (!@ && taken.Count > 0 && taken.Values.All(candidates => candidates is []))')
at(334, 'rows: of every leg', O, '/ (_legs ??= _holders is', '/ (@ ? 1 : _legs ??= _holders is')
at(336, 'no suite: a test both have', O, '_holders!.ContainsKey(id) || IsRenamed(id) && Renames(id).Any(_holders.ContainsKey) ||', '!Mut.At(336) && _holders!.ContainsKey(id) || !Mut.At(337) && IsRenamed(id) && Renames(id).Any(_holders!.ContainsKey) ||')
at(338, 'a run called partial that is as large as any: whole without asking', F, '{ Partial = full is not null && full.Hash', '{ Partial = !(@ && stands) && full is not null && full.Hash')
at(339, 'a run called partial that is as large as any: never asked again', F, 'stands ? isFromBefore && runs[i].Partial', 'stands ? !@ && isFromBefore && runs[i].Partial')
at(340, 'a run called partial: asked again whatever it holds', F, 'runs[i].Results.Length >= most', '(@ || runs[i].Results.Length >= most)')
at(341, 'a run asked for by name: as its line calls it', 'src/Kronikol/Query/QueryCommand.History.cs', 'run = ledger.Judged(run);', 'if (!@) run = ledger.Judged(run);')
at(342, 'a run asked for by name: against the one before it alone', F, 'PriorRuns(run, run.Stream, new HistoryAnalysisOptions().Window, andItself: true)[^1]', 'PriorRuns(run, run.Stream, @ ? 2 : new HistoryAnalysisOptions().Window, andItself: true)[^1]')
at(343, 'the others that had an id: this suite among them', O, 'Suite is not null && its.Contains(Suite) ?', '!@ && Suite is not null && its.Contains(Suite) ?')
names[337] = 'no suite: a test both had, renamed'

# -- the third review: what a prune leaves, who else was on a line, a project made since, a release beside one not upgraded
C2, D2, M2 = H + 'HistoryLedgerCut.cs', 'src/Kronikol/Query/QueryCommand.Search.cs', T + 'HistoryCommand.Maintenance.cs'
at(350, 'prune: no line of what went', C2, '=> _pruned ??= _renamed.Select(', '=> _pruned ??= @ ? [] : _renamed.Select(')
at(351, 'prune: not where a history begins', C2, 'return (isCut || _first > 0) && _first', 'return !@ && (isCut || !Mut.At(357) && _first > 0) && _first')
names[357] = 'prune: a branch that loses its first run now'
at(352, 'prune: not what the ids were', C2, 'if (!still.Contains(was))', 'if (!@ && !still.Contains(was))')
at(355, 'pruned: read from the first line on', F, '&& unnamed.Entries[u].Line >= BeginningOf(', '&& (@ ? int.MaxValue : unnamed.Entries[u].Line) >= BeginningOf(')
at(356, 'pruned twice: from the earlier', F, 'kept.Count > 0 ? kept.Max(e => e.Line)', 'kept.Count > 0 ? @ ? kept.Min(e => e.Line) : kept.Max(e => e.Line)')
at(358, 'released for: not asked', N, '!entry.ReleasedFor.Contains(now, StringComparer.Ordinal)', '(@ || !entry.ReleasedFor.Contains(now, StringComparer.Ordinal))')
at(359, 'release: a project without a suite loses it', M2, 'if (ledger!.IsOneWithoutASuite(', 'if (!@ && ledger!.IsOneWithoutASuite(')
at(360, 'release: a stranger is not named', M2, 'if (!removed && list.Entries', 'if (!@ && !removed && list.Entries')
at(361, 'release: a copy more on a line that is read', F, '|| taken.Count == 1 && taken[0] < times', '|| !@ && taken.Count == 1 && taken[0] < times')
at(362, 'made since: says ids all the same', O, '|| (_isUnrivalled || !File.SaysIds(SuiteKey(Suite))) && !HadAPlaceIn(', '|| (_isUnrivalled && !@ || !Mut.At(401) && !File.SaysIds(SuiteKey(Suite))) && !HadAPlaceIn(')
names[401] = 'made since: reads lines all the same'
at(363, 'copied since: says ids all the same', O, '.All(suite => CameWith(suite, source))', '.All(suite => @ || CameWith(suite, source))')
at(364, 'came with: the commit is not asked', O, '|| commit is null || commit == File', '|| !@ && commit is null || !Mut.At(364) && commit == File')
at(365, 'came with: a run behind it is not asked', O, '|| First(lines, run.Stream) is >= 0 and var first', '|| !@ && First(lines, run.Stream) is >= 0 and var first')
at(402, 'came with: a run beside it is not asked', O, 'alike.Exists(run => RanElsewhere(suite, run', 'alike.Exists(run => !@ && RanElsewhere(suite, run')
at(366, 'came with: two runs of one commit are not asked', O, '|| alike.Where(run => run.Commit is not null)', '|| !@ && alike.Where(run => run.Commit is not null)')
at(367, 'made since: a rival has one leg', O, 'ours.Count(id => held[id] > CopiesOf(Rivals(id, source).Except(absent), roster, source)) * 2', 'ours.Count(id => held[id] > (@ ? Rivals(id, source).Except(absent).Count() : CopiesOf(Mut.At(500) ? Rivals(id, source) : Rivals(id, source).Except(absent), roster, source))) * 2')
names[500] = 'made since: a suite that ran elsewhere explains a copy'
at(403, 'made since: a rival\'s legs on this line alone', O, '.TryGetValue(suite, out var legs) ? legs : MostLegsOf(suite, source));', '.TryGetValue(suite, out var legs) ? legs : @ ? 1 : MostLegsOf(suite, source));')
at(368, 'copies: a rival\'s legs may be ours', O, 'IsMore(id) && held[id] > CopiesOf(', 'IsMore(id) && (Mut.At(368) ? int.MaxValue : held[id]) > CopiesOf(')
at(369, 'on the line: by one test more', O, 'claim.Value is var (all, ours) && (all - ours) * 2 > said', 'claim.Value is var (all, ours) && !Mut.At(322) && (Mut.At(369) ? int.MaxValue : (all - ours) * 2) > said')
names[322] = 'claims in a line: tests of its own'
names[371] = 'a run of one project: claimed by a larger one'
at(372, 'on the line: not by a copy more', O, 'others.UnionWith(held.Keys.Where(', 'if (!@) others.UnionWith(held.Keys.Where(')
at(373, 'accounted for beside another project', O, '(others.Count == 0 || RowsOf(content.Now(id)) > 1)', '(Mut.At(373) || others.Count == 0 || !Mut.At(374) && RowsOf(content.Now(id)) > 1)')
names[374] = 'a row taken away beside another project'
at(375, 'legs: by nearly all', O, '|| more > Few && more * 2 > times.Count)', '|| !Mut.At(375) && (Mut.At(333) || more > Few) && more * 2 > times.Count)')
names[333] = 'legs: by most of a few'
at(376, 'legs: over all of the line', O, 'held.Where(test => ids.Contains(content.Now(test.Key)) && WhoElseHad(', 'held.Where(test => (@ || ids.Contains(content.Now(test.Key))) && WhoElseHad(')
at(377, 'a CI nobody knows: by folders', O, 'is not { } folder || FoldersSayNothing)', 'is not { } folder || !@ && FoldersSayNothing)')
at(378, 'a CI nobody knows: the own folder is not asked', O, '&& !Folders().Own.Any(folder => RecordedIn[folder].Any());', '&& (@ || !Folders().Own.Any(folder => RecordedIn[folder].Any()));')
at(379, 'a CI nobody knows: after one run', O, 'runs >= new HistoryAnalysisOptions().MinRuns', 'runs >= (@ ? 1 : new HistoryAnalysisOptions().MinRuns)')
at(380, 'a folder that moved', O, 'alike = holds.FindAll(f => f.Ids.Count(known.Ids.Contains) * 2 > Math.Max(f.Ids.Count, known.Most));', 'alike = @ ? [] : holds.FindAll(f => f.Ids.Count(known.Ids.Contains) * 2 > Math.Max(f.Ids.Count, known.Most));')
at(381, 'no suite: what its own lines have', O, '|| Ours(source).Contains(roster.Ids[i]) ||', '|| !@ && Ours(source).Contains(roster.Ids[i]) ||')
at(382, 'no suite: what its own lines call otherwise', O, '|| IsRenamed(roster.Ids[i]) && Renames(', '|| !@ && IsRenamed(roster.Ids[i]) && Renames(')
at(383, 'no suite: its own project by half its tests', O, 'suite.Count() >= _holders.Count * NearlyAll', 'suite.Count() >= _holders.Count * (@ ? 0.5 : NearlyAll)')
at(384, 'no suite: its own project though it ran beside it', O, '&& !RanBeside(suite.Key))', '&& (@ || !RanBeside(suite.Key)))')
at(386, 'partial, no suite: alone in the window', F, '|| !HoldsAnothers(roster, source))', '|| @ || !HoldsAnothers(roster, source))')
at(387, 'a name it had then', F, '|| HadItsNameThen(entry, source)', '|| !Mut.At(387) && HadItsNameThen(entry, source)')
at(399, 'a commit that ran in another workflow', F, '(HadItsNameThere(entry, roster, source) || RanBeside(entry, roster, source))', '(!Mut.At(501) && HadItsNameThere(entry, roster, source) || !Mut.At(399) && RanBeside(entry, roster, source))')
names[501] = 'a commit it ran on under its name'
at(400, 'a commit that ran in another workflow: a part of this one', O, 'is var look && look.Known >= look.Tests * NearlyAll)\n                return false;', 'is var look && !@ && look.Known >= look.Tests * NearlyAll)\n                return false;')
at(388, 'a name it had then: only by older lines', O, 'own.IsNamedFromBefore is not null &&', '(@ ? own.IsNamedFromBefore == true : own.IsNamedFromBefore is not null) &&')
at(389, 'a quarantine: of a run that may be either\'s', F, '_unrivalled ??= Unrivalled();', '_unrivalled ??= @ ? this : Unrivalled();')
at(390, 'diff: two merges', D2, 'if (named.Suites.All(suite =>', 'if (@ && (named.SeveralSuites || other.SeveralSuites) || named.Suites.All(suite =>')
at(391, 'diff: a suite that was matched is lacking', D2, '&& !matched.Contains(s.Suite))', '&& (@ || !matched.Contains(s.Suite)))')
at(392, 'doctor: a lapsed entry holds', M2, 'quarantine.Entries.Except(expired).Select(', '(@ ? quarantine.Entries : quarantine.Entries.Except(expired)).Select(')
at(393, 'doctor: an entry made again holds', M2, '&& !ofNow.Contains(id.Now) &&', '&& (@ || !ofNow.Contains(id.Now)) &&')
at(395, 'pruned: what it says of ids', F, 'file.Pruned.Where(left => left.Aliases.Count > 0 &&', 'file.Pruned.Where(left => !@ && left.Aliases.Count > 0 &&')
at(396, 'pruned: a suite that says ids there alone', F, '|| Pruned.Any(left => left.Suite == suite && left.Aliases.Count > 0);', '|| !@ && Pruned.Any(left => left.Suite == suite && left.Aliases.Count > 0);')

# -- the rules of the runs from before, for whoever bridges a report's run
QH = 'src/Kronikol/Query/QueryCommand.History.cs'
at(404, 'bridged without the renames: query', QH, 'ReportHistory.InLedger(ledger, runs, HistoryAliases.Beside(ledgerPath));', 'ReportHistory.InLedger(ledger, runs, @ ? null : HistoryAliases.Beside(ledgerPath));')
at(405, 'bridged without the renames: gate', M2, 'runs = ReportHistory.InLedger(ledger, runs, aliases);', 'runs = ReportHistory.InLedger(ledger, runs, @ ? null : aliases);')
at(406, 'bridged without the renames: import', M2, 'attempt.RawCalls, held, LoadAliasesOrNull(ledgerPath))', 'attempt.RawCalls, held, @ ? null : LoadAliasesOrNull(ledgerPath))')
at(407, 'bridged without the renames: merge', T + 'MergeCommand.cs', 'HistoryRunsOf(merged, ledger, aliases);', 'HistoryRunsOf(merged, ledger, @ ? null : aliases);')

# -- after 5.43.1: what a commit says
at(502, 'a commit it ran on: a whole run is another\'s too', O, "&& !(ContentOf(roster, source).Ids is var held && AreNearlyAllIn(held, Said(source).Ids) && AreNearlyAllIn(Said(source).Ids, held));", "&& (@ || !(ContentOf(roster, source).Ids is var held && AreNearlyAllIn(held, Said(source).Ids) && AreNearlyAllIn(Said(source).Ids, held)));")
at(503, 'a commit it ran on: this run is not asked', O, '(entry.Commit is not null && entry.Commit == _run.Commit', '(!@ && entry.Commit is not null && entry.Commit == _run.Commit')
at(504, 'came with: however many tests the other had', O, '|| alike.Count > 1 && Said(source).Ids.Count < File.SaidBy(source).TimesSaid[suite] * NearlyAll', '|| (Mut.At(505) ? alike.Count > 0 : !Mut.At(506) && alike.Count > 1) && (@ || Said(source).Ids.Count < File.SaidBy(source).TimesSaid[suite] * NearlyAll)')
names[505] = 'came with: one run of just its tests is enough'
names[506] = 'came with: the runs of just its tests are not asked'
at(507, 'just its own: what a third had is not known', O, 'return ours >= ids.Count * NearlyAll && ours >= (ours + others) * NearlyAll;', 'return !@ && ours >= ids.Count * NearlyAll && ours >= (ours + others) * NearlyAll;')
at(508, 'just its own: a third that ran elsewhere explains the rest', O, 'suite != besides && !File.RanUnderItsName(suite, entry))', 'suite != besides && (@ || !File.RanUnderItsName(suite, entry)))')
at(510, 'elsewhere: in that run of CI', O, 'File.RanUnderItsName(suite, entry, inThatRun: true) ||', '!@ && File.RanUnderItsName(suite, entry, inThatRun: true) ||')
at(511, 'elsewhere: on that commit', O, '|| File.RanUnderItsName(suite, entry)\n                && !(File.HadBy(roster, source)', '|| !@ && File.RanUnderItsName(suite, entry)\n                && !(!Mut.At(512) && File.HadBy(roster, source)')
names[512] = 'elsewhere: on that commit, a whole run too'
at(513, 'elsewhere: a larger run beside it', O, '|| BesideOnTheCommit(entry).Any(its => File.HadBy(', '|| !@ && BesideOnTheCommit(entry).Any(its => File.HadBy(')
at(514, 'elsewhere: a run as large beside it', O, 'File.HadBy(its, source).GetValueOrDefault(claim.Key) > claim.Value', '(@ ? File.HadBy(its, source).GetValueOrDefault(claim.Key) >= claim.Value : File.HadBy(its, source).GetValueOrDefault(claim.Key) > claim.Value)')
at(515, 'elsewhere: keeps its claim all the same', O, 'if (absent.Count > 0 && !(AreNearlyAllIn(ids, content.Ids)', 'if (absent.Count > 0 && (@ || !Mut.At(516)) && !(!Mut.At(515) && AreNearlyAllIn(ids, content.Ids)')
names[516] = 'elsewhere: no claim to a line of several either'
at(517, 'elsewhere: no claim to a line that holds a test twice', O, '&& held.All(test => test.Value <= RowsOf(content.Now(test.Key)))))', '&& (@ || held.All(test => test.Value <= RowsOf(content.Now(test.Key))))))')
at(518, 'one project: another\'s runs on its commits', F, '&& !HadItsNameThere(entry, roster, source)));', '&& (@ || !HadItsNameThere(entry, roster, source))));')
at(519, 'the commit of a line of a suite is not kept', L, 'fromBefore is not null || isNamedFromBefore == false ? HistoryJson.PeekCommit(head)', 'fromBefore is not null || !@ && (isNamedFromBefore == false || Mut.At(520) && isNamedFromBefore == true) ? HistoryJson.PeekCommit(head)')
at(520, 'ran under its name: by an older Kronikol too', O, 'if (its is { IsNamedFromBefore: false, Id: { } id })', 'if (its is { IsNamedFromBefore: not null, Id: { } id } && (@ || its.IsNamedFromBefore == false))')
at(521, 'a run of CI: by the id a host gave', H + 'HistoryRunBuilder.cs', "=> IsCiRunId(id) && id.LastIndexOf(':') is > 4 and var cut ? id[..cut] : id;", "=> @ ? id[..System.Math.Max(0, id.LastIndexOf(':'))] : !Mut.At(522) && IsCiRunId(id) && id.LastIndexOf(':') is > 4 and var cut ? id[..cut] : id;")
names[522] = 'a run of CI: each attempt by itself'

at(523, 'legs: the least of any line', O, '_mostLegs[its] = Math.Max(legs, _mostLegs.GetValueOrDefault(its));', '_mostLegs[its] = @ ? Math.Min(legs, _mostLegs.GetValueOrDefault(its, int.MaxValue)) : Math.Max(legs, _mostLegs.GetValueOrDefault(its));')
at(524, 'legs: of tests this project has too', O, 'if (Rivals(id, source) is [var only] && !ids.Contains(content.Now(id)))', 'if (Rivals(id, source) is [var only] && (@ || !ids.Contains(content.Now(id))))')
at(526, 'what each had of a line: not anew for a line since', O, '        _hadBy.Clear();\n', '        if (!@) _hadBy.Clear();\n')
at(528, 'ran beside: as many of its tests and nothing else', O, '|| its.Ours == look.Ours && its.Tests < look.Tests);', '|| !@ && its.Ours == look.Ours && its.Tests < look.Tests);')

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
