// Changes to a page's scripts, by name. Each [from, to] must match exactly once.
const note0 = `        var y = scrollTop();
        if (noted && noted.id === current.id && noted.y === y && Date.now() - noted.t < 1000) return;
        var m = memory[current.id] || (memory[current.id] = {});
        m.scroll = capture();
        noted = { id: current.id, y: y, t: Date.now() };`;
module.exports = {
  // the note is kept only while the element it names still stands where it says
  verify: [[note0, `        var m = memory[current.id] || (memory[current.id] = {});
        if (noted === current.id && stands(m.scroll)) return;
        m.scroll = capture();
        noted = current.id;`],
  [`    function note() {
        if (!current) return;`, `    function stands(saved) {
        var el = saved && saved.y === Math.round(scrollTop()) && saved.at ? find(saved.at) : null;
        return !!el && shows(el) && Math.abs(el.getBoundingClientRect().top - line() - saved.dy) <= 1;
    }
    function note() {
        if (!current) return;`]],
  // Fix A as the plan has it: the note is checked against the page, and leaving by the browser's own Back or Forward, or
  // as the page goes away, takes it again while the page still stands where the reader left it
  saved: [[note0, `        var m = memory[current.id] || (memory[current.id] = {});
        if (!afresh && noted === current.id && stands(m.scroll)) return;
        m.scroll = capture();
        noted = current.id;`],
  [`    function note() {
        if (!current) return;`, `    function stands(saved) {
        var el = saved && saved.at && saved.y === Math.round(scrollTop()) ? find(saved.at) : null;
        return !!el && shows(el) && Math.abs(el.getBoundingClientRect().top - line() - saved.dy) <= 1;
    }
    function note(afresh) {
        if (!current) return;`],
  [`    window.addEventListener('pointerdown', note, { capture: true, passive: true });`, `    window.addEventListener('pointerdown', function () { note(); }, { capture: true, passive: true });`],
  [`    function leave(opener) {
        if (!current) return;
        if (scrollTimer) { clearTimeout(scrollTimer); scrollTimer = 0; note(); }`, `    function leave(opener, asLeft) {
        if (!current) return;
        if (scrollTimer || asLeft) { clearTimeout(scrollTimer); scrollTimer = 0; note(true); }`],
  [`        var from = shownPlace();
        leave();
        dropPending();
        live = false;
        handled = location.href;
        var entry = own(e.state);`, `        var from = shownPlace(), entry = own(e.state);
        leave(null, !!entry);
        dropPending();
        live = false;
        handled = location.href;`],
  [`    function keep() {
        if (!current) return;
        leave();`, `    function keep() {
        if (!current) return;
        leave(null, true);`]],
  // the skip gone: every press and key reads the page
  always: [[`        if (noted && noted.id === current.id && noted.y === y && Date.now() - noted.t < 1000) return;\n`, '']],
};

// ---- the landing side ----
const jump0 = `    var frames = 10, aimed, mine = ++_jump_aims;
    // the bar's height for the scroll margins, which a tab just shown measures only in its next frame
    if (typeof window.kronikol_measure_bar === 'function') window.kronikol_measure_bar();
    function aim() {
        target.scrollIntoView({ behavior: 'instant', block: block });
        aimed = target.getBoundingClientRect().top;
    }
    aim();
    requestAnimationFrame(function settle() {
        if (mine !== _jump_aims) return;
        if (Math.abs(target.getBoundingClientRect().top - aimed) > 1) aim();
        if (--frames > 0) requestAnimationFrame(settle);
    });
}`;
const jump1 = `    ++_jump_aims;
    if (typeof window.kronikol_measure_bar === 'function') window.kronikol_measure_bar();
    let_go_of_landing();
    target.scrollIntoView({ behavior: 'instant', block: block });
    hold_landing(target, target.getBoundingClientRect().top);
}
// The place a jump or a Back brought the reader to is held where it was put while the page around it is still laid out and
// drawn: an element, and how far its top stands from the window's. Every change of the content's height is looked at in
// the frame that makes it, before the paint, and the window scrolled by what the element moved.
var _landing = null;
function let_go_of_landing() { if (_landing) { var l = _landing; _landing = null; l.stop(); } }
function hold_landing(el, want, over) {
    let_go_of_landing();
    var y = window.scrollY, held = { stop: stop }, ends = ['wheel', 'touchmove', 'keydown', 'pointerdown', 'mousedown'];
    function off() { return el.getBoundingClientRect().top - (typeof want === 'function' ? want() : want); }
    function keep() {
        if (_landing !== held) return;
        if (!el.isConnected || !el.getClientRects().length) { let_go_of_landing(); return; }
        var d = off();
        if (Math.abs(d) > 1) window.scrollTo({ top: Math.max(0, window.scrollY + d), left: window.scrollX, behavior: 'instant' });
        y = window.scrollY;
    }
    // the browser's own anchoring is held off meanwhile, or the two would add up; so a scroll the page did not make is the
    // reader's (find in page, the scrollbar), unless the page grew too short for where it stood and the browser clamped it
    function scrolled() {
        if (Math.abs(window.scrollY - y) <= 2) return;
        if (window.scrollY < y && window.scrollY >= document.documentElement.scrollHeight - window.innerHeight - 2) { keep(); return; }
        let_go_of_landing();
    }
    var watch = typeof ResizeObserver === 'function' ? new ResizeObserver(keep) : null;
    function stop() {
        if (watch) watch.disconnect();
        ends.forEach(function (k) { window.removeEventListener(k, let_go_of_landing, true); });
        window.removeEventListener('scroll', scrolled);
        document.documentElement.style.overflowAnchor = '';
        if (over) over();
    }
    _landing = held;
    document.documentElement.style.overflowAnchor = 'none';
    if (watch) watch.observe(document.body);
    ends.forEach(function (k) { window.addEventListener(k, let_go_of_landing, { capture: true, passive: true }); });
    window.addEventListener('scroll', scrolled, { passive: true });
}`;
const restore0 = `        var aimed = 0;
        function aim() {
            var off = el.getBoundingClientRect().top - (line() + (saved.dy || 0));
            if (Math.abs(off) >= 1) scrollToY(scrollTop() + off);
            aimed = el.getBoundingClientRect().top;
        }
        aim();
        settle(function () {
            if (!el.isConnected) return false;
            if (Math.abs(el.getBoundingClientRect().top - aimed) > 1) aim();
        }, done);
        return true;`;
const restore1 = `        // the card that holds the place is laid out before anything is aimed at: skipped, it counts as its placeholder, and a
        // box deep inside it stands on screen while the card is above the window, where the browser goes on skipping it
        var shown = [];
        for (var c = el; c && c !== doc.body; c = c.parentElement)
            if (c.classList && (c.classList.contains('scenario') || c.classList.contains('feature')) && getComputedStyle(c).contentVisibility === 'auto') { c.style.contentVisibility = 'visible'; shown.push(c); }
        reserve(saved.tall);
        var then = 0;
        (saved.tall || []).forEach(function (t) { if (el.id === t[0]) then = t[1]; });
        function want() {
            var dy = saved.dy || 0, now = then && dy < 0 ? el.getBoundingClientRect().height : 0;
            return line() + (now && Math.abs(now - then) > 2 ? dy * now / then : dy);
        }
        var off = el.getBoundingClientRect().top - want();
        if (Math.abs(off) >= 1) scrollToY(scrollTop() + off);
        settle(null, done);
        hold_landing(el, want, function () { shown.forEach(function (c) { c.style.contentVisibility = ''; }); });
        return true;`;
module.exports.landing = [
  [jump0, jump1],
  [restore0, restore1],
  [`    function arrive(o) {
        stopSettling();`, `    function arrive(o) {
        stopSettling();
        let_go_of_landing();`],
  // a part of a diagram is no address: it is made as the diagram is drawn, and a page loaded again has none
  [`        if (el.closest && el.closest('[data-diagram-type] svg')) return null;`, `        if (el.closest && el.closest('[data-diagram-type] svg')) return null;
        if (el.classList && el.classList.contains('puml-fragment')) return null;`],
  // the diagrams the place stands in or below, in its own scenario, with the height each was drawn at
  [`        return { at: null, dy: 0, y: y };
    }`, `        return { at: null, dy: 0, y: y };
    }
    function tallNear(el, top) {
        var card = el && el.closest('details.scenario'), out = [];
        if (card) card.querySelectorAll('.plantuml-browser[id]').forEach(function (b) {
            if (!b.querySelector('svg')) return;
            var r = b.getBoundingClientRect();
            if (r.height && r.top < top) out.push([b.id, Math.round(r.height)]);
        });
        return out.length ? out : undefined;
    }
    // an undrawn diagram stands at the height it was drawn at until it is drawn again, so the place inside it exists
    function reserve(tall) {
        (tall || []).forEach(function (t) {
            var b = doc.getElementById(t[0]);
            if (!b || b.querySelector('svg') || b.getBoundingClientRect().height >= t[1]) return;
            b.style.boxSizing = 'border-box';
            b.style.minHeight = t[1] + 'px';
            var free = function () { b.style.minHeight = ''; b.style.boxSizing = ''; };
            var api = window.kronikol_diagrams;
            if (api && api.whenDrawn) api.whenDrawn(b, { timeout: 60000 }).then(free, free); else setTimeout(free, 60000);
        });
    }`],
  [`                    if (a) return { at: a, dy: Math.round(el.getBoundingClientRect().top - top), y: y };`,
   `                    if (a) return { at: a, dy: Math.round(el.getBoundingClientRect().top - top), y: y, tall: tallNear(el, top) };`],
];
// every step of the hold, written down (on a page built from the prototype's sources)
module.exports.trace = [
  [`        var off = el.getBoundingClientRect().top - (typeof top === 'function' ? top() : top);
        if (Math.abs(off) > 1) window.scrollTo`, `        var off = el.getBoundingClientRect().top - (typeof top === 'function' ? top() : top);
        (window.__hold = window.__hold || []).push([Math.round(performance.now()), 'keep off ' + Math.round(off), 'y ' + Math.round(window.scrollY) + ' was ' + Math.round(y)]);
        if (Math.abs(off) > 1) window.scrollTo`],
  [`    function scrolled() {
        if (Math.abs(window.scrollY - y) <= 2) return;`, `    function scrolled() {
        (window.__hold = window.__hold || []).push([Math.round(performance.now()), 'scrolled', 'y ' + Math.round(window.scrollY) + ' was ' + Math.round(y) + ' max ' + (root.scrollHeight - window.innerHeight)]);
        if (Math.abs(window.scrollY - y) <= 2) return;`],
  [`    function stop() {
        if (watch) watch.disconnect();`, `    function stop() {
        (window.__hold = window.__hold || []).push([Math.round(performance.now()), 'let go', (new Error().stack || '').split('\\n').slice(2, 5).map(s => s.trim().split(' ')[1]).join('<')]);
        if (watch) watch.disconnect();`],
  [`    _landing = held;
    root.style.overflowAnchor = 'none';`, `    _landing = held;
    (window.__hold = window.__hold || []).push([Math.round(performance.now()), 'hold ' + (el.id || el.className), 'top ' + Math.round(typeof top === 'function' ? top() : top) + ' y ' + Math.round(y)]);
    root.style.overflowAnchor = 'none';`],
];

// ---- F6: a closed scenario's placeholder is the height its one line has, an open one's stays ----
module.exports.closedrow = [[`            contain-intrinsic-size: auto 150px;
            scroll-margin-top: calc(var(--kron-nav-h, 0px) + 12px);
        }
`, `            contain-intrinsic-size: auto 150px;
            scroll-margin-top: calc(var(--kron-nav-h, 0px) + 12px);
        }
        .scenario:not([open]) { contain-intrinsic-size: auto calc(var(--kron-fs-body) * 1.5); }
`]];

// ---- the browser's own anchoring told where the window begins for the reader: below the bar ----
module.exports.pad = [[`        .scenario {
            margin: 0;
            padding: 12px 16px;`, `        html { scroll-padding-top: var(--kron-nav-h, 0px); }
        .scenario {
            margin: 0;
            padding: 12px 16px;`]];

// the prototype's page with F4's rule taken out: the saving fix on its own
module.exports.unrow = [[`        .scenario:not([open]) { contain-intrinsic-size: auto calc(var(--kron-fs-body) * 1.5); }
`, '']];
