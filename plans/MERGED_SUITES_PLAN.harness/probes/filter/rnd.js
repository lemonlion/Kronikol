const L = require('./pw.js'); const fs = require('fs');
function rng(seed) { let s = seed * 7919 + 1; return () => (s = (s * 48271) % 2147483647) / 2147483647; }
(async () => {
  let checks = 0, bad = 0;
  for (const seed of process.argv.slice(2).map(Number)) {
    const rows = JSON.parse(fs.readFileSync(L.R + `rnd${seed}/rows.json`, 'utf8')); const r = rng(seed), pick = a => a[Math.floor(r() * a.length)];
    const suites = [...new Set(rows.map(x => x.suite))];
    const p = await L.open(`rnd${seed}/out/Combined.html`); await L.filters(p);
    const st = { suites: new Set(), status: new Set(), tag: new Set(), q: null };
    const hist = [];
    const norm = s => s.replace(/"/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
    const nameOf = s => s === null ? 'no suite' : s;
    const wholes = new Set(suites.map(s => norm(nameOf(s))));
    const okRow = (x, s) => (!s.suites.size || s.suites.has(x.suite)) && (!s.status.size || s.status.has(x.result)) && (!s.tag.size || [...s.tag].some(t => x.tags.includes(t))) && (!s.q || s.q.test(x));
    const mkq = () => { const parts = [], tests = [];
      const n = 1 + Math.floor(r() * 2);
      for (let i = 0; i < n; i++) { const neg = r() < 0.35; let k = 1 + Math.floor(r() * 2); const vs = []; for (let j = 0; j < k; j++) { let v = nameOf(pick(suites)); if (r() < 0.6) { const a = Math.floor(r() * v.length); v = v.slice(a, a + 1 + Math.floor(r() * 6)); } v = v.trim(); if (norm(v) === '' || v.includes(',') && !wholes.has(norm(v))) v = 'tests'; if (r() < 0.3) v = v.toUpperCase() === v.toUpperCase().toLowerCase() ? v : v.toUpperCase(); vs.push(v); }
        const joined = vs.join(','), quoted = /[\s()"]/.test(joined) || r() < 0.3; const pre = neg ? pick(['-', '!!', 'not ']) : ''; const key = r() < 0.2 ? 'SUITE:' : 'suite:';
        parts.push(pre + key + (quoted ? '"' + joined + '"' : joined)); const ws = vs.map(norm).filter(Boolean); tests.push(x => { const m = ws.some(w => wholes.has(w) ? norm(nameOf(x.suite)) === w : norm(nameOf(x.suite)).includes(w)); return neg ? !m : m; }); }
      if (r() < 0.4) { const w = pick(['message', 'returns', 'lists', 'handles']); parts.push(w); tests.push(x => (x.name + ' ' + x.feature).toLowerCase().includes(w)); }
      return { text: parts.join(' '), test: x => tests.every(t => t(x)) }; };
    const shown = q => q.evaluate(() => Array.from(document.querySelectorAll('details.scenario')).filter(s => s.style.display !== 'none' && s.closest('details.feature').style.display !== 'none').map(s => s.getAttribute('data-stable-id')).sort());
    for (let step = 0; step < 40; step++) {
      const op = r(); let what;
      if (op < 0.45) { const s = pick(suites); what = 'chip ' + s; await p.evaluate(s => { const c = Array.from(document.querySelectorAll('.suite-toggle')).find(c => s === null ? c.hasAttribute('data-none') : !c.hasAttribute('data-none') && c.getAttribute('data-suite') === s); c.click(); }, s); st.suites.has(s) ? st.suites.delete(s) : st.suites.add(s); }
      else if (op < 0.55) { const s = pick(['Passed', 'Failed', 'Skipped', 'Bypassed']); what = 'status ' + s; await p.locator(`.status-toggle[data-status=${s}]`).click(); st.status.has(s) ? st.status.delete(s) : st.status.add(s); }
      else if (op < 0.62 && await p.locator('.tag-toggle[data-tag=smoke]').count()) { what = 'tag smoke'; await p.locator('.tag-toggle[data-tag=smoke]').click(); st.tag.has('smoke') ? st.tag.delete('smoke') : st.tag.add('smoke'); }
      else if (op < 0.9) { const q = mkq(); what = 'field ' + q.text; await p.evaluate(t => { const b = document.getElementById('searchbar'); b.value = t; run_search_scenarios(); }, q.text); st.q = q; }
      else if (op < 0.95) { what = 'clear row'; await p.evaluate(() => document.querySelector('.suite-filters .group-clear').click()); st.suites.clear(); }
      else { what = 'clear all'; await p.evaluate(() => clear_all_filters()); st.suites.clear(); st.status.clear(); st.tag.clear(); st.q = null; }
      await p.waitForTimeout(60);
      const want = rows.filter(x => okRow(x, st)).map(x => x.sid).sort(), got = await shown(p); checks++;
      if (JSON.stringify(want) !== JSON.stringify(got)) { bad++; console.log('BAD', seed, step, what, 'want', want.length, 'got', got.length, JSON.stringify([...st.suites]), st.q && st.q.text); if (bad > 6) process.exit(1); }
      if (step % 8 === 7) { await p.waitForTimeout(200); const h = await L.hash(p); const q2 = await L.open(`rnd${seed}/out/Combined.html`, { hash: h, wait: 350 }); const g2 = await shown(q2); checks++; if (JSON.stringify(g2) !== JSON.stringify(want)) { bad++; console.log('BAD LINK', seed, h, want.length, g2.length); } await q2.context().close(); }
    }
    if (p.errors.length) console.log(seed, p.errors);
    await p.context().close();
  }
  console.log('checks', checks, 'bad', bad);
  await L.close();
})().catch(e => { console.error(e); process.exit(1); });
