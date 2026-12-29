// Two anchor forms name an element rather than filter state: `#scenario-<slug>`, which the report's own link buttons
// write, and `#sid-<stableId>`, which `kronikol query` and Failures.md print. The slug is the display name, so it moves
// on a rename and collides when two features name a scenario the same thing; the stable id does neither. Filter state
// is `k=v&k=v`, so an anchor rides in front of it as the first segment and survives every rewrite. The one test of
// "the first segment names a scenario", for every script (5.2.0: the tabs and the views each had their own).
function url_anchor_of(hash) {
    var first = String(hash || '').replace(/^#/, '').split('&')[0];
    return first.indexOf('scenario-') === 0 || first.indexOf('sid-') === 0 ? first : null;
}
// The address the page shows: a write waiting its turn (report-navigation-script.js) is already the page's address.
function current_url_hash() {
    return window.kronikol_nav ? window.kronikol_nav.hash() : window.location.hash.replace(/^#/, '');
}
function current_url_anchor() {
    return url_anchor_of(current_url_hash());
}
function element_for_stable_id(id) {
    // An outline row is rendered TWICE — once in the flat parameter table and once in the grouped
    // one — and only one of the two tables is displayed. Both copies carry the stable id, so pick
    // the displayed one; a collapsed <details> is not "hidden" here, since opening it is the whole
    // point of following the link.
    var all = document.querySelectorAll('[data-stable-id="' + id + '"]');
    for (var i = 0; i < all.length; i++) {
        var hidden = false;
        for (var p = all[i]; p; p = p.parentElement) {
            if (p.style && p.style.display === 'none') { hidden = true; break; }
        }
        if (!hidden) return all[i];
    }
    return all.length > 0 ? all[0] : null;
}
// The scenario, rule or feature the filters hide around an element, the outermost one, or null when they hide none.
function filtered_out(el) {
    var hidden = null;
    for (var p = el; p && p.id !== 'report-content'; p = p.parentElement) {
        if (p.style && p.style.display === 'none' && p.classList
            && (p.classList.contains('scenario') || p.classList.contains('rule') || p.classList.contains('feature'))) hidden = p;
    }
    return hidden;
}
function drop_filtered_out_note() {
    var note = document.querySelector('.filtered-out-note');
    if (note) note.remove();
}
// A link to a scenario the filters hide (5.2.0, plans/BACK_BUTTON_NAVIGATION_PLAN.md S7, Q5): a line where it would be
// says so, with a button that clears the filters and shows it. Until 5.2.0 the link did nothing anyone could see. A
// Summary row for a feature they hide gives the feature's line, whose button shows it through the row (until 5.2.7 the
// row opened nothing anyone could see).
function filtered_out_note(hidden, anchor, noun, show) {
    noun = noun || 'scenario';
    drop_filtered_out_note();
    var note = document.createElement('div');
    note.className = 'filtered-out-note';
    var text = document.createElement('span');
    text.textContent = 'This ' + noun + ' is hidden by the filters.';
    var clear = document.createElement('button');
    clear.type = 'button';
    clear.className = 'filtered-out-clear';
    clear.textContent = 'Clear the filters and show it';
    clear.title = 'Clear every filter and go to this ' + noun;
    clear.addEventListener('click', function() {
        clear_all_filters();
        if (show) show(); else reveal_url_anchor(anchor);
    });
    note.appendChild(text);
    note.appendChild(clear);
    hidden.parentNode.insertBefore(note, hidden);
    // a feature's card, which the Features sort places by CSS order: the line takes the order just before it (5.2.5)
    if (hidden.parentNode.id === 'report-content') {
        note._card = hidden;
        if (hidden.style.order !== '') note.style.order = String(parseInt(hidden.style.order, 10) - 1);
    }
    // the sections round the line open, as they do round a scenario a link shows: in a closed feature it showed nothing
    for (var p = note.parentElement; p; p = p.parentElement) if (p.tagName === 'DETAILS') p.setAttribute('open', '');
    jump_into_view(note, 'center');
    return note;
}
// What to bring into view for a row of a data-driven test: its card, or the row itself where it stands further down its table
// than the window reaches from the card's title.
function row_or_card(row, card) {
    return row.getBoundingClientRect().bottom - card.getBoundingClientRect().top > room_under_the_bar() ? row : card;
}
function room_under_the_bar() {
    return window.innerHeight - (parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--kron-nav-h')) || 0);
}
// Opens and centres the scenario (or example row) an anchor names, and returns it: the one way to a scenario, for every
// link, the address and Next Failure's Back (5.2.0: a failure cluster's link had a way of its own, S16). With keepScroll
// it only opens what holds it, for a page about to be put back where the reader was (a reload, a return by Back).
function reveal_url_anchor(anchor, keepScroll) {
    drop_filtered_out_note();
    var el = anchor.indexOf('sid-') === 0
        ? element_for_stable_id(anchor.substring(4))
        : (document.getElementById(anchor) || document.querySelector('tr[data-scenario-id="' + anchor + '"]'));
    if (!el) return null;
    // Only the grouped copy of an outline row carries an `id`, so a slug anchor always lands there
    // even when the flat table is the one on display. Re-resolve through the stable id both rows
    // share so the row that gets selected is the row somebody can see.
    if (el.tagName === 'TR' && el.getAttribute('data-stable-id')) {
        el = element_for_stable_id(el.getAttribute('data-stable-id')) || el;
    }
    var hidden = filtered_out(el);
    if (hidden) return keepScroll ? null : filtered_out_note(hidden, anchor);
    // Open EVERY enclosing <details>, not only the feature: an example row lives inside a
    // parameterized group that starts collapsed, so opening the feature alone scrolls to nothing.
    var p = el;
    while (p) { if (p.tagName === 'DETAILS') p.setAttribute('open', ''); p = p.parentElement; }
    var target = el;
    if (el.tagName === 'TR') {
        el.click();
        target = row_or_card(el, el.closest('details.scenario-parameterized') || el);
    }
    if (!keepScroll) jump_into_view(target);
    return target;
}
// Lays out the cards that hold an element before anything is aimed at it, and answers with what gives them back to the
// browser. A card the browser skips (content-visibility: auto) counts as its placeholder: a jump centred the placeholder,
// a scenario taller than the window among them, and a place deep inside a card stood on the screen while the card itself
// was above the window, where the browser went on skipping it and its diagram was never drawn.
function lay_out(el) {
    var shown = [];
    for (var c = el; c && c !== document.body; c = c.parentElement) {
        if (c.localName !== 'details' || getComputedStyle(c).contentVisibility !== 'auto') continue;
        c.style.contentVisibility = 'visible';
        laid_out(c);
        shown.push(c);
    }
    // Given back two frames on. Not in the press that lets a landing go: for the rest of that event the browser skips the
    // card, and whatever asked what is under the pointer (the zoom's first notch) was told the card. And not before the
    // browser has noted the height it has by then (contain-intrinsic-size: auto), or it would count at an earlier one.
    return function () {
        requestAnimationFrame(function () {
            requestAnimationFrame(function () { shown.forEach(function (c) { c.style.contentVisibility = ''; }); });
        });
    };
}
// The browser counts a scenario it skips at the height it noted when it last laid it out, open or closed as it was then. So
// when the page closes or opens them all at once, each it has laid out before would count at the height of the other.
var _toldOfLayout = 'oncontentvisibilityautostatechange' in window, _closedAtOnce = null, _openedAtOnce = null;
// The height each has open, for when all are opened again: noted while it is laid out, as one that the filters hide, or that
// is in a closed feature, has none to ask for by the time they are closed.
var _openHeights = _toldOfLayout && new ResizeObserver(function (seen) {
    seen.forEach(function (s) { if (s.target.open && s.contentRect.height) s.target._openHeight = s.contentRect.height; });
});
document.addEventListener('contentvisibilityautostatechange', function (e) {
    var card = e.target;
    if (!e.skipped) { laid_out(card); return; }
    if (_openHeights) _openHeights.unobserve(card);
    // (one near the window for a frame alone is skipped before the observer hears of it, and counts at its own height still)
    if (card._laidOut && card.open && !card._openHeight) card._openHeight = parseFloat(getComputedStyle(card).height);
}, true);
function laid_out(card) {
    card._laidOut = true;
    card.classList.remove('kron-opened-at-once');
    if (_openHeights) _openHeights.observe(card);
}
// (asked of what is in the card)
function in_sight(card) { return card.firstElementChild.checkVisibility({ contentVisibilityAuto: true }); }
// Opened all at once: one off the screen counts at the height it last had open, or, where the page has not seen it so, at
// what one never laid out does, until the browser lays it out and goes by its own again (stylesheets.css).
function opened_at_once(cards) {
    if (!_toldOfLayout) return;
    // (one the page has only just closed is still laid out, wherever it is. All are asked before the first is changed.)
    cards = cards.filter(function (c) { return c._laidOut && (c.classList.contains('kron-closed-at-once') || !in_sight(c)); });
    cards.forEach(function (c) {
        if (c._openHeight) c.style.setProperty('--kron-open-height', c._openHeight + 'px');
        c.classList.add('kron-opened-at-once');
    });
    // The browser says nothing of one that is in sight all the while, or that it skips and lays out again at once, so each is
    // watched as well. By a new observer each time: the last one may still have to say which were in sight before this.
    if (_openedAtOnce) _openedAtOnce.disconnect();
    var watch = _openedAtOnce = new IntersectionObserver(function (seen) {
        seen.forEach(function (s) {
            if (!s.isIntersecting) return;
            if (in_sight(s.target)) { laid_out(s.target); return; }
            // On the screen a frame before it is laid out: without its height it would count at the one it has closed, and the
            // page be too short for where the End key took it. Observed anew, it is heard of again in the next frame.
            watch.unobserve(s.target);
            watch.observe(s.target);
        });
    });
    document.querySelectorAll('.kron-opened-at-once').forEach(function (c) { watch.observe(c); });
}
// Closed all at once: laid out for real until the browser has noted the height each has closed (stylesheets.css says why).
// That is in the next frame, or for one in a closed feature, or hidden by the filters or behind another tab, once it shows,
// and then the observer hears of it. Only those it has laid out before, as it has noted a height of no other: on 2,000 open
// scenarios Collapse all took a third of a second with all of them.
function closed_at_once(cards) {
    if (typeof ResizeObserver !== 'function') return;
    if (_toldOfLayout) cards = cards.filter(function (c) { return c._laidOut; });
    _closedAtOnce = _closedAtOnce || new ResizeObserver(function (seen) {
        // (one the filters hide has no height, and is heard of again when it has)
        var laidOut = seen.filter(function (s) { return s.contentRect.height > 0; });
        laidOut.forEach(function (l) { _closedAtOnce.unobserve(l.target); });
        requestAnimationFrame(function () { laidOut.forEach(function (l) { l.target.classList.remove('kron-closed-at-once'); }); });
    });
    cards.forEach(function (c) { c.classList.add('kron-closed-at-once'); _closedAtOnce.observe(c); });
}
// Scrolls the page to a height, at once. WebKit goes to a whole pixel and cuts off what is over, so a height worked out a
// hair under one was the pixel before it. The other browsers go to the nearest their screen has, and lose the hair added.
function scroll_page_to(y) { window.scrollTo({ top: Math.max(0, y) + 0.01, left: window.scrollX || 0, behavior: 'instant' }); }
// Without a block: centred, or from its top when it is taller than the window below the bar (5.2.0: a failure cluster's
// link went to the top, the rest centred, and a tall open scenario centred had its title above the window)
function jump_into_view(target, block) {
    // At once, not smoothly. A feature or scenario has content-visibility: auto, so one the browser has
    // never drawn counts as its placeholder height (500 px for a closed feature about 60 px tall). A
    // smooth scroll is aimed once, across those placeholders, and they shrink to their true size as it
    // passes them: it ended past the target, at the bottom of the page. A jump draws only what it lands
    // among, and what it lands among goes on changing: the scenarios shrink to their size in the frames after it, and
    // with scenarios open the diagrams near it are drawn over the seconds after it, a thousand pixels each. So the
    // target is held where the jump put it (hold_landing) until the reader moves. Until then it was aimed again for ten
    // frames, and a diagram drawn above it later pushed it off the screen.
    // the bar's height for the scroll margins, which a tab just shown measures only in its next frame
    if (typeof window.kronikol_measure_bar === 'function') window.kronikol_measure_bar();
    let_go_of_landing();
    var give_back = lay_out(target);
    var room = room_under_the_bar();
    target.scrollIntoView({ behavior: 'instant', block: block || (target.getBoundingClientRect().height > room ? 'start' : 'center') });
    var top = target.getBoundingClientRect().top, height = window.innerHeight;
    hold_landing(target, function () { return in_this_window(top, height); }, give_back);
}
// Where something that stood this far down a window of that height stands in the window there is now: as far down it as it
// was, where that is lower (a phone turned on its side), and still below the report's bar.
function in_this_window(top, height) {
    var foot = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--kron-nav-h')) || 0;
    var share = (window.innerHeight - foot) / (height - foot);
    return share < 1 && top > foot ? foot + (top - foot) * share : top;
}
// A place the page brought the reader to (a jump, a Back, a reload) is held where it was put: an element, and how far its
// top stands below the window's (a number, or a function when it depends on the page). Whatever is laid out or drawn
// around it, the window is scrolled by what the element moved, in the frame that moved it and before that frame is
// painted, so the reader sees it stand still. The browser's own scroll anchoring is held off meanwhile: it anchors on
// what is at the top of the window, often inside the diagram that grows, so of two diagrams drawn at once it makes up for
// one, and its scroll was taken for the reader's. Let go at the reader's first wheel, touch, key or press, at any other
// landing, and at a scroll the page did not make (find in page, a screen reader), which is the reader going elsewhere. Not
// such a scroll in the first ten frames at an address that names an element of the page (#scenario-...): the browser
// scrolls to it by itself, after the page has put the reader where they were. over runs when it is let go.
var _landing = null;
function address_names_an_element() {
    var name = location.hash.substring(1);
    try { return !!name && !!(document.getElementById(name) || document.getElementById(decodeURIComponent(name))); } catch (e) { return false; }
}
function let_go_of_landing() {
    var held = _landing;
    _landing = null;
    if (held) held.stop();
}
function hold_landing(el, top, over) {
    let_go_of_landing();
    var root = document.documentElement, held = { stop: stop, el: el, off: off }, early = address_names_an_element() ? 10 : 0;
    var y, height;   // where the page stood when last seen, and how high it was
    function see() { y = window.scrollY; height = root.scrollHeight; }
    // (a click with no press before it is a screen reader's)
    var ends = ['wheel', 'touchmove', 'keydown', 'pointerdown', 'mousedown', 'click'];
    // how far it stands from there now: something round it has just grown, and the page is still to make up for it
    function off() { return el.getBoundingClientRect().top - (typeof top === 'function' ? top() : top); }
    function keep() {
        if (_landing !== held) return;
        if (!el.isConnected || !el.getClientRects().length) { let_go_of_landing(); return; }
        if (Math.abs(off()) > 1) scroll_page_to(window.scrollY + off());
        see();
    }
    // The page grew too short for where it stood, and the browser took it up to its end: no one scrolled. Known by its end
    // and its height: as a page is loaded, what made it shorter and a diagram that makes it longer again can come in one frame,
    // before the browser says that it scrolled.
    function cut_short() {
        var room = window.innerHeight + 2;
        return window.scrollY < y && root.scrollHeight !== height && (y >= height - room || window.scrollY >= root.scrollHeight - room);
    }
    function scrolled() {
        if (Math.abs(window.scrollY - y) <= 2) return;
        if (early > 0 || cut_short()) keep();
        else let_go_of_landing();
    }
    var watch = typeof ResizeObserver === 'function' ? new ResizeObserver(keep) : null;
    function stop() {
        if (watch) watch.disconnect();
        ends.forEach(function (k) { window.removeEventListener(k, let_go_of_landing, true); });
        window.removeEventListener('scroll', scrolled);
        if (!--window._anchoringHeld) root.style.overflowAnchor = '';
        if (over) over();
    }
    _landing = held;
    see();
    window._anchoringHeld = (window._anchoringHeld || 0) + 1;   // (with a zoom: holdScrollAnchoring, context-menu-script.js)
    root.style.overflowAnchor = 'none';
    ends.forEach(function (k) { window.addEventListener(k, let_go_of_landing, { capture: true, passive: true }); });
    window.addEventListener('scroll', scrolled, { passive: true });
    if (watch) watch.observe(document.body);
    if (early) requestAnimationFrame(function tick() { if (_landing === held && --early > 0) requestAnimationFrame(tick); });
}
// The page's link carries every filter (5.0.0, plans/OPTION_C_PLAN.md S5, Q5: hash v2). Each 4.x parameter keeps its
// meaning, so a link copied from a 4.x report opens the same view (but for one with deps= and no depmode=: it meant
// AND, and now means OR, the filter's default): deps= is the chosen dependencies and depmode= their
// mode, hp=1 is Happy paths Only, and cats= and catmode=, a 4.x report's categories, are read as tags now that a
// category is a tag (plans/TAGS_PLAN.md §4.10). What 4.x could not say rides parameters of its own: depx= for the
// dependencies left out, tags= and tagx= for the tags chosen and left out, tagmode=, and hpx=1 for Happy paths Hide. The
// tags' names are percent-encoded one by one and joined with commas, so a comma inside a name stays in it. A chip for
// the scenarios with none is written by its reserved value (__none__, __untagged__), and a 4.x link's
// __uncategorized__ is read as __untagged__. suites= is the test projects chosen in a merged report of several, written as
// the tags are (#152).
//
// The search's own query rides with them as search= (5.12.0), though it filters nothing: q= is the filter field's, as it
// was until 5.11.0, and a 5.11.0 link's q= on the Search tab, which was its search, is read as search= (the navigation
// script's read).
function url_hash_filters() {
    var parts = [];
    var searched = typeof search_query === 'function' ? search_query() : '';
    if (searched) parts.push('search=' + encodeURIComponent(searched));
    var search = document.getElementById('searchbar');
    if (search && search.value) parts.push('q=' + encodeURIComponent(search.value));
    var statuses = [];
    filter_box_root().querySelectorAll('.status-toggle.status-active').forEach(function(b) { statuses.push(b.getAttribute('data-status')); });
    if (statuses.length > 0) parts.push('status=' + statuses.join(','));
    function list(key, values) { if (values.length > 0) parts.push(key + '=' + encodeURIComponent(values.join(','))); }
    function names(key, values) { if (values.length > 0) parts.push(key + '=' + values.map(encodeURIComponent).join(',')); }
    names('suites', chip_values('suite', 'in'));
    list('deps', chip_values('dependency', 'in'));
    list('depx', chip_values('dependency', 'out'));
    if (_depMode !== _depModeDefault) parts.push('depmode=' + _depMode);
    // the reader's own ways switch, off its default; a row three-way for a chip it leaves out says so by depx= alone
    if (_chipWays.dependency !== _depWaysDefault) parts.push('depstates=' + _chipWays.dependency);
    var happy = find_chip('tag', HAPPY_PATH_TAG), happyState = happy ? chip_state(happy) : 'off';
    if (happyState === 'in') parts.push('hp=1');
    if (happyState === 'out') parts.push('hpx=1');
    function notHappy(v) { return v !== HAPPY_PATH_TAG; }
    names('tags', chip_values('tag', 'in').filter(notHappy));
    names('tagx', chip_values('tag', 'out').filter(notHappy));
    if (_tagMode !== _tagModeDefault) parts.push('tagmode=' + _tagMode);
    if (_chipWays.tag !== _tagWaysDefault) parts.push('tagstates=' + _chipWays.tag);
    var dur = document.getElementById('duration-threshold');
    if (dur && dur.value) parts.push('dur=' + dur.value);
    var activeP = filter_box_root().querySelector('.percentile-btn.percentile-active');
    if (activeP) parts.push('pctl=' + encodeURIComponent(activeP.textContent));
    return parts;
}
// Every filter writes the address through here. The tab, the view and the anchor are the navigation script's (5.2.0): it
// keeps them in front, and decides whether the change is an entry of its own (plans/BACK_BUTTON_NAVIGATION_PLAN.md 4.8).
// Somebody who followed a link to one scenario and then narrowed the list still wants that link to be what they can
// copy back out, so the anchor stays.
function update_url_hash() {
    if (window.kronikol_nav) window.kronikol_nav.wrote(url_hash_filters().join('&'));
}
// Puts an address's filters on the page exactly: every filter is reset first, without writing the address and without
// closing a scenario, then the address's are applied, and the scenarios are shown or hidden once (5.2.0). Until 5.2.0
// this only ever turned on what an address named, so an address reached by Back, or typed into an open report, kept
// whatever the page had on besides (plans/BACK_BUTTON_NAVIGATION_PLAN.md S3).
function apply_url_hash(hash) {
    hash = String(hash || '').replace(/^#/, '');
    var anchor = url_anchor_of(hash);
    // Each parameter is read on its own, so one that does not decode, or a filter that fails on it, loses only itself and
    // the rest still apply (plans/TAGS_PLAN.md §4.10). raw keeps each value as written: the tags' names decode one by one.
    var params = {}, raw = {};
    hash.split('&').forEach(function(p) {
        var kv = p.split('=');
        if (kv.length !== 2) return;
        raw[kv[0]] = kv[1];
        try { params[kv[0]] = decodeURIComponent(kv[1]); } catch (e) { }
    });
    function step(apply) { try { apply(); } catch (e) { } }
    function split(value) { return value === undefined ? undefined : value.split(','); }
    // the tags' names, each decoded on its own; one that does not decode is left out
    function tagNames(value) {
        if (value === undefined) return undefined;
        return value.split(',').map(function(v) { try { return decodeURIComponent(v); } catch (e) { return null; } })
            .filter(function(v) { return v !== null && v !== ''; });
    }
    var searchbar = document.getElementById('searchbar');
    if ((searchbar ? searchbar.value : '') !== (params.q || '') && typeof forget_sections_revealed === 'function') forget_sections_revealed();
    hold_visibility();
    try {
        step(reset_filters);
        // reset_filters clears the flags only: the release below shows what they leave, whether or not the address names a
        // filter (an address with none, reached by Back, runs no filter function to do it)
        step(function() { applyVisibility(fc()); });
        var searchKey = params.search || '';
        step(function() {
            if (params.q) {
                var sb = document.getElementById('searchbar');
                if (sb) { sb.value = params.q; run_search_scenarios(); }
            }
        });
        // the search's own query, put back or taken away: it is no filter, so reset_filters leaves it
        step(function() {
            if (typeof run_search_query === 'function' && searchKey !== search_query()) run_search_query(searchKey);
        });
        step(function() {
            if (params.status) {
                params.status.split(',').forEach(function(s) {
                    filter_box_root().querySelectorAll('.status-toggle').forEach(function(btn) {
                        if (btn.getAttribute('data-status') === s) set_status_button(btn, true);
                    });
                });
                filter_statuses();
            }
        });
        // Both values are accepted symmetrically: a deep link from an AND-default report must
        // force AND on an OR-default report and vice versa (configured defaults mean either
        // value can differ from this report's own start mode). A 4.x link's catmode= sets the tags' mode when it has no tagmode=.
        if (params.depmode === 'OR' || params.depmode === 'AND') {
            _depMode = params.depmode;
            set_mode_button(filter_box_root().querySelector('.dep-mode-toggle'), _depMode);
        }
        var tagMode = params.tagmode !== undefined ? params.tagmode : params.catmode;
        if (tagMode === 'AND' || tagMode === 'OR') {
            _tagMode = tagMode;
            set_mode_button(filter_box_root().querySelector('.tag-mode-toggle'), _tagMode);
        }
        // a 4.x report drew the participant of a diagram with no call as a dependency: a link that chose it means none, and a
        // 4.x link's Uncategorized chip is the Untagged one
        var chips = function(family, values, state) {
            if (values === undefined) return false;
            values.forEach(function(v) {
                var b = find_chip(family, v);
                if (!b && family === 'dependency' && v === '(no interactions)') b = find_chip(family, '__none__');
                if (!b && family === 'tag' && v === '__uncategorized__') b = find_chip(family, '__untagged__');
                if (!b && family === 'suite') b = absent_suite_chip(v);
                if (b) set_chip_state(b, state);
            });
            return true;
        };
        // the reader's own ways switches (5.10.0), before the chips: a chip left out makes its row three-way either way
        step(function() {
            if (params.tagstates === '2' || params.tagstates === '3') _chipWays.tag = params.tagstates;
            if (params.depstates === '2' || params.depstates === '3') _chipWays.dependency = params.depstates;
            sync_ways();
        });
        step(function() {
            if (chips('suite', tagNames(raw.suites), 'in')) filter_suites();
        });
        step(function() {
            var deps = chips('dependency', split(params.deps), 'in') | chips('dependency', split(params.depx), 'out');
            if (deps || params.depmode) filter_dependencies();
        });
        step(function() {
            var tags = chips('tag', tagNames(raw.tags), 'in') | chips('tag', tagNames(raw.tagx), 'out') | chips('tag', split(params.cats), 'in');
            var happy = find_chip('tag', HAPPY_PATH_TAG);
            if (happy && (params.hp === '1' || params.hpx === '1')) { set_chip_state(happy, params.hp === '1' ? 'in' : 'out'); tags = true; }
            if (tags || tagMode) filter_tags();
        });
        if (params.pctl) {
            filter_box_root().querySelectorAll('.percentile-btn').forEach(function(b) {
                if (b.textContent === params.pctl) {
                    set_percentile_button(b, true);
                    if (b.getAttribute('data-custom') === '1') {
                        var cw = document.getElementById('custom-duration-wrap');
                        if (cw) cw.style.display = 'inline-flex';
                    }
                }
            });
        }
        if (params.dur) {
            var dur = document.getElementById('duration-threshold');
            if (dur) { dur.value = params.dur; filter_duration(); }
        }
    } finally {
        release_visibility();
        // the controls are the address's now, whether or not a scenario shows or hides for it: what counts them reads them again
        document.dispatchEvent(new CustomEvent('kron-filters-applied'));
    }
    // Last, because a filter pass can collapse what the anchor has to open, and the scroll has to
    // land on the layout the filters produced rather than the one they replaced.
    if (anchor) reveal_url_anchor(anchor);
}
