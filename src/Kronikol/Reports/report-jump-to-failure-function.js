var _failureAt = null;
// The failures a press goes through, in the page's order, each a card. What a filter hides is not one, as a press would go to a
// scenario nobody sees, and with one test project chosen in a merged report the count was of every project's (#152); nor is a
// scenario that is no test, which is no failure of the run's.
function failure_scenarios() {
    return Array.prototype.filter.call(document.querySelectorAll('details.scenario[data-status="Failed"]:not([data-not-a-test])'), function (el) { return el.style.display !== 'none'; });
}
// A data-driven test is one card, with no address of its own: its first failed row's is the failure's, in the table on show.
function failed_row(el) {
    return Array.prototype.filter.call(el.querySelectorAll('tr.row-failed[data-stable-id]'), function (r) { return r.closest('table').style.display !== 'none'; })[0];
}
// Next Failure is a place of its own (5.2.0, plans/BACK_BUTTON_NAVIGATION_PLAN.md Q3): each press adds an entry, so Back
// is the failure before it, then where the reader started. A press goes on from the failure last shown, also where a filter hides
// that one by now, and after the last begins again.
function jump_to_next_failure() {
    var failures = failure_scenarios();
    var el = failures.filter(function (f) { return _failureAt && _failureAt.compareDocumentPosition(f) & 4; })[0] || failures[0];
    if (!el) return;
    var id = (failed_row(el) || el).getAttribute('data-stable-id');
    if (window.kronikol_nav && id) window.kronikol_nav.go({ anchor: 'sid-' + id, failure: el });
    else show_failure(el);
}
function show_failure(el) {
    mark_failure(el);
    for (var p = el; p; p = p.parentElement) if (p.localName === 'details') p.setAttribute('open', '');
    var row = failed_row(el);
    if (row) row.click();
    // Not smoothly: a smooth scroll across features the browser has never drawn is aimed at their
    // content-visibility placeholders and ends past the failure (jump_into_view says why).
    if (row && row_or_card(row, el) === row) jump_into_view(row);
    else jump_into_view(el.querySelector(':scope > summary') || el, 'start');
}
// The counter says which failure shows, after Back or Forward to one too, and a link to one that a filter hides is where the
// next press goes on from.
function mark_failure(el) {
    if (el.getAttribute('data-status') !== 'Failed') return;
    _failureAt = el;
    count_failures();
}
// Which one of how many on show. Where there is none the button says so, and stays one, as a disabled one loses the focus.
function count_failures() {
    var failures = failure_scenarios(), counter = document.getElementById('failure-counter'), next = document.querySelector('.jump-to-failure');
    if (counter) counter.textContent = '(' + (failures.indexOf(_failureAt) + 1) + '/' + failures.length + ')';
    if (!next) return;
    next.setAttribute('aria-disabled', String(!failures.length));
    next.title = failures.length ? 'Go to the next failed scenario; the count says which one of how many' : 'The filters show no failed scenario';
}
document.addEventListener('kron-filter-change', count_failures);
