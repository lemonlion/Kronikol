const L = require('./pw.js');
function rng(seed) { let s = seed * 7919 + 1; return () => (s = (s * 48271) % 2147483647) / 2147483647; }
(async () => {
  let bad = 0, checks = 0;
  for (const seed of process.argv.slice(2).map(Number)) {
    const r = rng(seed), pick = a => a[Math.floor(r() * a.length)];
    const p = await L.open(`rnd${1 + seed % 4}/out/Combined.html`);
    const state = async () => { await p.waitForTimeout(380); return p.evaluate(() => JSON.stringify([location.hash, Array.from(document.querySelectorAll('details.scenario')).filter(s => s.style.display !== 'none').length, Array.from(document.querySelectorAll('.suite-toggle.suite-active')).map(c => c.getAttribute('data-suite')), Array.from(document.querySelectorAll('.status-toggle.status-active, .tag-toggle.tag-active')).map(c => c.textContent), document.getElementById('searchbar').value, search_query(), fc().items.filter(i => !i.xq && !i.xs).length, document.querySelector('.report-tab[aria-selected=true]').getAttribute('data-tab'), !document.querySelector('.suite-filters .group-clear').hidden])); };
    const log = [await state()], names = [];
    for (let i = 0; i < 24; i++) {
      const o = r(); let n;
      if (o < 0.4) { const k = Math.floor(r() * 6); n = 'chip ' + k; await p.evaluate(k => { const c = document.querySelectorAll('.suite-toggle'); c[k % c.length].click(); }, k); }
      else if (o < 0.5) { n = 'status'; await p.evaluate(() => document.querySelector('.status-toggle[data-status=Passed]').click()); }
      else if (o < 0.6) { const q = pick(['suite:t', '-suite:p', 'message', 'suite:"no suite"', '']); n = 'field ' + q; await p.evaluate(q => { const b = document.getElementById('searchbar'); b.value = q; run_search_scenarios(); }, q); }
      else if (o < 0.72) { const q = pick(['suite:t', 'message suite:p', 'returns', '-suite:orders lists']); n = 'search ' + q; await p.evaluate(q => window.kronikol_search.run(q), q); }
      else if (o < 0.82) { n = 'facet'; await p.evaluate(k => { const rows = []; let h = ''; document.querySelectorAll('#panel-search .search-side-heading, #panel-search .search-side-row').forEach(e => { if (e.classList.contains('search-side-heading')) h = e.textContent; else if (h === 'Suites') rows.push(e); }); if (rows.length && document.querySelector('.report-tab[data-tab=search][aria-selected=true]')) rows[k % rows.length].querySelector('button').click(); }, Math.floor(r() * 5)); }
      else if (o < 0.92) { const t = pick(['features', 'timeline']); n = 'tab ' + t; await p.evaluate(t => document.querySelector(`.report-tab[data-tab=${t}]`).click(), t); }
      else if (o < 0.96) { n = 'clear row'; await p.evaluate(() => { const c = document.querySelector('.suite-filters .group-clear'); if (!c.hidden) c.click(); }); }
      else { n = 'clear all'; await p.evaluate(() => clear_all_filters()); }
      const s = await state(); if (s !== log[log.length - 1]) { log.push(s); names.push(n); } else { /* no change, no entry expected */ }
    }
    // walk back: a run of one control's changes is one entry, so follow the entries by address
    let at = log.length - 1, steps = 0;
    while (at > 0 && steps < 40) { await p.goBack(); steps++; const s = await state(); checks++; let k = at - 1; while (k >= 0 && log[k] !== s) k--; if (k < 0) { bad++; console.log('BAD back', seed, names[at - 1], '\n   got ', s, '\n   want', log[at - 1]); break; } if (k < at - 1) { const same = names.slice(k, at); if (new Set(same).size > 1) { console.log('  (skipped over', same.join(' ; ') + ')'); } } at = k; }
    let f = at; for (let j = 0; j < steps; j++) { await p.goForward(); const s = await state(); checks++; let k = f + 1; while (k < log.length && log[k] !== s) k++; if (k >= log.length) { bad++; console.log('BAD forward', seed, '\n   got ', s, '\n   from', log[f]); break; } f = k; }
    if (p.errors.length) console.log(seed, p.errors);
    await p.context().close();
  }
  console.log('checks', checks, 'bad', bad);
  await L.close();
})().catch(e => { console.error(e); process.exit(1); });
