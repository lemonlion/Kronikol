var searchTimeoutId;

function toggle_search_help() {
    var panel = document.querySelector('.search-help-panel');
    if (panel) panel.style.display = panel.style.display === 'none' ? '' : 'none';
}

// A single search match is revealed fully: the scenario opens along with every section
// that can hold matched content and might start closed under a configured toggle default
// (steps, background steps, diagrams), plus an enclosing rule section — a match inside a
// closed rule would otherwise stay invisible. Raw Plant UML disclosures deliberately stay
// closed (they always were; a deep hit on diagram source is one click away, documented).
// What the search opened: emptying the search closes those, and only those (5.2.0): until then it closed every scenario, the
// one a link had just opened too (plans/BACK_BUTTON_NAVIGATION_PLAN.md S8)
var _openedBySearch = [];
function revealSingleMatch(el) {
    // the match shows: its feature (closed from the start on a long report, so until 5.2.0 the match opened out of
    // sight), its rule and the scenario
    [el.closest('details.feature'), el.closest('details.rule'), el].forEach(function(d) {
        if (d && !d.open) { _openedBySearch.push(d); d.setAttribute('open', ''); }
    });
}

// The sections a match needs, on the row shown, so this runs once the search has chosen its row. No other row's, as the
// reader's choices there are not the search's to change, and each once until the search is emptied, so one the reader closes
// stays closed.
var _sectionsRevealed = new WeakSet();
function revealMatchSections(el) {
    var shown = el.querySelector('.param-detail-panel:not([style*="display"])') || el;
    [el.querySelector('details.example-diagrams'), shown.querySelector('details.scenario-steps'), shown.querySelector('details.scenario-background')].forEach(function(section) {
        if (section && !_sectionsRevealed.has(section)) {
            _sectionsRevealed.add(section);
            if (typeof selectRowSearchOpens === 'function') selectRowSearchOpens(shown, section);
            else section.setAttribute('open', '');
        }
    });
}
// Emptying the field, Clear All and an address with another search or none each end that search, so the next one reveals afresh.
function forget_sections_revealed() {
    _sectionsRevealed = new WeakSet();
}

function close_opened_by_search() {
    forget_sections_revealed();
    _openedBySearch.forEach(function(d) { d.removeAttribute('open'); });
    if (typeof closed_at_once === 'function') closed_at_once(_openedBySearch);
    _openedBySearch = [];
}

// The outline rows the search chose, each with the row the reader had (SEARCH_PLAN B5): emptying the search takes its
// marks off the rows and puts back a row it chose, as it closes only what it opened. A row the reader chose since is the
// reader's and stays. Until then the empty search returned before this clean-up, so the rows stayed marked and chosen.
var _rowsChosenBySearch = [];
function choose_search_row(row) {
    if (row.classList.contains('row-active')) return;
    var table = row.closest('table');
    var chosen = null;
    for (var i = 0; i < _rowsChosenBySearch.length; i++)
        if (_rowsChosenBySearch[i].table === table) chosen = _rowsChosenBySearch[i];
    if (!chosen) {
        chosen = { table: table, was: table ? table.querySelector('tbody tr.row-active') : null };
        _rowsChosenBySearch.push(chosen);
    }
    chosen.row = row;
    click_search_row(row);
}
// A row the search chooses or puts back shows as it stands, as the search's choice is not the reader's to keep.
function click_search_row(row) {
    selectRowBySearch = true;
    row.click();
    selectRowBySearch = false;
}
function clear_search_rows() {
    document.querySelectorAll('tr.row-search-match').forEach(function(r) { r.classList.remove('row-search-match'); });
    _rowsChosenBySearch.forEach(function(c) {
        if (c.was && c.row.classList.contains('row-active') && !c.was.classList.contains('row-active')) click_search_row(c.was);
    });
    _rowsChosenBySearch = [];
}

function search_scenarios() {
    if (searchTimeoutId)
        clearTimeout(searchTimeoutId);
    searchTimeoutId = null;
    // an emptied search answers at once (5.2.0): it is the end of the run, and Back right after it has to see it
    var bar = document.getElementById('searchbar');
    if (bar && !bar.value) { run_search_scenarios(); return; }

    searchTimeoutId = setTimeout(function () {
        searchTimeoutId = null;
        run_search_scenarios();
    }, 300);
}
// Enter, and leaving the field, answer at once (5.2.0, plans/BACK_BUTTON_NAVIGATION_PLAN.md 4.8): a word typed is one
// entry of the session history, and Back right after Enter undoes it with no wait.
function flush_search() {
    if (!searchTimeoutId) return;
    clearTimeout(searchTimeoutId);
    searchTimeoutId = null;
    run_search_scenarios();
}
// only where there is a page: the search's own tests load this file with none (tests/Kronikol.Tests.SearchEngine)
if (typeof document !== 'undefined') {
    document.addEventListener('keydown', function (e) { if (e.key === 'Enter' && e.target && e.target.id === 'searchbar') flush_search(); }, true);
    document.addEventListener('change', function (e) { if (e.target && e.target.id === 'searchbar') flush_search(); }, true);
}

// Every filter can be written in the search (5.0.0, plans/OPTION_C_PLAN.md S6, D16): tags (@tag) and statuses ($status)
// could already, and dependencies, duration and happy paths are qualifiers, a key and a colon, as GitHub's search writes
// them. dep:cow is a scenario that calls a dependency whose name holds "cow" (case, spaces and punctuation ignored;
// quotes for a name with spaces, commas for any of several); duration: compares a scenario's own time (the first-call
// warm-up left out, as the duration filter does) with >, >=, <, <=, = or a range a..b, in ms, s or m, or the report's
// percentiles p50 to p99, a bare value meaning at least; is:happy is a happy path. !! or not negates one. A qualifier
// only narrows: it combines with the rest of the search, and with the others, by AND. Only these keys, and never inside
// quotes, so a search for "status: 400" or "milk:" is still text. The qualifiers are taken out before the search runs,
// so the search, its deep search of the diagrams and the link see the rest, and a flag of their own hides a scenario.
// feature:pancake is a scenario of a feature whose name holds "pancake" (quotes and commas as dep:), and a - right
// before any qualifier negates it as !! does, -dep:payment as GitHub's search writes it (SEARCH_PLAN 4.4); tag: and
// status: are words of the advanced search, as @ and $ are (advanced-search.js), and stay in the rest.
// suite:orders is a scenario of a test project whose name holds "orders" (quotes and commas as dep:), in a merged report of
// several (#152); on any other page it is no key, and the text it was.
var SEARCH_QUALIFIER = /(^|[\s(])(!!\s*|not\s+|-)?(dep|dependency|duration|is|feature|suite):("[^"]*"|[^\s()"]+)/gi;
var DURATION_UNIT = { ms: 1, s: 1000, m: 60000, min: 60000 };
// a name's letters and digits, in every alphabet: until 5.2.7 only a to z and 0 to 9 were kept, so dep:Ödeme matched
// Deme Service and a name in other letters (支付) was no name at all
function qualifier_name(s) { return String(s).toLowerCase().replace(/[^\p{L}\p{N}]/gu, ''); }
// Where a qualifier stands: in quotes, where it is text, as the rule above says (until 5.2.7 one was read there too);
// inside a group that !! or not negates, where reading it as a narrowing would turn the search round, so it stays text
// and the bar says so (until 5.2.7 !!(dep:x) showed the scenarios calling x); or anywhere else, where it narrows.
function qualifier_place(input, at) {
    var negated = [], quoted = false;
    for (var i = 0; i < at; i++) {
        var ch = input.charAt(i);
        if (ch === '"') quoted = !quoted;
        else if (quoted) continue;
        else if (ch === '(') negated.push(/(!!\s*|\bnot\s+)$/i.test(input.slice(0, i)));
        else if (ch === ')') negated.pop();
    }
    if (quoted) return 'quoted';
    return negated.indexOf(true) >= 0 ? 'negated' : 'top';
}
function qualifier_ms(v, percentiles) {
    v = v.toLowerCase();
    if (percentiles[v] !== undefined) return percentiles[v];
    var m = /^(\d+(?:\.\d+)?)(ms|s|m|min)?$/.exec(v);
    return m ? parseFloat(m[1]) * DURATION_UNIT[m[2] || 's'] : null;
}
// a scenario's own time, as the duration filter reads it
function qualifier_own_ms(d) {
    if (!d.el.hasAttribute('data-duration-ms')) return null;
    return parseFloat(d.el.getAttribute('data-duration-ms')) - parseFloat(d.el.getAttribute('data-warmup-ms') || '0');
}
// a feature's name as feature: compares it: its spaces one each, without case (SEARCH_PLAN 4.4)
// without the double quotes a name can hold: a query puts it between two, and has no way to write one
function qualifier_feature_text(s) { return String(s).replace(/"/g, '').replace(/\s+/g, ' ').trim().toLowerCase(); }
// whose a feature is, in a merged report of several test projects (#152): its suite as its card names it, "no suite" where
// its own report named none; '' in every other report, whose cards name none
function feature_suite(f) {
    return f && f.hasAttribute('data-suite') ? f.getAttribute('data-suite') || 'no suite' : '';
}
// a scenario's feature's name, as its card's summary shows it: the summary's own text, not the endpoint and the tags
// drawn after it; read once, and kept on the scenario's item, the name with its suite beside it
function qualifier_feature_name(d) {
    if (d.featureName === undefined) {
        var summary = d.f ? d.f.querySelector('summary') : null, name = '', suite = feature_suite(d.f);
        for (var n = summary ? summary.firstChild : null; n; n = n.nextSibling) if (n.nodeType === 3) name += n.nodeValue;
        d.featureName = qualifier_feature_text(name);
        d.featureWhole = suite ? d.featureName + ' (' + qualifier_feature_text(suite) + ')' : d.featureName;
    }
    return d.featureName;
}
// the test projects of a merged report of several, each as a query's name is compared with it, and none of any other report's,
// where suite: is no key: kept beside what else the page is read for once
function page_suites() {
    var c = typeof fc === 'function' ? fc() : null;
    if (!c) return new Set();
    if (!c.suiteNames) c.suiteNames = new Set((c.suites || []).map(function (s) { return qualifier_feature_text(s || 'no suite'); }));
    return c.suiteNames;
}
// whether the page holds several test projects' features, and suite: is a key
function several_suites() { return page_suites().size > 0; }
// the page's features as a query can name them: by name, and in a merged report of several projects with the project after it
function page_features() {
    var c = typeof fc === 'function' ? fc() : null;
    if (!c) return new Set();
    if (!c.featureNames) {
        c.featureNames = new Set();
        c.items.forEach(function (d) { c.featureNames.add(qualifier_feature_name(d)); c.featureNames.add(d.featureWhole); });
    }
    return c.featureNames;
}
// the names a value asks for any of. A comma ends one, but for a comma that is in a whole name there is (known gives those), as the
// query builder writes a name as it stands: suite:"Payments, nightly" is one project's, and no other's called Payments. No more words
// are tried together than a name there is has: a pasted list of 1,200 held the page for ten seconds
function qualifier_names(value, known) {
    var parts = value.split(','), names = [], most = 0;
    if (parts.length > 1) known().forEach(function (n) { most = Math.max(most, n.split(',').length); });
    for (var i = 0, end; i < parts.length; i = end) {
        end = i + 1;
        for (var j = Math.min(parts.length, i + most); j > end; j--) if (known().has(qualifier_feature_text(parts.slice(i, j).join(',')))) end = j;
        names.push(qualifier_feature_text(parts.slice(i, end).join(',')));
    }
    return names.filter(Boolean);
}
// one qualifier as a test of a scenario; null when it cannot be read, and it stays text
function search_qualifier(key, value, negated, percentiles) {
    key = key.toLowerCase();
    if (value.charAt(0) === '"') value = value.slice(1, -1);
    var test = null;
    if (key === 'dep' || key === 'dependency') {
        var wants = value.split(',').map(qualifier_name).filter(Boolean);
        if (!wants.length) return null;
        test = function (d) {
            var names = Array.from(d.deps || []).map(qualifier_name);
            return wants.some(function (w) { return names.some(function (n) { return n.indexOf(w) >= 0; }); });
        };
    } else if (key === 'duration') {
        var range = /^(.+?)\.\.(.+)$/.exec(value);
        if (range) {
            var lo = qualifier_ms(range[1], percentiles), hi = qualifier_ms(range[2], percentiles);
            if (lo === null || hi === null) return null;
            test = function (d) { var t = qualifier_own_ms(d); return t !== null && t >= lo && t <= hi; };
        } else {
            // duration:"" has no value at all: until 5.2.7 reading one threw, and the search did nothing
            var m = /^(>=|<=|>|<|=)?(.+)$/.exec(value);
            if (!m) return null;
            var op = m[1] || '>=', at = qualifier_ms(m[2], percentiles);
            if (at === null) return null;
            test = function (d) {
                var t = qualifier_own_ms(d);
                if (t === null) return false;
                return op === '>' ? t > at : op === '>=' ? t >= at : op === '<' ? t < at : op === '<=' ? t <= at : Math.abs(t - at) < 0.5;
            };
        }
    } else if (key === 'is') {
        if (!/^happy(-?paths?)?$/.test(value.toLowerCase())) return null;
        test = function (d) { return !!d.isHappy; };
    } else if (key === 'feature') {
        var parts = qualifier_names(value, page_features);
        if (!parts.length) return null;
        // feature:"Messages (Orders.Tests)", as the builder writes it, is one project's of several that have a Messages; what
        // only a suite's name holds is no part of a feature's, so a match begins in the name
        test = function (d) {
            var name = qualifier_feature_name(d);
            return parts.some(function (p) { var at = d.featureWhole.indexOf(p); return at >= 0 && at < name.length; });
        };
    } else if (key === 'suite') {
        // a project's whole name is that project, though another's begins with it as Shop.Tests.EndToEnd does with Shop.Tests, and
        // anything else is a part of a name
        var all = page_suites(), whose = qualifier_names(value, page_suites);
        if (!whose.length) return null;
        test = function (d) {
            var suite = qualifier_feature_text(feature_suite(d.f));
            return whose.some(function (w) { return all.has(w) ? suite === w : suite.indexOf(w) >= 0; });
        };
    }
    if (!test) return null;
    return negated ? function (d) { return !test(d); } : test;
}
// the search, split into its qualifiers and the rest; an operator a qualifier leaves dangling goes with it, a legacy and
// or or among them (@smoke and dep:x left @smoke and, which matched nothing, until 5.2.7). A tag: or status: in the rest
// that cannot be read is named with the others, and a status name that is neither an execution result nor one of
// statuses, the names the report's scenarios carry beside them, is read as the text it was (SEARCH_PLAN 4.4)
function split_search_qualifiers(input, statuses) {
    var quals = [], bad = [], inGroup = [], percentiles = {};
    var box = document.querySelector('.duration-filters');
    if (box) ['p50', 'p90', 'p95', 'p99'].forEach(function (k) { var v = parseFloat(box.getAttribute('data-' + k)); if (!isNaN(v)) percentiles[k] = v; });
    var suites = several_suites();
    SEARCH_QUALIFIER.lastIndex = 0;
    var rest = input.replace(SEARCH_QUALIFIER, function (all, lead, negated, key, value, offset) {
        if (key.toLowerCase() === 'suite' && !suites) return all;
        var place = qualifier_place(input, offset + lead.length);
        if (place === 'quoted') return all;
        var q = place === 'top' ? search_qualifier(key, value, !!negated, percentiles) : null;
        // one inside a group that !! or not negates is text whatever its value, and is named so
        if (!q) { var item = all.slice(lead.length).trim(); bad.push(item); if (place === 'negated') inGroup.push(item); return all; }
        quals.push(q);
        return lead + ' ';
    });
    if (quals.length) {
        for (var i = 0, prev = null; i < 6 && prev !== rest; i++) {
            prev = rest;
            rest = rest.replace(/(&&|\|\||\band\b|\bor\b)\s*(?:&&|\|\||\band\b|\bor\b)/gi, '$1')
                .replace(/\(\s*(&&|\|\||\band\b|\bor\b)/gi, '(').replace(/(&&|\|\||\band\b|\bor\b)\s*\)/gi, ')')
                .replace(/\(\s*\)/g, ' ').replace(/^\s*(?:&&|\|\||\band\b|\bor\b)/i, '')
                .replace(/(?:&&|\|\||\band\b|\bor\b)\s*$/i, '').replace(/!!\s*(?=$|&&|\|\||\))/g, '');
        }
        rest = rest.replace(/\s+/g, ' ').trim();
    }
    var read = searchTokenQualifiers(rest, statuses || []);
    return { quals: quals, rest: read.text, bad: bad.concat(read.bad), inGroup: inGroup };
}
// the names status: reads besides the execution results (SEARCH_PLAN 4.4)
function search_status_names(c) {
    var names = [];
// kron:verdicts
    // the history verdicts this report's scenarios carry: status:flaky as $flaky
    c.items.forEach(function (item) {
        if (item.verdicts) item.verdicts.forEach(function (v) { if (names.indexOf(v) < 0) names.push(v); });
    });
// kron:/verdicts
    return names;
}

// What a query leaves out, scenario by scenario, read the one way the filter field and the search both read it (5.12.0):
// its qualifiers apart, each a test of its own (q), then the advanced search of the rest, or the legacy one where the
// advanced cannot read it (sr). Nothing on the page changes. Returns { q, sr, bad, inGroup, input, empty, count, single,
// words }: q and sr in fc().items' order; input the rest as the deep search reads it; empty when the rest holds nothing
// to search for, so the qualifiers alone decide; single the scenario matched when there is one; words what the rows of a
// parameterized scenario are matched with.
function search_query_flags(c, value) {
    var parts = split_search_qualifiers(value || '', search_status_names(c));
    var n = c.items.length, q = new Array(n), sr = new Array(n);
    for (var qi = 0; qi < n; qi++) {
        var qItem = c.items[qi];
        q[qi] = parts.quals.length > 0 && !parts.quals.every(function (test) { return test(qItem); });
        sr[qi] = false;
    }
    var out = { q: q, sr: sr, bad: parts.bad, inGroup: parts.inGroup, input: parts.rest.toLowerCase().trim(), empty: false, count: 0, single: null, words: [] };
    let input = out.input;

    // Advanced search path: when input contains &&, ||, or !!
    if (isAdvancedSearch(input)) {
        if (input.length === 0) {
            out.empty = true;
            return out;
        }

        let advancedFailed = false;
        for (let i = 0; i < n; i++) {
            let item = c.items[i];
            // what the Tags row filters on, Happy Path with it (plans/TAGS_PLAN.md §4.8), compared without case
            let tags = search_tags(item.el);

// kron:verdicts
            let result = advancedSearchMatch(input, item.searchText, tags, item.status, item.verdicts);
// kron:else
//|            let result = advancedSearchMatch(input, item.searchText, tags, item.status);
// kron:/verdicts
            if (result === null) {
                advancedFailed = true;
                break;
            }
            sr[i] = !result;
            if (result) {
                out.count++;
                out.single = item.el;
            }
        }

        if (!advancedFailed) {
            out.words = advancedSearchTokenise(input).filter(function(t) { return t.type === 'text' || t.type === 'phrase'; }).map(function(t) { return t.value; });
            return out;
        }
        // If advancedFailed, fall through to legacy path
        out.count = 0;
        out.single = null;
    }

    // Legacy search path
    let split = splitLegacyTagExpression(input);
    let tagExpr = split.tagExpr;
    let searchTokens = parseSearchTokensIncludingQuotes(split.textInput);

    if (searchTokens.length === 0 && !tagExpr) {
        for (let i = 0; i < n; i++) sr[i] = false;
        out.empty = true;
        return out;
    }

    // Match at the scenario level
    for (let i = 0; i < n; i++) {
        let textMatch = true;
        if (searchTokens.length > 0) {
            let text = c.items[i].searchText;
            for (let j = 0; j < searchTokens.length; j++) {
                if (!text.includes(searchTokens[j])) {
                    textMatch = false;
                    break;
                }
            }
        }
        let tagMatch = true;
        if (tagExpr) {
            tagMatch = evaluateTagExpression(tagExpr, search_tags(c.items[i].el));
        }
        sr[i] = !(textMatch && tagMatch);
        if (textMatch && tagMatch) {
            out.count++;
            out.single = c.items[i].el;
        }
    }
    out.words = searchTokens;
    return out;
}

// For parameterized groups: highlight matching row(s) based on per-row search data, the first chosen; with no words,
// no row is marked
function highlight_search_rows(words) {
    if (words.length === 0) {
        document.querySelectorAll('tr.row-search-match').forEach(function(r) { r.classList.remove('row-search-match'); });
        return;
    }
    document.querySelectorAll('details.scenario-parameterized').forEach(function(group) {
        if (group.style.display === 'none') return;
        var rows = group.querySelectorAll('tr[data-row-search]');
        var firstMatchRow = null;
        for (var ri = 0; ri < rows.length; ri++) {
            var tbl = rows[ri].closest('table');
            if (tbl && tbl.style.display === 'none') { rows[ri].classList.remove('row-search-match'); continue; }
            var rowText = rows[ri].getAttribute('data-row-search') || '';
            var allMatch = true;
            for (var j = 0; j < words.length; j++) {
                if (!rowText.includes(words[j])) { allMatch = false; break; }
            }
            if (allMatch && !firstMatchRow) { firstMatchRow = rows[ri]; }
            rows[ri].classList.toggle('row-search-match', allMatch);
        }
        if (firstMatchRow) choose_search_row(firstMatchRow);
    });
}

// The filter field's run (#searchbar): the query's flags put on the scenarios, the deep search handed the rest, the
// scenarios shown or hidden by the flags with the other filters' (applyVisibility), the address written, a single match
// opened and the rows of a parameterized scenario marked. A run first stops a timer still waiting to run it (a word typed,
// then Back or Clear All), which would run it again with the results of the instant pass alone. The deep search goes
// first, as words it has read already are answered at once, on the flags (5.27.2: the scenarios it found were hidden as
// the instant pass left them and shown again as it answered, and the readout, the timeline and the components drew both).
function run_search_scenarios() {
    if (searchTimeoutId) {
        clearTimeout(searchTimeoutId);
        searchTimeoutId = null;
    }
    var c = fc();
    var bar = document.getElementById('searchbar');
    var r = search_query_flags(c, bar ? bar.value : '');
    for (var i = 0; i < c.items.length; i++) {
        c.items[i].q = r.q[i];
        c.items[i].sr = r.sr[i];
    }
    // a qualifier that cannot be read stays text, and the field says so
    if (bar) {
        bar.classList.toggle('kron-q-bad', r.bad.length > 0);
        if (r.bad.length) bar.setAttribute('data-q-bad', r.bad.join(' ')); else bar.removeAttribute('data-q-bad');
    }
    if (r.empty) {
        close_opened_by_search();
        clear_search_rows();
        applyVisibility(c);
        update_url_hash();
        if (window._kronDeepReset) window._kronDeepReset();
        return;
    }
    if (window._kronDeepQuery) window._kronDeepQuery(r.input);
    applyVisibility(c);
    update_url_hash();
    // Single match: expand scenario with diagrams
    if (r.count === 1 && r.single) {
        revealSingleMatch(r.single);
    }
    highlight_search_rows(r.words);
    if (r.count === 1 && r.single) revealMatchSections(r.single);
}

// The search's own query (the owner, 2026-10-27: a search gives a page of results, and a result picked goes to it; a
// filter narrows the Features list). It is read as the filter field's is, into flags of its own on each scenario (xq,
// xs) that the Search tab, its marks and its hits read; nothing on the page shows, hides or opens by it. The address
// carries it as search= (report-url-hash-function.js). run_search_query(value) applies value; with none it runs the
// query again.
var _searchQuery = '', _searchQueryBad = [];
function search_query() { return _searchQuery; }
// the qualifiers of the search that cannot be read, each { text, inGroup }, for the Search tab's warning
function search_query_bad() { return _searchQueryBad; }
function run_search_query(value) {
    if (value !== undefined) _searchQuery = value === null ? '' : String(value).trim();
    var c = fc();
    var r = search_query_flags(c, _searchQuery);
    for (var i = 0; i < c.items.length; i++) {
        c.items[i].xq = r.q[i];
        c.items[i].xs = r.sr[i];
    }
    _searchQueryBad = r.bad.map(function (t) { return { text: t, inGroup: r.inGroup.indexOf(t) >= 0 }; });
    update_url_hash();
    if (r.empty) {
        if (window._kronDeepSearchReset) window._kronDeepSearchReset();
        return;
    }
    if (window._kronDeepSearch) window._kronDeepSearch(r.input);
}

// A legacy query's words, where @"a tag" is one word for a tag with spaces (plans/TAGS_PLAN.md §4.8), and a bracket
// written against a tag is a word of its own: until 5.2.7, (@ui or @api) and not @slow, as the wiki's Search-Syntax
// writes it, read (@ui and @api) as words that were no tags. A tag keeps the brackets it closes (@issue(12)), and a
// bracket inside any other word stays in it.
function legacySearchWords(input) {
    var words = [];
    (input.match(/\((?=\(*@)|@"[^"]*"?|\S+/g) || []).forEach(function (w) {
        var tail = 0;
        if (/^@[^"]/.test(w)) {
            var opens = (w.match(/\(/g) || []).length, closes = (w.match(/\)/g) || []).length;
            while (closes - tail > opens && w.charAt(w.length - 1 - tail) === ')') tail++;
        }
        words.push(w.slice(0, w.length - tail));
        for (var i = 0; i < tail; i++) words.push(')');
    });
    return words;
}
// Splits a legacy query into its @tag expression and its plain-text remainder. Shared with the
// deep-search worker (included in its Blob by name), so the two paths cannot drift.
function splitLegacyTagExpression(input) {
    var tagExpr = null;
    var textInput = input;
    if (input.indexOf('@') !== -1) {
        var tagParts = [];
        var textParts = [];
        var tokens = legacySearchWords(input);
        var inTag = false;
        for (var t = 0; t < tokens.length; t++) {
            var tok = tokens[t];
            if (tok.startsWith('@') || tok === 'and' || tok === 'or' || tok === 'not' || tok === '(' || tok === ')') {
                tagParts.push(tok);
                inTag = true;
            } else if (inTag && (tok === 'and' || tok === 'or' || tok === 'not')) {
                tagParts.push(tok);
            } else {
                textParts.push(tok);
                inTag = false;
            }
        }
        if (tagParts.length > 0) {
            tagExpr = tagParts.join(' ');
            textInput = textParts.join(' ');
        }
    }
    return { tagExpr: tagExpr, textInput: textInput };
}

function parseSearchTokensIncludingQuotes(str) {
    let quoteTokens = [];
    for (let match of str.matchAll(/"(.*?)"/g)) {
        let phrase = match[1].trim();
        if (phrase.length > 0) quoteTokens.push(phrase);
    }

    let remaining = str.replace(/"(.*?)"/g, '').trim();

    let simpleTokens = [];
    if (remaining.length > 0) {
        let rawWords = remaining.split(/\s+/);
        for (let i = 0; i < rawWords.length; i++) {
            let token = rawWords[i].trim();
            if (token.length > 0) simpleTokens.push(token);
        }
    }

    return quoteTokens.concat(simpleTokens);
}

function evaluateTagExpression(expr, tags) {
    // Tokenize
    let tokens = [];
    let parts = legacySearchWords(expr);
    for (let i = 0; i < parts.length; i++) {
        let p = parts[i];
        if (p === 'and' || p === 'or' || p === 'not') tokens.push({type: p});
        else if (p === '(') tokens.push({type: 'lparen'});
        else if (p === ')') tokens.push({type: 'rparen'});
        else if (p.startsWith('@"')) tokens.push({type: 'tag', value: p.substring(2).replace(/"$/, '').trim().toLowerCase()});
        else if (p.startsWith('@')) tokens.push({type: 'tag', value: p.substring(1).toLowerCase()});
        else tokens.push({type: 'tag', value: p.toLowerCase()});
    }
    let pos = {i: 0};
    function parseOr() {
        let left = parseAnd();
        while (pos.i < tokens.length && tokens[pos.i].type === 'or') {
            pos.i++;
            // the right side is read whatever the left says: left unread, the expression stopped at it, and @a and @b
            // or @c missed a scenario tagged c (until 5.2.7)
            let right = parseAnd();
            left = left || right;
        }
        return left;
    }
    function parseAnd() {
        let left = parseNot();
        while (pos.i < tokens.length && tokens[pos.i].type === 'and') {
            pos.i++;
            let right = parseNot();
            left = left && right;
        }
        return left;
    }
    function parseNot() {
        if (pos.i < tokens.length && tokens[pos.i].type === 'not') {
            pos.i++;
            return !parsePrimary();
        }
        return parsePrimary();
    }
    function parsePrimary() {
        if (pos.i < tokens.length && tokens[pos.i].type === 'lparen') {
            pos.i++;
            let result = parseOr();
            if (pos.i < tokens.length && tokens[pos.i].type === 'rparen') pos.i++;
            return result;
        }
        if (pos.i < tokens.length && tokens[pos.i].type === 'tag') {
            let v = tokens[pos.i].value;
            pos.i++;
            return tags.has(v);
        }
        return false;
    }
    return parseOr();
}