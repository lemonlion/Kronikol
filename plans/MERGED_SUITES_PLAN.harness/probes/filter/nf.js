// Next Failure under random filters, sorts, links, tabs, Back and Forward. What a press goes to and what the count says is worked out here from the data
// file (which test failed) and the page's order: the first failure on show after the one last shown, else the first.
const L = require('./pw.js'); const fs = require('fs');
function rng(seed) { let s = seed * 7919 + 1; return () => (s = (s * 48271) % 2147483647) / 2147483647; }
let checks = 0, bad = 0, presses = 0, tables = 0, far = 0, hiddenGoesOn = 0, none = 0;
async function walk(seed) {
  const rows = JSON.parse(fs.readFileSync(L.R + `nf${seed}/rows.json`, 'utf8')), r = rng(seed), pick = a => a[Math.floor(r() * a.length)];
  const cards = new Map(); rows.forEach(x => { const c = cards.get(x.card) || { ids: [], failed: [], test: x.test, outline: x.outline }; c.ids.push(x.sid); if (x.failed) c.failed.push(x.sid); cards.set(x.card, c); });
  const cardOf = new Map(); cards.forEach((c, k) => c.ids.forEach(i => cardOf.set(i, k)));
  const p = await L.open(`nf${seed}/out/Combined.html`); await L.filters(p);
  // each card of the page by one of its ids, in the page's order, with whether it is on show and where it stands
  const look = () => p.evaluate(() => ({
    cards: Array.from(document.querySelectorAll('details.scenario')).map(e => ({ sid: e.getAttribute('data-stable-id') || e.querySelector('tr[data-stable-id]').getAttribute('data-stable-id'), shown: e.style.display !== 'none', open: e.open,
      round: (() => { for (let q = e.parentElement; q; q = q.parentElement) if (q.localName === 'details' && !q.open) return false; return true; })(), top: e.querySelector(':scope > summary').getBoundingClientRect().top,
      row: (t => t && { id: t.getAttribute('data-stable-id'), top: t.getBoundingClientRect().top, bottom: t.getBoundingClientRect().bottom })(Array.from(e.querySelectorAll('tr.row-active')).filter(t => t.closest('table').style.display !== 'none')[0]) })),
    orders: Array.from(document.querySelectorAll('#report-content > details.feature')).map(f => +f.style.order || 0),
    foot: document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom, count: document.getElementById('failure-counter') ? document.getElementById('failure-counter').textContent : null, off: (document.querySelector('.jump-to-failure') || { getAttribute() { } }).getAttribute('aria-disabled'), title: (document.querySelector('.jump-to-failure') || {}).title,
    tab: document.querySelector('.report-tab[aria-selected=true]').getAttribute('data-tab'), hash: location.hash, h: innerHeight }));
  let at = null; const settle = () => p.waitForTimeout(320), entry = () => p.evaluate(() => history.state && history.state.kronikol && history.state.kronikol.id);
  const entries = [await entry()]; let here = 0;
  const failing = s => s.cards.map(c => Object.assign({ key: cardOf.get(c.sid) }, c)).filter(c => c.shown && cards.get(c.key).failed.length && cards.get(c.key).test);
  const fault = (step, what, why, s) => { bad++; console.log('BAD', seed, step, what, why, s.count, s.off, s.hash); };
  const arrivedAt = s => { const m = /^#sid-([0-9a-f]+)/.exec(s.hash); if (m && cards.get(cardOf.get(m[1])).failed.length) at = cardOf.get(m[1]); };
  if (!(await look()).count) { await p.context().close(); return; }
  for (let step = 0; step < 34; step++) {
    const o = r(); let what, want = null, before = null;
    if (o < 0.34) {
      what = 'press'; before = await look(); const f = failing(before), keys = before.cards.map(c => cardOf.get(c.sid)), from = at === null ? -1 : keys.indexOf(at);
      want = f.find(c => keys.indexOf(c.key) > from) || f[0] || null; if (at !== null && !f.some(c => c.key === at) && f.length) hiddenGoesOn++;
      await p.evaluate(() => document.querySelector('.jump-to-failure').click()); presses++; if (want) at = want.key; else none++;
    } else if (o < 0.44) { what = 'chip'; await p.evaluate(k => { const c = document.querySelectorAll('.suite-toggle'); c[k % c.length].click(); }, Math.floor(r() * 9)); }
    else if (o < 0.5) { const s = pick(['Passed', 'Failed', 'Skipped']); what = 'status ' + s; await p.evaluate(s => document.querySelector(`.status-toggle[data-status=${s}]`).click(), s); }
    else if (o < 0.56) { what = 'tag'; await p.evaluate(() => { const c = document.querySelector('.tag-toggle[data-tag=smoke]'); if (c) c.click(); }); }
    else if (o < 0.62) { const q = pick(['suite:t', 'handles', 'rejects', '-suite:orders', '']); what = 'field ' + q; await p.evaluate(q => { const b = document.getElementById('searchbar'); b.value = q; run_search_scenarios(); }, q); }
    else if (o < 0.72) { const x = pick(rows); what = 'link'; await p.evaluate(i => { location.hash = 'sid-' + i; }, x.sid); if (cards.get(x.card).failed.length) at = x.card; }
    else if (o < 0.77) { what = 'shown by the note'; if (await p.locator('.filtered-out-note button').count()) await p.evaluate(() => document.querySelector('.filtered-out-note button').click()); else what = 'clear all', await p.evaluate(() => clear_all_filters()); }
    else if (o < 0.83) { what = 'sort'; await p.evaluate(k => { const s = document.getElementById('features-sort'); s.selectedIndex = k % s.options.length; s.dispatchEvent(new Event('change', { bubbles: true })); }, Math.floor(r() * 9)); }
    else if (o < 0.88) { what = 'tab'; await p.evaluate(t => { const b = document.querySelector(`.report-tab[data-tab=${t}]`); if (b) b.click(); }, pick(['timeline', 'features'])); }
    else if (o < 0.92) { what = 'all shut'; await p.evaluate(() => document.querySelectorAll('details.feature, details.rule, details.scenario').forEach(d => { d.open = false; })); }
    else { what = r() < 0.7 ? 'back' : 'forward'; if (what === 'back' ? here > 0 : here < entries.length - 1) { await p.evaluate(w => history[w](), what); await settle(); here = entries.indexOf(await entry()); arrivedAt(await look()); } else what += ', nowhere'; }
    await settle(); const id = await entry(); if (!entries.includes(id)) { entries.length = ++here; entries.push(id); }
    const s = await look(), f = failing(s), i = at === null ? -1 : f.findIndex(c => c.key === at); checks++;
    const said = `(${i + 1}/${f.length})`;
    if (s.count !== said) fault(step, what, 'the count should say ' + said, s);
    if (s.off !== null && (s.off === 'true') !== !f.length || (s.title === 'The filters show no failed scenario') !== !f.length && s.off !== null) fault(step, what, 'the button is ' + s.off + ', ' + s.title, s);
    if (s.orders.some((x, k) => k && x < s.orders[k - 1])) fault(step, what, 'the page has not taken the order it shows', s);
    if (what === 'press' && want) {
      const c = s.cards.find(c => cardOf.get(c.sid) === want.key), data = cards.get(want.key);
      // the card by its title, or, where the window cannot hold its failed row below that, by the row
      const row = data.outline ? c.row : null, title = c.top >= 0 && c.top < s.h, held = !row || row.top >= s.foot - 1 && row.bottom <= s.h + 1;
      if (!title) far++;
      if (!(c.open && c.round && (title || row) && held && s.tab === 'features')) fault(step, what, `not in sight: open ${c.open} round ${c.round} top ${c.top} row ${row && Math.round(row.top)} to ${row && Math.round(row.bottom)} of ${s.h} tab ${s.tab}`, s);
      const m = /^#sid-([0-9a-f]+)/.exec(s.hash); if (!m || !data.failed.includes(m[1])) fault(step, what, 'the address is not of a failed test of it', s);
      if (data.outline) { tables++; if (row.id !== m[1]) fault(step, what, `the row on show is ${row.id}`, s); }
    }
    if (bad > 8) break;
  }
  if (p.errors.length) { bad++; console.log(seed, p.errors); }
  await p.context().close();
}
(async () => {
  const seeds = process.argv.slice(2).map(Number); let next = 0;
  await Promise.all(Array.from({ length: 5 }, async () => { while (next < seeds.length) await walk(seeds[next++]); }));
  console.log('checks', checks, 'bad', bad, '| presses', presses, 'to a data-driven test', tables, 'far down its table', far, 'on from a hidden one', hiddenGoesOn, 'with none on show', none);
  await L.close();
})().catch(e => { console.error(e); process.exit(1); });
