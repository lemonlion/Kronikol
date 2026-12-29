// ComponentDiagram.html of several suites: a suite's link leads to its heading, and so does an address that names one
// (#suite-Orders.Tests). The page draws a diagram as it comes near the window, so those above the heading are drawn after
// the jump and each pushes it further down. So it is held at the top of the window, or as near as the page's end allows,
// until the reader moves. (The report holds its own landings, with a bar and closed cards to mind: hold_landing,
// report-url-hash-function.js.)
(function () {
    var root = document.documentElement, held = null, y = 0, loading = true;
    function keep() {
        if (!held) return;
        held.scrollIntoView({ behavior: 'instant', block: 'start' });
        y = window.scrollY;
    }
    function let_go() {
        if (!held) return;
        held = null;
        root.style.overflowAnchor = '';
    }
    function named() {
        var id = location.hash.substring(1);
        try { id = decodeURIComponent(id); } catch (e) { /* no address of this page's: as it stands */ }
        return id.indexOf('suite-') === 0 ? document.getElementById(id) : null;
    }
    // The browser's own scroll anchoring is off meanwhile: it holds what stands at the top of the window, and its scrolls
    // would read as the reader's.
    function land() {
        held = named();
        root.style.overflowAnchor = held ? 'none' : '';
        keep();
    }
    // at the reader's first press, before the page has moved by it
    ['wheel', 'touchmove', 'keydown'].forEach(function (k) {
        window.addEventListener(k, let_go, { capture: true, passive: true });
    });
    // A scroll that the page did not make and no press announced: a scroll bar, a find in the page. Not while the page
    // loads: a reload puts back the place the reader had, in a page of other heights.
    window.addEventListener('scroll', function () {
        if (!held || Math.abs(window.scrollY - y) <= 2) return;
        if (loading) keep(); else let_go();
    }, { passive: true });
    window.addEventListener('load', function () {
        requestAnimationFrame(function () { requestAnimationFrame(function () { loading = false; }); });
    });
    window.addEventListener('hashchange', land);
    new ResizeObserver(keep).observe(document.body);
    land();
})();
