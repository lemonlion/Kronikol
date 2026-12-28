"""Puts the deliberate breaks of #152 R1 into a tree, each behind KRON_MUTANT=<number>, so that one build holds them all.
Usage: breaks.py <root of a worktree>. Writes breaks.txt (number, group of facts that should see it, what it breaks) beside itself."""
import os
import sys

from sub import sub

ROOT = sys.argv[1].rstrip('/\\') + '/'
SRC = ROOT + 'src/'
MERGER = SRC + 'Kronikol/Reports/Merge/MergeableReportMerger.cs'
GEN = SRC + 'Kronikol/Reports/ReportGenerator.cs'
HIST = SRC + 'Kronikol/Query/QueryCommand.History.cs'
SUITES = SRC + 'Kronikol/History/HistorySuites.cs'
HTML = SRC + 'Kronikol/History/HistoryHtml.cs'
MERGE = SRC + 'Kronikol.Tool/MergeCommand.cs'
MAINT = SRC + 'Kronikol.Tool/HistoryCommand.Maintenance.cs'
SEARCH = SRC + 'Kronikol/Query/QueryCommand.Search.cs'
INDEX = SRC + 'Kronikol/Query/ReportIndex.cs'
DIGEST = SRC + 'Kronikol/Reports/FailuresDigestGenerator.cs'

listed = []


def m(number, facts, what, path, old, new):
    listed.append((number, facts, what))
    sub(path, [(old, new)])


open(SRC + 'Kronikol/Mutant.cs', 'w', encoding='utf-8', newline='').write('''namespace Kronikol;

internal static class Mutant
{
    private static readonly int Number = int.TryParse(Environment.GetEnvironmentVariable("KRON_MUTANT"), out var n) ? n : 0;

    public static bool Is(int number) => Number == number;

    private static readonly Dictionary<int, (string File, string Old, string New)> Scripts = new()
    {
        [101] = ("report-search-function.js", "return at >= 0 && at < name.length;", "return at >= 0;"),
        [102] = ("report-search-function.js", "d.featureWhole = suite ? d.featureName + ' (' + qualifier_feature_text(suite) + ')' : d.featureName;", "d.featureWhole = d.featureName;"),
        [103] = ("report-search-function.js", "f.getAttribute('data-suite') || 'no suite' : '';", "f.getAttribute('data-suite') || '' : '';"),
        [104] = ("report-search-ui-script.js", "var scoped = 'feature:' + quoteValue(featureWhole(feature))", "var scoped = 'feature:' + quoteValue(featureName(feature))"),
        [105] = ("report-search-ui-script.js", "var whole = featureWhole(f);", "var whole = featureName(f);"),
        [106] = ("report-search-ui-script.js", "quoteValue(whole), featureName(f).toLowerCase().length);", "quoteValue(whole));"),
        [107] = ("report-search-ui-script.js", "(suite ? suite + ' \\u00b7 ' : '') + count(n)", "count(n)"),
        [108] = ("report-search-ui-script.js", "detail = f ? featureWhole(f) : '';", "detail = f ? featureName(f) : '';"),
        [109] = ("report-search-results-script.js", "suiteAfter(top, i.f);", ""),
        [110] = ("report-search-results-script.js", "suiteAfter(top, g.f);", ""),
        [111] = ("report-search-results-script.js", "return 'f:' + name + (suite ? '\\\\n' + suite : '');", "return 'f:' + name;"),
        [112] = ("report-export-function.js", "var suites = Array.prototype.some.call(c.features, function (f) { return f.hasAttribute('data-suite'); });", "var suites = false;"),
        [113] = ("report-export-function.js", "(f.getAttribute('data-suite') || '')", "feature_suite(f)"),
        [115] = ("report-search-function.js", "String(s).replace(/\\"/g, '')", "String(s)"),
        [114] = ("report-search-ui-script.js", "return word && word.index < end ? 1 : 2;", "return word ? 1 : 2;"),
    };

    public static string Script(string name, string text)
    {
        if (!Scripts.TryGetValue(Number, out var mutant) || mutant.File != name)
            return text;
        var at = text.IndexOf(mutant.Old, StringComparison.Ordinal);
        if (at < 0 || text.IndexOf(mutant.Old, at + 1, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException($"mutant {Number}: its text is not in {name} once");
        return text.Replace(mutant.Old, mutant.New, StringComparison.Ordinal);
    }
}
''')
sub(GEN, [('''        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    // A report script with its fenced''', '''        using var reader = new StreamReader(stream);
        return Mutant.Script(n, reader.ReadToEnd().Replace("\\r\\n", "\\n"));
    });

    // A report script with its fenced''')])
for number, what in {101: 'feature: matches a suite alone', 102: 'feature: does not read the suite', 103: 'an unnamed feature has no label in the scripts', 104: 'Search in this feature names no suite',
                     105: 'the feature: suggestions name no suite', 106: 'the feature: suggestions match a suite', 107: 'the features to jump to name no suite', 108: 'the scenarios to jump to name no suite',
                     109: 'a result names no suite', 110: "a feature's card names no suite", 111: 'two features of one name share a card key', 112: 'the CSV has no suite', 113: 'the CSV says no suite',
                     114: 'a suggestion is ranked by its suite'}.items():
    listed.append((number, 'page', what))

# ─── The merge ─────────────────────────────────────────────
m(1, 'merge', 'no suite is put on the features', MERGER, 'string.IsNullOrEmpty(report.Suite)\n            ? report', 'string.IsNullOrEmpty(report.Suite) || Mutant.Is(1)\n            ? report')
m(2, 'merge', 'the root names a suite as well', MERGER, '        if (suites.Length > 1)\n            return (null, features);', '        if (suites.Length > 1)\n            return (Mutant.Is(2) ? reports.Select(r => r.Suite).FirstOrDefault(s => s is not null) : null, features);')
m(3, 'merge', 'the reader drops the key', SRC + 'Kronikol/Reports/Merge/MergeableReportReader.Streaming.cs', 'Suite = GetString(fe, "suite") is { Length: > 0 } suite ? suite : null,', 'Suite = GetString(fe, "suite") is { Length: > 0 } suite && !Mutant.Is(3) ? suite : null,')
m(4, 'merge', 'features are grouped by name alone', MERGER, 'GroupBy(f => f.Suite ?? "", StringComparer.Ordinal)\n            .SelectMany(MergeFeaturesOfOneSuite)\n            .OrderBy(f => f.DisplayName, StringComparer.CurrentCulture).ThenBy(f => f.Suite ?? "", StringComparer.Ordinal)',
  'GroupBy(f => Mutant.Is(4) ? "" : f.Suite ?? "", StringComparer.Ordinal)\n            .SelectMany(MergeFeaturesOfOneSuite)\n            .OrderBy(f => Mutant.Is(5) ? f.Suite ?? "" : f.DisplayName, StringComparer.CurrentCulture).ThenBy(f => Mutant.Is(6) ? "" : f.Suite ?? "", StringComparer.Ordinal)')
listed += [(5, 'merge', 'features are sorted by suite first'), (6, 'merge', 'features of one name stand as they were given')]
m(7, 'merge', "one suite's merge keeps it on the features", MERGER, 'return (only, [.. features.Select(f => f.Suite is null ? f : f with { Suite = null })]);', 'return (only, Mutant.Is(7) ? features : [.. features.Select(f => f.Suite is null ? f : f with { Suite = null })]);')
m(8, 'merge', "the timeline's ids are the root's", GEN, 'var timelineStableId = ScenarioStableId.For(suite, feature, scenario);', 'var timelineStableId = Mutant.Is(8) ? ScenarioStableId.For(suite, ScenarioStableId.FeatureKey(feature), scenario) : ScenarioStableId.For(suite, feature, scenario);')
m(9, 'merge', "the tables' ids are the root's", GEN, 'suite: ScenarioStableId.SuiteOf(suite, feature),', 'suite: Mutant.Is(9) ? suite : ScenarioStableId.SuiteOf(suite, feature),')
m(10, 'merge', "every id is the root's", SRC + 'Kronikol/Reports/ScenarioStableId.cs', 'For(SuiteOf(suite, feature), FeatureKey(feature), scenario);', 'For(Mutant.Is(10) ? suite : SuiteOf(suite, feature), FeatureKey(feature), scenario);')
m(20, 'merge', 'every unnamed report is taken for an old merge', MERGER, '&& report.Diagnostics.Any(d => SaysItKeptNoSuite(d.Message));', '&& (Mutant.Is(20) || report.Diagnostics.Any(d => SaysItKeptNoSuite(d.Message)));')
m(21, 'merge', 'an old merge is looked at where it was given', MERGER, '.OrderBy(i => LostItsSuites(reports[i]))', '.OrderBy(i => !Mutant.Is(21) && LostItsSuites(reports[i]))')
m(79, 'merge', 'nothing is said of a report that names no suite', MERGER, 'if (!reports.Any(r => r.Features.Any(f => f.Suite is not null)))\n            yield break;', 'if (Mutant.Is(79) || !reports.Any(r => r.Features.Any(f => f.Suite is not null)))\n            yield break;')
m(80, 'merge', 'the reports are numbered from nought', MERGER, 'reports.Select((report, i) => (Report: report, Number: i + 1))\n            .Where(x => x.Report.Features.Any(f => f.Suite is null)', 'reports.Select((report, i) => (Report: report, Number: Mutant.Is(80) ? i : i + 1))\n            .Where(x => x.Report.Features.Any(f => f.Suite is null)')
m(81, 'merge', 'overlapping unnamed reports get one reading', MERGER, '+ (unnamedRanTwice\n', '+ (unnamedRanTwice && !Mutant.Is(81)\n')
m(82, 'merge', 'dropped untimed copies get one reading', MERGER, '+ (unnamedAndUntimed > 0\n', '+ (unnamedAndUntimed > 0 && !Mutant.Is(82)\n')
m(78, 'merge', 'the merge does not print the suites', MERGE, '.ToList() is { Count: > 1 } suites)', '.ToList() is { Count: > 1 } suites && !Mutant.Is(78))')
m(19, 'merge', "an old merge's leftovers keep the suites' order", MERGER, 'if (feature.Suite is null && others?.Ran(what) == true)', 'if (!Mutant.Is(19) && feature.Suite is null && others?.Ran(what) == true)')

# ─── History ───────────────────────────────────────────────
m(11, 'history', 'one run for all the suites', MERGE, 'rows.GroupBy(r => r.Feature.Suite ?? "", StringComparer.Ordinal)', 'rows.GroupBy(r => Mutant.Is(11) ? "" : r.Feature.Suite ?? "", StringComparer.Ordinal)')
m(12, 'history', 'every suite has all the calls', MERGE, 'several ? [.. merged.Interactions.Where(i => scenarios.Contains(i.TestId) || i.ExpiredFromTestId is { } from && scenarios.Contains(from))] : merged.Interactions,',
  'several && !Mutant.Is(12) ? [.. merged.Interactions.Where(i => scenarios.Contains(i.TestId) || !Mutant.Is(13) && i.ExpiredFromTestId is { } from && scenarios.Contains(from))] : merged.Interactions,')
listed.append((13, 'history', 'a call that expired is in no run'))
m(14, 'history', 'the unnamed part is read under a named suite', MERGE, 'its.Suite, its.CiMetadata,', 'several && Mutant.Is(14) ? merged.Features.First(f => f.Suite is not null).Suite : its.Suite, its.CiMetadata,')
m(15, 'history', 'one cold suite holds back the whole', SUITES, 'var cold = parts.All(p => p.ColdStart);', 'var cold = Mutant.Is(15) ? parts.Any(p => p.ColdStart) : parts.All(p => p.ColdStart);')
m(16, 'gate', 'the gate holds back every suite for one', MAINT, '.Where(p => p.Second.ColdStart)', '.Where(p => Mutant.Is(16) ? verdicts.BySuite.Any(s => s.ColdStart) : p.Second.ColdStart)')
m(22, 'gate', "one suite's rows are numbered from its own first", SUITES, 'if (rows.Select((row, i) => row == i).All(same => same))', 'if (Mutant.Is(22) || rows.Select((row, i) => row == i).All(same => same))')
m(27, 'gate', 'a suite with few runs reads the unnamed ones', SUITES, 'HistoryAnalyzer.Analyse(ledger, each.Roster, each.Run, options, quarantine, aliases, shapes: each.Shapes)', 'HistoryAnalyzer.Analyse(ledger, each.Roster, Mutant.Is(27) && ledger.Runs(each.Run.Suite).Count < 5 ? each.Run with { Suite = null } : each.Run, options, quarantine, aliases, shapes: Mutant.Is(88) ? null : each.Shapes)')
listed.append((88, 'history', 'a changed call is counted, not named'))
m(28, 'gate', 'runs that share no id are added up', SUITES, 'var runs = earlier.Exists(run =>', 'var runs = Mutant.Is(28) || earlier.Exists(run =>')
m(29, 'gate', "the trend goes back past a suite's window", SUITES, '.Where(run => run.At >= known)', '.Where(run => Mutant.Is(29) || run.At >= known)')
m(30, 'gate', 'a run that lacks a suite is whole', SUITES, 'var lacks = Enumerable', 'var lacks = !Mutant.Is(30) && Enumerable')
m(31, 'gate', 'a run from before a suite existed lacks it', SUITES, '&& parts[suite].Runs[0].At <= at);', '&& (Mutant.Is(31) || parts[suite].Runs[0].At <= at));')
m(33, 'history', 'the whole is never partial', SUITES, 'Partial = parts.Any(p => p.Partial),', 'Partial = !Mutant.Is(33) && parts.Any(p => p.Partial),')
m(34, 'history', 'the whole says no last full run', SUITES, 'PreviousFullCount = parts.All(', 'PreviousFullCount = !Mutant.Is(34) && parts.All(')
m(85, 'history', "the readings stand in the suites' order", SUITES, 'scenarios[runs[p].Rows[i]] = parts[p]', 'scenarios[Mutant.Is(85) ? runs.Take(p).Sum(r => r.Rows.Count) + i : runs[p].Rows[i]] = parts[p]')
m(36, 'gate', "the pass rate is the whole report's", MAINT, 'var judged = runs.SelectMany(r => r.Rows).Order().Select(row => index.Scenarios[row]).ToList();', 'var judged = Mutant.Is(36) ? index.Scenarios.ToList() : runs.SelectMany(r => r.Rows).Order().Select(row => index.Scenarios[row]).ToList();')
m(37, 'history', 'a suite the report does not hold is taken', HIST, 'if (suite is not null && (index.SeveralSuites ||', 'if (!Mutant.Is(37) && suite is not null && (index.SeveralSuites ||')
m(38, 'history', 'the unnamed suite cannot be asked for', SUITES, 'name.Length == 0 || name == Name(null) || name == FeatureSuites.Unnamed ? null : name;', '!Mutant.Is(38) && (name.Length == 0 || name == Name(null) || name == FeatureSuites.Unnamed) ? null : name;')
m(39, 'history', 'one scenario is read in the whole', HIST, 'if (runs.Count > 1 && RowAsked(index, options) is { } row)', 'if (!Mutant.Is(39) && runs.Count > 1 && RowAsked(index, options) is { } row)')
m(44, 'gate', "an import has a file's first suite alone", MAINT, 'file => file.DistinctBy(r => r.Fragment.Run.Suite)', 'file => Mutant.Is(44) ? file.Take(1) : file.DistinctBy(r => r.Fragment.Run.Suite)')
m(47, 'gate', "what is lost is looked for among every suite's lines", MAINT, 'line => merge.Fragment.Run.Suite is null || line.Suite', 'line => Mutant.Is(47) || merge.Fragment.Run.Suite is null || line.Suite')
m(74, 'history', 'the first line says one ledger', SRC + 'Kronikol/History/HistoryRunContext.cs', 'var tail = verdicts.BySuite.Count > 1\n', 'var tail = verdicts.BySuite.Count > 1 && !Mutant.Is(74)\n')
m(75, 'history', 'a next: command names no suite', HIST, '(suite is null ? "" : $" --suite {QueryOptions.Quote(suite)}");', '(suite is null || Mutant.Is(75) ? "" : $" --suite {QueryOptions.Quote(suite)}");')
m(76, 'history', 'history.suites is empty over one suite', HIST, 'return [(reading.Verdicts, reading.Runs[0], reading.Subjects)];', 'return Mutant.Is(76) ? [] : [(reading.Verdicts, reading.Runs[0], reading.Subjects)];')
m(92, 'history', "--run over several suites takes the first's", HIST, '            if (runs.Count > 1)\n            {\n                Refuse(error, RefusalKinds.Ambiguous', '            if (runs.Count > 1 && !Mutant.Is(92))\n            {\n                Refuse(error, RefusalKinds.Ambiguous')
m(93, 'gate', 'an advisory does not say whose it is', MAINT, 'var whose = verdicts.BySuite.Count > 0 ?', 'var whose = verdicts.BySuite.Count > 0 && !Mutant.Is(93) ?')

# ─── What a reader sees ────────────────────────────────────
m(48, 'query', 'diff does not say what the new one lacks', SEARCH, '            NoteLackingSuites(left, "old", right, "new", "gone", note);', '            if (!Mutant.Is(48)) NoteLackingSuites(left, "old", right, "new", "gone", note);')
m(49, 'query', 'diff does not say what the old one lacks', SEARCH, '            NoteLackingSuites(right, "new", left, "old", "new", note);', '            if (!Mutant.Is(49)) NoteLackingSuites(right, "new", left, "old", "new", note);')
m(50, 'query', 'an old baseline is compared', SEARCH, '            if (unmatched.Count == 0)\n', '            if (Mutant.Is(50) || unmatched.Count == 0)\n')
m(51, 'query', 'an unnamed report is refused as an old merge', SEARCH, '|| !merge.Diagnostics.Exists(d => MergeableReportMerger.SaysItKeptNoSuite(d.Message)))', '|| !(Mutant.Is(51) || merge.Diagnostics.Exists(d => MergeableReportMerger.SaysItKeptNoSuite(d.Message))))')
m(52, 'query', 'an unnamed scenario among named ones has no label', INDEX, 'scenario.SuiteShown = scenario.Suite ?? FeatureSuites.Unnamed;', 'scenario.SuiteShown = scenario.Suite ?? (Mutant.Is(52) ? null : FeatureSuites.Unnamed);')
m(53, 'query', 'summary lists a feature once', SRC + 'Kronikol/Query/QueryCommand.Overview.cs', 'scenarios.GroupBy(s => (Name: s.FeatureName, s.Suite, s.InSuite))', 'scenarios.GroupBy(s => (Name: s.FeatureName, Suite: Mutant.Is(53) ? null : s.Suite, InSuite: Mutant.Is(53) ? "" : s.InSuite))')
m(54, 'query', 'no row names a suite', INDEX, 'SuiteShown is { } suite ? $"  [{suite}]" : "";', 'SuiteShown is { } suite && !Mutant.Is(54) ? $"  [{suite}]" : "";')
m(55, 'labels', 'the digest names no suite', DIGEST, 'entry.SuiteShown is { } suite ? $" ({Escape(suite)})" : "";', 'entry.SuiteShown is { } suite && !Mutant.Is(55) ? $" ({Escape(suite)})" : "";')
m(56, 'labels', "a failure's record has no suite", DIGEST, 'if (entry.SuiteShown is not null)', 'if ((entry.SuiteShown is not null && !Mutant.Is(56)) || Mutant.Is(57))')
listed.append((57, 'labels', "a failure's record has a suite in a report of one"))
NAMEOF = 'FeatureSuites.NameOf(feature, severalSuites)'
m(58, 'labels', 'the CI summary names no suite', SRC + 'Kronikol/Reports/CiSummaryGenerator.cs', '❌ <strong>{EscapeHtml(' + NAMEOF, '❌ <strong>{EscapeHtml(FeatureSuites.NameOf(feature, severalSuites && !Mutant.Is(58))')
m(59, 'labels', 'the CI summary of a green run names no suite', SRC + 'Kronikol/Reports/CiSummaryGenerator.cs', '✅ <strong>{EscapeHtml(' + NAMEOF, '✅ <strong>{EscapeHtml(FeatureSuites.NameOf(feature, severalSuites && !Mutant.Is(59))')
m(60, 'labels', 'the pointer names no suite', SRC + 'Kronikol/Reports/RunSummaryConsoleWriter.cs', NAMEOF, 'FeatureSuites.NameOf(feature, severalSuites && !Mutant.Is(60))')
m(61, 'labels', "the labs page's table names no suite", SRC + 'Kronikol/Reports/LabsReportGenerator.cs', NAMEOF, 'FeatureSuites.NameOf(feature, severalSuites && !Mutant.Is(61))')
m(63, 'labels', 'kronikol ctrf names no suite', SRC + 'Kronikol.Tool/CtrfCommand.cs', 'Suite = scenario.SuiteShown is { } suite ?', 'Suite = scenario.SuiteShown is { } suite && !Mutant.Is(63) ?')
m(64, 'labels', 'a failure cluster names no suite', GEN, 'scenarioFeatureLookup[scenario.Id] = ' + NAMEOF, 'scenarioFeatureLookup[scenario.Id] = FeatureSuites.NameOf(feature, severalSuites && !Mutant.Is(64))')
m(65, 'labels', "the timeline's titles name no suite", GEN, 'var timelineTitle = severalSuites ?', 'var timelineTitle = severalSuites && !Mutant.Is(65) ?')
m(66, 'labels', 'the headings name no suite', GEN, '{System.Net.WebUtility.HtmlEncode(feature.DisplayName)}{SuiteLabel(feature, severalSuites)}{(feature.Endpoint', '{System.Net.WebUtility.HtmlEncode(feature.DisplayName)}{SuiteLabel(feature, severalSuites && !Mutant.Is(66))}{(feature.Endpoint')
m(67, 'labels', 'the Summary table names no suite', GEN, '</button>{SuiteLabel(feature, severalSuites)}</td>', '</button>{SuiteLabel(feature, severalSuites && !Mutant.Is(67))}</td>')
m(68, 'labels', 'the cards carry no data-suite', GEN, '{(severalSuites ? $" data-suite=', '{(severalSuites && !Mutant.Is(68) ? $" data-suite=')
m(69, 'labels', 'the styles are not sent', GEN, '(severalSuites ? Stylesheets.SuitesStyleSheet : "")', '((severalSuites && !Mutant.Is(69)) || Mutant.Is(70) ? Stylesheets.SuitesStyleSheet : "")')
listed.append((70, 'labels', 'the styles are sent with every page'))
m(71, 'history', "the History tab's lists name no suite", HTML, 'suite is null ? "" : $" <span class', 'suite is null || Mutant.Is(71) ? "" : $" <span class')
m(72, 'history', 'the History tab has no table of the suites', HTML, '        if (several)\n            sb.Append(SuitesTable', '        if (several && !Mutant.Is(72))\n            sb.Append(SuitesTable')
m(73, 'history', 'a new dependency is nobody\'s', HTML, 'var pairs = (several ? history.BySuite : [history])', 'var pairs = (several && !Mutant.Is(73) ? history.BySuite : [history])')
m(83, 'labels', "the card's tests have a suite in a report of one", SRC + 'Kronikol/Reports/ServiceCardWriter.cs', 'var severalSuites = graph.Scenarios.Any(row => row.Scenario.Suite is not null);', 'var severalSuites = Mutant.Is(83) || !Mutant.Is(84) && graph.Scenarios.Any(row => row.Scenario.Suite is not null);')
listed.append((84, 'labels', "the card's tests have no suite"))
m(86, 'labels', "the CSV's title says nothing of the suite", GEN, 'status{(severalSuites ? ", duration', 'status{(severalSuites && !Mutant.Is(86) ? ", duration')
m(87, 'merge', 'the key is written under another place than name', GEN, 'feature = InsertAfter(feature, "name", "suite", suite);', 'feature = Mutant.Is(87) ? new Dictionary<string, object?>(feature) { ["suite"] = suite } : InsertAfter(feature, "name", "suite", suite);')

# ─── What the reviews brought ──────────────────────────────
MODEL = SRC + 'Kronikol/Reports/Merge/MergeableReport.cs'
SCAN = SRC + 'Kronikol/Query/ReportScanner.cs'
m(200, 'recorded', "a merge reads each project by all the runs' ids", MODEL, '        Suites.FirstOrDefault(part => string.Equals(part.Suite, suite, StringComparison.Ordinal))', '        (Mutant.Is(200) ? new SuitePart(suite, StartTime, EndTime, CiMetadata, RunIds) : Suites.FirstOrDefault(part => string.Equals(part.Suite, suite, StringComparison.Ordinal)))')
m(201, 'recorded', "a query reads each project by all the runs' ids", HIST, '!index.SeveralSuites ? (index.RunIds', '!index.SeveralSuites || Mutant.Is(201) ? (index.RunIds')
m(202, 'recorded', "a project's part has the ids alone, and the first report's branch", MERGER, 'its.Max(r => r.EndTime), ReconcileCiMetadata(its), RunIdsOf(its));', 'its.Max(r => r.EndTime), ReconcileCiMetadata(Mutant.Is(202) ? reports : its), RunIdsOf(Mutant.Is(203) ? reports : its));')
listed.append((203, 'recorded', "each project's part has every project's ids"))
m(204, 'merge', "a merge of a merge takes its parts' runs from the root", MERGER, 'Part: report.PartOf(suite), Report', 'Part: Mutant.Is(204) ? new SuitePart(suite, report.StartTime, report.EndTime, report.CiMetadata, report.RunIds) : report.PartOf(suite), Report')
m(205, 'merge', 'the file of one project lists its suites too', MERGER, 'Suites = several ? PartsOf(reports) : [],', 'Suites = several || Mutant.Is(205) ? PartsOf(reports) : [],')
m(206, 'merge', 'the file does not say whose the runs are', GEN, 'if (suites is { Count: > 0 })', 'if (suites is { Count: > 0 } && !Mutant.Is(206))')
m(207, 'merge', "a part ends when the report does", MERGER, 'new SuitePart(suite.First().Suite, its.Min(r => r.StartTime), its.Max(r => r.EndTime),', 'new SuitePart(suite.First().Suite, (Mutant.Is(207) ? reports : its).Min(r => r.StartTime), (Mutant.Is(207) ? reports : its).Max(r => r.EndTime),')
m(208, 'merge', "one of the others' scenarios answers for two of an older merge's", MERGER, 'if (others is not null && feature.Suite is null ? others.Take(feature, scenario) : held <= keptOf.GetValueOrDefault(identity))', 'if (Mutant.Is(208) ? held <= keptOf.GetValueOrDefault(identity) || (feature.Suite is null && others?.Take(feature, scenario) == true) : others is not null && feature.Suite is null ? others.Take(feature, scenario) : held <= keptOf.GetValueOrDefault(identity))')
m(209, 'merge', "an older merge's scenario is a copy of one that is already matched", MERGER, '            _left[identity]--;\n', '            if (!Mutant.Is(209)) _left[identity]--;\n')
m(210, 'history', 'a hint names an earlier run and not whose', HIST, '(SuiteAsked is { } suite ? $" --suite', '(SuiteAsked is { } suite && !Mutant.Is(210) ? $" --suite')
m(211, 'history', 'the number of runs is the fewest', SUITES, 'return least == most ? $"{most.ToString', 'return least == most || Mutant.Is(211) ? $"{least.ToString')
m(212, 'history', 'nothing is said of too few runs', SUITES, '(verdicts.ColdStart ? $"; flakiness', '(verdicts.ColdStart && !Mutant.Is(212) ? $"; flakiness')
m(213, 'history', 'a scenario that is gone is nobody\'s', HIST, 'new { stableId = a.StableId, suite = of.Suite, feature', 'new { stableId = a.StableId, suite = Mutant.Is(213) ? null : of.Suite, feature')
m(214, 'history', 'one that failed where it last ran is nobody\'s', HIST, 'new { stableId = o.StableId, suite = of.Suite, feature', 'new { stableId = o.StableId, suite = Mutant.Is(214) ? null : of.Suite, feature')
m(215, 'labels', 'the Summary table is sorted by the suite as well', GEN, '$"<td{(severalSuites ? $" data-sort', '$"<td{((severalSuites && !Mutant.Is(215)) || Mutant.Is(216) ? $" data-sort')
listed.append((216, 'labels', 'the sort key is in every page'))
m(217, 'query', 'a diff does not say that a project may have changed its name', SEARCH, '            if (shared > 0)\n', '            if (shared > 0 && !Mutant.Is(217) || Mutant.Is(218))\n')
listed.append((218, 'query', 'every project new to a diff may have changed its name'))
m(219, 'merge', 'the suite of a file with sorted keys is lost', SCAN, 'for (var i = _featureFirst; i < index.Scenarios.Count; i++)', 'for (var i = _featureFirst; i < index.Scenarios.Count && !Mutant.Is(219); i++)')
m(220, 'gate', 'an import says there was no report where it refused one', MAINT, '            if (failed == 0)\n                error.WriteLine(args.FromCtrf', '            if (failed == 0 || Mutant.Is(220))\n                error.WriteLine(args.FromCtrf')
m(221, 'recorded', "the whole goes by its first project's run", SUITES, 'var newest = runs.Zip(parts).MaxBy(part => part.First.Run.At).Second.RunId;', 'var newest = Mutant.Is(221) ? parts[0].RunId : runs.Zip(parts).MaxBy(part => part.First.Run.At).Second.RunId;')
m(222, 'gate', "an import's run ends when the report does", HIST, '? (its.RunIds, CiOf(its.Ci.GetValueOrDefault), its.Started, its.Ended)', '? (its.RunIds, CiOf(its.Ci.GetValueOrDefault), its.Started, Mutant.Is(222) ? index.Ended : its.Ended)')
m(223, 'gate', 'an import does not say whose runs it left', MAINT, 'r.Fragment.Run.Suite != merge.Fragment.Run.Suite) ? $" of', 'r.Fragment.Run.Suite != merge.Fragment.Run.Suite) && !Mutant.Is(223) ? $" of')
m(224, 'labels', "a suite's name may not go on after a dot", SRC + 'Kronikol/Reports/FeatureSuites.cs', '.Replace(".", ".<wbr>", StringComparison.Ordinal);', '.Replace(".", Mutant.Is(224) ? "." : ".<wbr>", StringComparison.Ordinal);')

m(225, 'recorded', "a report with no test in it gives its run to the others'", MERGER, 'var ran = several || features.Length == 0 ? reports', 'var ran = several || features.Length == 0 || Mutant.Is(225) ? reports')
m(226, 'recorded', "a run that is one project's own is the whole report's", HIST, 'ReportHistory.Names(run.First.Run, wanted) || ReportHistory.Names(run.Second.Run, wanted)))', 'ReportHistory.Names(run.First.Run, wanted) || ReportHistory.Names(run.Second.Run, wanted) || Mutant.Is(226) && runs.Any(any => ReportHistory.Names(any.Run, wanted))))')
m(227, 'recorded', "the last of the trend is the first project's run", SUITES, 'with { RunId = current });', 'with { RunId = Mutant.Is(227) ? parts[0].RunId : current });')
m(228, 'recorded', "a part the file does not say is read by the root's ids, in a query", HIST, ': ([], null, index.Started, index.Ended);', ': Mutant.Is(228) ? (index.RunIds, CiOf(index), index.Started, index.Ended) : ([], null, index.Started, index.Ended);')
m(229, 'recorded', "a part the file does not say is read by the root's ids, in a merge", MODEL, ': new SuitePart(suite, StartTime, EndTime, null, []));', ': Mutant.Is(229) ? new SuitePart(suite, StartTime, EndTime, CiMetadata, RunIds) : new SuitePart(suite, StartTime, EndTime, null, []));')
m(230, 'merge', "an empty report's suite is a part of the merge", MERGER, '.Where(suite => suite.Any(its => its.Report.Features.Length > 0))', '.Where(suite => Mutant.Is(230) || suite.Any(its => its.Report.Features.Length > 0))')

# ─── a merge an older version wrote, read again by an import ───
m(231, 'import', "an older merge of two suites is not known by its suites' ids", MAINT, 'return [.. lost.Where(entry => !there.Contains(entry.StableId)).Select(entry => entry.Name)];', 'return [.. lost.Where(entry => Mutant.Is(231) || !there.Contains(entry.StableId)).Select(entry => entry.Name)];')
m(232, 'import', 'an older merge that no merge can read ends the import', MAINT, 'when (exception is FormatException or JsonException or IOException or InvalidOperationException) { return [.. lost', 'when (!Mutant.Is(232) && (exception is FormatException or JsonException or IOException or InvalidOperationException)) { return [.. lost')

# the search's own facts run the page's scripts as the files have them: through the same door as the page does, for 101
for f in ('JintTestBase.cs', 'SearchPage.cs'):
    p = ROOT + 'tests/Kronikol.Tests.SearchEngine/' + f
    sub(p, [('reader.ReadToEnd()', 'Kronikol.Mutant.Script(resourceName, reader.ReadToEnd().Replace("\\r\\n", "\\n"))')])
listed = [(n, 'search' if n == 101 else facts, what) for n, facts, what in listed]

listed.sort()
assert len({n for n, _, _ in listed}) == len(listed)
open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'breaks.txt'), 'w', encoding='utf-8', newline='\n').writelines(f'{n}\t{facts}\t{what}\n' for n, facts, what in listed)
print(len(listed), 'breaks')
