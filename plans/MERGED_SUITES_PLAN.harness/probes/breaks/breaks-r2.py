"""The deliberate breaks of #152 R2, each behind KRON_MUTANT=<number>. Usage: breaks-r2.py <root of a worktree at R2>. Writes breaks-r2.txt beside itself."""
import os, sys
from sub import sub
ROOT = sys.argv[1].rstrip('/\\') + '/'; SRC = ROOT + 'src/Kronikol/'
GEN = SRC + 'Reports/ReportGenerator.cs'; Q = SRC + 'Query/'
listed = []
def m(number, facts, what, path, old, new):
    listed.append((number, facts, what)); sub(path, [(old, new)])
# number: (file, old, new, group, what)
SCRIPTS = {
 341: ('report-filter-chips-script.js', "c.items[i].su = !chip_match(new Set(suite ? [suite] : []), sets, false);", "c.items[i].su = false;", 'page', 'a chip hides nothing'),
 342: ('report-filter-chips-script.js', "new Set(suite ? [suite] : [])", "new Set([suite])", 'page', 'No suite shows nothing'),
 343: ('report-scenario-feature-map-helper.js', "return d.su || d.tag", "return d.tag", 'page', 'the suite counts for nothing in what is shown'),
 344: ('report-export-function.js', "c.items[i].su = false; ", "", 'page', 'Clear All leaves the suite in force'),
 345: ('report-filter-bar-script.js', ".suite-toggle.suite-active, ", "", 'page', 'the count on Filters leaves the suites out'),
 346: ('report-filter-chips-script.js', "row.classList.contains('suite-filters') ? 'suite' : ", "", 'page', "the row's Clear clears another"),
 347: ('report-url-hash-function.js', "names('suites', chip_values('suite', 'in'));", "", 'page', 'the address does not say the suites'),
 348: ('report-url-hash-function.js', "if (chips('suite', tagNames(raw.suites), 'in')) filter_suites();", "", 'page', 'the address is not read for the suites'),
 349: ('report-navigation-script.js', "else if (k === 'suites') v.split(',').forEach(function (s) { out['suite:' + decode(s)] = '1'; });", "", 'page', 'a second chip is no step of its own for Back'),
 350: ('report-features-tools-script.js', "d = !x - !y || ", "d = ", 'page', 'Sort puts the unnamed first'),
 351: ('report-search-function.js', "all.has(w) ? suite === w : suite.indexOf(w) >= 0", "suite === w", 'jint', 'suite: wants the whole name'),
 362: ('report-search-function.js', "all.has(w) ? suite === w : suite.indexOf(w) >= 0", "suite.indexOf(w) >= 0", 'jint', "a project's whole name is a part of another's"),
 363: ('report-search-function.js', "if (known().has(qualifier_feature_text(parts.slice(i, j).join(',')))) end = j;", "", 'jint', 'a comma of a name ends it'),
 364: ('report-search-function.js', " c.featureNames.add(d.featureWhole);", "", 'jint', "a feature's name with its project after it is no name there is"),
 365: ('report-search-function.js', "function several_suites() { return page_suites().size > 0; }", "function several_suites() { return !!document.querySelector('details.feature[data-suite]'); }", 'page', 'the page is walked for a project at every question'),
 366: ('report-search-results-script.js', "function plain(v) { return v.replace(/\"/g, '').toLowerCase(); }", "function plain(v) { return v.toLowerCase(); }", 'page', 'a row with a quote in its name cannot be switched off'),
 367: ('report-search-results-script.js', "wraps: key === 'suite', count", "wraps: false, count", 'page', "the sidebar cuts a project's name"),
 368: ('report-search-ui-script.js', "wraps: key === 'suite' })", "wraps: false })", 'page', "a suggestion cuts a project's name"),
 369: ('report-search-ui-script.js', "if (o.wraps) go_on_after_dots(label);", "", 'page', "a suggestion's name goes on inside a word"),
 370: ('report-features-tools-script.js', " || (x < y ? -1 : x > y ? 1 : 0);", ";", 'page', 'Sort mixes two projects whose names differ in case'),
 371: ('report-url-hash-function.js', "if (!b && family === 'suite') b = absent_suite_chip(v);", "", 'page', "a link to an absent project shows every other's tests"),
 372: ('report-filter-chips-script.js', "if (s === 'off' && b.hasAttribute('data-absent')) b.parentNode.removeChild(b);", "", 'page', "an absent project's chip stays when it is taken off"),
 373: ('report-search-ui-script.js', "!chip.hasAttribute('data-absent') && ", "", 'page', 'an absent project is suggested'),
 374: ('report-filter-chips-script.js', "if (held && !chip.isConnected) filter_chips(family)[0].focus();", "", 'page', "the keyboard's place goes with an absent project's chip"),
 376: ('report-url-hash-function.js', "document.dispatchEvent(new CustomEvent('kron-filters-applied'));", "", 'page', 'the count on Filters is what it was before Back'),
 377: ('report-jump-to-failure-function.js', "function (el) { return el.style.display !== 'none'; }", "function () { return true; }", 'page', 'Next Failure goes through what the filters hide'),
 378: ('report-jump-to-failure-function.js', "next.setAttribute('aria-disabled', String(!failures.length));", "", 'page', 'Next Failure looks like one to press with nowhere to go'),
 379: ('report-jump-to-failure-function.js', "document.addEventListener('kron-filter-change', count_failures);", "", 'page', "Next Failure's count is of before the filter"),
 380: ('report-search-index.js', " && !(ch.name === 'f' && c.items[j].q)", "", 'deep', 'what a qualifier leaves out is said to be found'),
 352: ('report-search-function.js', "if (key.toLowerCase() === 'suite' && !suites) return all;", "", 'jint', 'suite: is a key on every page'),
 353: ('report-search-results-script.js', "if (several_suites()) facetNames(r, into, 'suite', 'Suites', 'More suites\\u2026');", "", 'page', "the Search tab's sidebar has no suites"),
 354: ('report-search-results-script.js', "if (key !== 'dep' && name in counts) return;", "if (key !== 'dep') return;", 'page', 'the sidebar counts none for several names in one'),
 356: ('report-search-ui-script.js', "k.key !== 'suite:' || several_suites()", "k.key !== 'suite:'", 'page', 'the builder does not name the key'),
 357: ('report-search-ui-script.js', "if (keyed && keyed[2].toLowerCase() === 'suite' && !several_suites()) keyed = null;", "", 'page', 'the builder suggests suites on every page'),
 358: ('report-search-ui-script.js', "none ? 'no suite' : chip.getAttribute('data-' + row)", "chip.getAttribute('data-' + row)", 'page', 'the builder suggests a name nobody has'),
 359: ('advanced-search.js', "suites = !!opts.suites;", "suites = true;", 'jint', 'the builder colours the key on every page'),
 360: ('advanced-search.js', "if (bare && (bare[2] !== 'suite' || suites)) {", "if (bare) {", 'jint', 'a bare suite: is a key on every page'),
 361: ('report-search-function.js', "if (!whose.length) return null;", "", 'jint', 'a suite with no name finds everything'),
 # after the third reading of the review
 410: ('report-jump-to-failure-function.js', "if (row && row_or_card(row, el) === row) jump_into_view(row);\n    else ", "", 'jump', 'a failed row far down a long table is out of sight'),
 411: ('report-url-hash-function.js', "target = row_or_card(el, el.closest('details.scenario-parameterized') || el);", "target = el.closest('details.scenario-parameterized') || el;", 'jump', 'a link to a row far down a long table does not show it'),
 412: ('report-scenario-feature-map-helper.js', " tags.add(t.replace(/\"/g, ''));", "", 'jint', 'a tag with double quotes in its name cannot be asked for'),
 413: ('report-search-results-script.js', "new Set(Array.from(its, function (name) { var p = plain(name); return spelt[p] = spelt[p] || name; }))", "Array.from(its, function (name) { var p = plain(name); return spelt[p] = spelt[p] || name; })", 'tags', 'a result with two spellings of a tag counts twice'),
 # after the second reading of the review
 405: ('report-features-tools-script.js', "            count_failures();", "", 'jump', "Next Failure's count is of the order before a sort"),
 406: ('report-search-ui-script.js', "k.key !== 'suite:' || several_suites()", "true", 'page', 'the builder names the key on every page'),
 407: ('report-search-ui-script.js', " && (!none || row === 'suite')", "", 'build', 'the builder suggests a tag nobody has'),
 408: ('report-search-results-script.js', "!(v in spelt)", "true", 'page', 'what the query names has a second row'),
 409: ('suites-styles.css', ".search-option-wraps .search-option-label, .search-side-name.wraps {", ".never {", 'page', "a project's name is cut where it is chosen by"),
 387: ('report-jump-to-failure-function.js', "_failureAt && _failureAt.compareDocumentPosition(f) & 4", "failures.indexOf(f) === failures.indexOf(_failureAt) + 1", 'jump', 'a press begins again where a filter hides the failure last shown'),
 388: ('report-jump-to-failure-function.js', " || failures[0]", "", 'jump', 'there is no first failure to go to'),
 389: ('report-jump-to-failure-function.js', ":not([data-not-a-test])", "", 'jump', 'what is no test is a failure to go to'),
 390: ('report-jump-to-failure-function.js', "(failed_row(el) || el)", "el", 'jump', "a data-driven test's failure is not shown from another tab"),
 391: ('report-jump-to-failure-function.js', "return r.closest('table').style.display !== 'none';", "return true;", 'jump', 'the failed row is chosen in the table nobody sees'),
 392: ('report-jump-to-failure-function.js', "for (var p = el; p; p = p.parentElement) if (p.localName === 'details') p.setAttribute('open', '');", "el.closest('details.feature').setAttribute('open', ''); el.setAttribute('open', '');", 'jump', 'a failure in a closed rule is not shown'),
 393: ('report-jump-to-failure-function.js', "if (row) row.click();", "", 'jump', 'the failed row is not chosen'),
 394: ('report-jump-to-failure-function.js', "if (el.getAttribute('data-status') !== 'Failed') return;", "", 'jump', 'a test that passed is where the count is'),
 395: ('report-jump-to-failure-function.js', "'The filters show no failed scenario'", "next.title", 'jump', 'the button does not say why it is off'),
 396: ('stylesheets.css', '.jump-to-failure[aria-disabled="true"] {', '.jump-to-failure[aria-disabled="never"] {', 'jump', 'the button looks as it does with failures to go to'),
 397: ('report-search-function.js', "Math.min(parts.length, i + most)", "parts.length", 'jint', 'every way of joining a pasted list is tried'),
 398: ('report-search-function.js', "Math.min(parts.length, i + most)", "Math.min(parts.length, i + most - 1)", 'jint', 'the name with the most commas is not known'),
 399: ('report-search-results-script.js', "counts = Object.create(null)", "counts = {}", 'tab', 'a tag called constructor is not counted'),
 400: ('report-search-results-script.js', "return spelt[p] = spelt[p] || name;", "return spelt[p] = name;", 'page', 'two names that are one to a query are two rows'),
 401: ('report-filter-chips-script.js', "    go_on_after_dots(chip);", "", 'page', "an absent project's name goes on inside a word"),
 402: ('report-search-results-script.js', "if (o.wraps) go_on_after_dots(name);", "", 'page', "a row of the sidebar goes on inside a word"),
}
def cs(t): return '"' + t.replace('\\', '\\\\').replace('"', '\\"').replace('\n', '\\n') + '"'
open(SRC + 'Mutant.cs', 'w', encoding='utf-8', newline='').write('''namespace Kronikol;

public static class Mutant
{
    private static readonly int Number = int.TryParse(Environment.GetEnvironmentVariable("KRON_MUTANT"), out var n) ? n : 0;

    public static bool Is(int number) => Number == number;

    private static readonly Dictionary<int, (string File, string Old, string New)> Scripts = new()
    {
''' + ''.join(f'        [{n}] = ({cs(f)}, {cs(a)}, {cs(b)}),\n' for n, (f, a, b, _, _) in SCRIPTS.items()).replace('\\\\u2026', '\\u2026') + '''    };

    public static string Script(string name, string text)
    {
        if (!Scripts.TryGetValue(Number, out var mutant) || !name.EndsWith(mutant.File, StringComparison.Ordinal))
            return text;
        var at = text.IndexOf(mutant.Old, StringComparison.Ordinal);
        if (at < 0 || text.IndexOf(mutant.Old, at + 1, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException($"break {Number}: its text is not in {name} once");
        return text.Replace(mutant.Old, mutant.New, StringComparison.Ordinal);
    }
}
''')
for n, (f, a, b, g, w) in SCRIPTS.items():
    text = open(SRC + 'Reports/' + f, encoding='utf-8').read().replace('\r\n', '\n'); a = a.replace('\\u2026', '\u2026')
    assert text.count(a) == 1, (n, f, text.count(a)); listed.append((n, g, w))
sub(GEN, [('''        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    // A report script with its fenced''', '''        using var reader = new StreamReader(stream);
        return Mutant.Script(n, reader.ReadToEnd().Replace("\\r\\n", "\\n"));
    });

    // A report script with its fenced''')])
sub(SRC + 'Constants/Stylesheets.cs', [('        return reader.ReadToEnd();\n', '        return Mutant.Script(fileName, reader.ReadToEnd().Replace("\\r\\n", "\\n"));\n')])
for f in ('JintTestBase.cs', 'SearchPage.cs'):
    p = ROOT + 'tests/Kronikol.Tests.SearchEngine/' + f; t = open(p, encoding='utf-8').read()
    assert t.count('reader.ReadToEnd()') == 1, (f, t.count('reader.ReadToEnd()'))
    open(p, 'w', encoding='utf-8', newline='').write(t.replace('reader.ReadToEnd()', 'Kronikol.Mutant.Script(resourceName, reader.ReadToEnd().Replace("\\r\\n", "\\n"))'))
# ─── the row ───
m(301, 'row', 'the row is in every page', GEN, '        if (severalSuites)\n        {\n            body.Append("""<div class="suite-filters">', '        if ((severalSuites || Mutant.Is(301)) && !Mutant.Is(302))\n        {\n            body.Append("""<div class="suite-filters">')
listed.append((302, 'row', 'there is no row'))
m(303, 'row', 'No suite is where its name sorts', GEN, 'features.GroupBy(f => f.Suite).OrderBy(g => g.Key is null).', 'features.GroupBy(f => f.Suite).OrderBy(g => !Mutant.Is(303) && g.Key is null).')
m(304, 'row', "a chip counts features", GEN, 'project.Key ?? "No suite", project.Sum(f => f.Scenarios.Length)', 'project.Key ?? "No suite", Mutant.Is(304) ? project.Count() : project.Sum(f => f.Scenarios.Length)')
m(305, 'row', 'No suite is a project of that name', GEN, 'none: project.Key is null', 'none: project.Key is null && !Mutant.Is(305)')
m(306, 'row', 'the row has no Clear', GEN, 'body.Append(GroupClear("suite"));', 'if (!Mutant.Is(306)) body.Append(GroupClear("suite"));')
m(307, 'row', "Clear All's title leaves suite: out", GEN, '{(FeatureSuites.Several(features) ? "suite:, " : "")}', '{(FeatureSuites.Several(features) && !Mutant.Is(307) ? "suite:, " : "")}')
m(308, 'row', "the button's rows leave the suites out", GEN, 'if (FeatureSuites.Several(features)) rows.Add("suites");', 'if (FeatureSuites.Several(features) && !Mutant.Is(308)) rows.Add("suites");')
m(309, 'row', 'the words on a query do not name suite:', GEN, 'WithSuiteForm(string html, bool severalSuites) => !severalSuites ? html : html', 'WithSuiteForm(string html, bool severalSuites) => (!severalSuites || Mutant.Is(309)) && !Mutant.Is(310) ? html : html')
listed.append((310, 'row', 'the words name suite: on every page'))
m(311, 'row', 'Sort has Suite on every page', GEN, '(severalSuites ? "<option value=\\"suite\\">', '((severalSuites || Mutant.Is(311)) && !Mutant.Is(312) ? "<option value=\\"suite\\">')
listed.append((312, 'row', 'Sort has no Suite'))
# ─── the verbs ───
O, N = Q + 'QueryCommand.Overview.cs', Q + 'QueryCommand.Narrative.cs'
m(321, 'verbs', '--suite keeps nothing out', O, 'scenarios = [.. index.Scenarios.Where(s => string.Equals(s.Suite, suite, StringComparison.Ordinal))];', 'scenarios = [.. index.Scenarios.Where(s => Mutant.Is(321) || string.Equals(s.Suite, suite, StringComparison.Ordinal))];')
m(322, 'verbs', 'a suite the report does not hold is taken', O, 'if (!ReportHistory.Holds(index, suite, error))', 'if (!Mutant.Is(322) && !ReportHistory.Holds(index, suite, error))')
m(323, 'verbs', "another project's scenario is taken by its address", O, 'if (options.SuiteOverride is not { } name || scenarios.Contains(one))', 'if (options.SuiteOverride is not { } name || Mutant.Is(323) || scenarios.Contains(one))')
m(324, 'verbs', 'the unnamed suite cannot be asked for', O, 'var suite = HistorySuites.Asked(name);', 'var suite = Mutant.Is(324) ? name : HistorySuites.Asked(name);')
m(325, 'verbs', 'the footer counts the whole report', O, '{whole.Count - notATest} scenarios in the {(options.SuiteOverride is null ? "report" : "suite")}', '{(Mutant.Is(325) ? index.Scenarios.Count : whole.Count) - notATest} scenarios in the {(options.SuiteOverride is null ? "report" : "suite")}')
m(326, 'verbs', "failures lists every project's", N, 'scope = whole.Where(s => s.Failed && !s.NotATest).ToList();', 'scope = (Mutant.Is(326) ? index.Scenarios : whole).Where(s => s.Failed && !s.NotATest).ToList();')
# ─── after the review ───
m(381, 'row', "a chip's name does not go on after a dot", GEN, '(family == "suite" ? FeatureSuites.Html(label) :', '(family == "suite" && !Mutant.Is(381) ? FeatureSuites.Html(label) :')
m(382, 'row', "a suite's chip says a click shows only its own", GEN, '(family == "suite" ? SuiteChipClicks :', '(family == "suite" && !Mutant.Is(382) ? SuiteChipClicks :')
m(383, 'verbs', "a test id beside --suite is every project's", N, 'if (options.SuiteOverride is { } name && HistorySuites.Asked(name) is var suite', 'if (options.SuiteOverride is { } name && !Mutant.Is(383) && HistorySuites.Asked(name) is var suite')
m(384, 'verbs', 'a test id beside --suite is not known as a merge numbered it', N, '|| IsNumberedFrom(s.Id, address.TestId!))).ToList()', '|| !Mutant.Is(384) && IsNumberedFrom(s.Id, address.TestId!))).ToList()')
m(385, 'verbs', 'what to ask next leaves the suite out', O, 'options.SuiteOverride is { } suite ? $" --suite', 'options.SuiteOverride is { } suite && !Mutant.Is(385) ? $" --suite')
m(386, 'verbs', 'an ampersand goes to the shell unquoted', Q + 'QueryOptions.cs', 'ContainsAny(" \\t\\"\'&|;<>()")', 'ContainsAny(Mutant.Is(386) ? " \\t\\"\'" : " \\t\\"\'&|;<>()")')
# ─── after the second reading ───
m(403, 'jump', 'the page counts the failed rows of a data-driven test', GEN, 'if (group.Scenarios.Any(s => s.Result == ExecutionResult.Failed) && !group.Scenarios.All(s => s.NotATest)) failedCards++;', 'if (group.Scenarios.Any(s => s.Result == ExecutionResult.Failed) && (Mutant.Is(414) || !group.Scenarios.All(s => s.NotATest))) failedCards += Mutant.Is(403) ? group.Scenarios.Count(s => s.Result == ExecutionResult.Failed) : 1;')
listed.append((414, 'jump', 'the page counts a data-driven group of what is no test'))
m(415, 'jump', 'a data-driven group of what is no test is a failure to go to', GEN, '{(scenarios.All(s => s.NotATest) ? " data-not-a-test=', '{(scenarios.All(s => s.NotATest) && !Mutant.Is(415) ? " data-not-a-test=')
m(404, 'jump', 'the page counts what is no test', GEN, 'if (failed && !scenario.NotATest) failedCards++;', 'if (failed && (Mutant.Is(404) || !scenario.NotATest)) failedCards++;')
listed.sort(); assert len({n for n, _, _ in listed}) == len(listed)
open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'breaks-r2.txt'), 'w', encoding='utf-8', newline='\n').writelines(f'{n}\t{g}\t{w}\n' for n, g, w in listed)
print(len(listed), 'breaks')
