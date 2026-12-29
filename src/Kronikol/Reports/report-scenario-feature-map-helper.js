var _filterCache;
function fc() {
    if (_filterCache) return _filterCache;
    var scenarios = document.getElementsByClassName('scenario');
    var features = document.getElementsByClassName('feature');
    var items = [];
    var fMap = new Map();
    var runs = 0, testFeatures = 0;
    // the test projects a merged report of several holds, as their features name them ('' for those that named none), and none in any
    // other report (#152): read here once, as a page of one has no such feature to find and a look for one walks all of it
    var suites = [];
    for (var fi = 0; fi < features.length; fi++) {
        var whose = features[fi].getAttribute('data-suite');
        if (whose !== null && suites.indexOf(whose) < 0) suites.push(whose);
        var sc = features[fi].getElementsByClassName('scenario');
        var featureRuns = 0;
        for (var si = 0; si < sc.length; si++) {
            var s = sc[si];
            var raw = s.getAttribute('data-dependencies') || '';
            var d = raw ? new Set(raw.split(',')) : new Set();
            // A parameterized scenario holds one run per example (5.0.0): what the filters leave showing is counted in
            // runs, as the run band counts scenarios. A scenario that is not a test (data-not-a-test: an ingest's fold, a
            // stack's start-up) is no run, and a feature of nothing else is no feature of the run's, as the band counts.
            var n = s.hasAttribute('data-not-a-test') ? 0 : parseInt(s.getAttribute('data-runs') || '1', 10) || 1;
            runs += n;
            featureRuns += n;
// kron:verdicts
            // The cross-run history verdicts, when the run had a ledger: what `$flaky` and `$broke` read.
            var hv = s.getAttribute('data-history-verdicts') || '';
            var item = { el: s, deps: d, status: s.getAttribute('data-status') || '', verdicts: hv ? new Set(hv.split(',')) : null, isHappy: s.classList.contains('happy-path'), f: features[fi], searchText: s.getAttribute('data-search') || '', runs: n, tag: false, dep: false, st: false, sr: false, dur: false, q: false, xq: false, xs: false };
// kron:else
//|            var item = { el: s, deps: d, status: s.getAttribute('data-status') || '', isHappy: s.classList.contains('happy-path'), f: features[fi], searchText: s.getAttribute('data-search') || '', runs: n, tag: false, dep: false, st: false, sr: false, dur: false, q: false, xq: false, xs: false };
// kron:/verdicts
            items.push(item);
            fMap.set(s, features[fi]);
        }
        if (featureRuns > 0) testFeatures++;
    }
    _filterCache = { items: items, features: features, scenarios: scenarios, fMap: fMap, runs: runs, testFeatures: testFeatures, suites: suites, shown: null };
    return _filterCache;
}
// A scenario's tags as its data-tags attribute carries them (5.0.0, plans/TAGS_PLAN.md §4.9): its feature's and its
// own, each in its chip's spelling, percent-encoded one by one and joined with commas, so that a comma, a quote or a
// space inside a name survives. A name that does not decode is kept as written.
function tag_names(el) {
    var raw = el.getAttribute('data-tags');
    if (!raw) return [];
    return raw.split(',').filter(Boolean).map(function (t) { try { return decodeURIComponent(t); } catch (e) { return t; } });
}
// The names @tag compares a scenario's against: the same tags, in lower case, and one with double quotes in it without them as
// well, as a query writes a name between two and has no way to write one in it.
function search_tags(el) {
    var tags = new Set();
    tag_names(el).forEach(function (t) { t = t.trim().toLowerCase(); tags.add(t); tags.add(t.replace(/"/g, '')); });
    return tags;
}
// Every filter has a flag of its own on each scenario: the suite, the tags (with Happy paths), dependencies, status, the filter
// field, duration and the field's qualifiers. The search's own flags (xq, xs: report-search-function.js's
// run_search_query) are no filter's and never hide a scenario. A scenario shows while no flag hides it, a rule or a feature while one of its
// scenarios shows. While an address's filters are put on together (apply_url_hash), the scenarios are shown or hidden
// once, at the end: each filter's own pass would tell the timeline and the components of every step on the way.
var _visibilityHold = 0, _visibilityHeld = null;
function hold_visibility() { _visibilityHold++; }
function release_visibility() {
    if (_visibilityHold > 0) _visibilityHold--;
    if (_visibilityHold > 0 || !_visibilityHeld) return;
    var c = _visibilityHeld;
    _visibilityHeld = null;
    applyVisibility(c);
}
function applyVisibility(c) {
    if (_visibilityHold > 0) { _visibilityHeld = c; return; }
    show_items(c, function (d) { return d.su || d.tag || d.dep || d.st || d.sr || d.dur || d.q; });
    filter_readout(c);
}
// Each scenario shown or hidden as hidden(item) says, then each rule and feature by whether a scenario of it shows: the
// filters' flags as above, or for the Search tab's exports the search's own (report-export-function.js's export_search)
function show_items(c, hidden) {
    for (var i = 0; i < c.items.length; i++) {
        var d = c.items[i];
        d.el.style.display = hidden(d) ? 'none' : '';
    }
    var rules = document.getElementsByClassName('rule');
    for (var i = 0; i < rules.length; i++) {
        var rs = rules[i].getElementsByClassName('scenario');
        var hasVisibleInRule = false;
        for (var j = 0; j < rs.length; j++) {
            if (rs[j].style.display !== 'none') { hasVisibleInRule = true; break; }
        }
        rules[i].style.display = hasVisibleInRule ? '' : 'none';
    }
    for (var i = 0; i < c.features.length; i++) {
        var f = c.features[i];
        var sc = f.getElementsByClassName('scenario');
        var hasVisible = false;
        for (var j = 0; j < sc.length; j++) {
            if (sc[j].style.display !== 'none') { hasVisible = true; break; }
        }
        f.style.display = hasVisible ? '' : 'none';
    }
}
// What the filters leave showing (5.0.0, plans/OPTION_C_PLAN.md S5, D14): the readout beside Clear All, and a
// `kron-filter-change` event on the document, { shown, total } in runs, whenever the scenarios shown change.
function filter_readout(c) {
    // Tests, and the features with a test shown, as the band counts them; whether any scenario shows at all, a scenario
    // that is not a test included, is what the empty state reads (data-none-shown).
    var shown = 0, signature = '', any = false, hidden = false, withTest = new Set();
    for (var i = 0; i < c.items.length; i++) {
        var on = c.items[i].el.style.display !== 'none';
        if (on) {
            shown += c.items[i].runs;
            any = true;
            if (c.items[i].runs > 0) withTest.add(c.items[i].f);
        } else hidden = true;
        signature += on ? '1' : '0';
    }
    var features = withTest.size;
    var readout = document.querySelector('.filter-readout');
    if (readout) {
        // Filtered while the filters hide any scenario, one that is not a test included: counting tests alone, a filter
        // that hid only the start-up read "All", without Clear All, and a page of no test never read filtered.
        var filtered = hidden;
        if (any) readout.removeAttribute('data-none-shown'); else readout.setAttribute('data-none-shown', '1');
        var scenarios = c.runs === 1 ? ' scenario, ' : ' scenarios, ', ofFeatures = c.testFeatures === 1 ? ' feature' : ' features';
        readout.classList.toggle('is-filtered', filtered);
        readout.textContent = '';
        if (filtered) {
            var b = document.createElement('b');
            b.textContent = 'Filtered';
            readout.appendChild(b);
            readout.appendChild(document.createTextNode(' ' + shown + ' of ' + c.runs + scenarios + features + ' of ' + c.testFeatures + ofFeatures));
        } else {
            readout.appendChild(document.createTextNode('All ' + c.runs + scenarios + c.testFeatures + ofFeatures));
        }
    }
    if (c.shown === null) c.shown = new Array(c.items.length + 1).join('1');
    if (signature !== c.shown) {
        c.shown = signature;
        document.dispatchEvent(new CustomEvent('kron-filter-change', { detail: { shown: shown, total: c.runs } }));
    }
}
