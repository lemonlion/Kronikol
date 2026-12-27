// the tail of the direct reading: many toggles back to a drawn state, the time in the line-up functions and the wait on their
// promise over the toggle's own time. node share.js <page> <throttle> <seconds>
const { open, med } = require('./lib.js');
const [file, throttle, secs] = process.argv.slice(2);
(async () => {
  const p = await open(file, { throttle: +throttle });
  await p.page.evaluate(() => {
    window.__own = 0;
    for (const n of ['_lineUpParts', '_lineUpCheck', '_lineUpPlace']) { const f = window[n]; window[n] = function () { const t = performance.now(), r = f.apply(this, arguments); window.__own += performance.now() - t; if (n !== '_lineUpParts' || !r) return r; const t1 = performance.now(); return r.then(x => { window.__own += performance.now() - t1; return x; }); }; }
  });
  for (const s of ['collapsed', 'truncated']) await p.toggle(s);
  const t0 = Date.now(), v = [];
  while (Date.now() - t0 < +secs * 1000) for (const s of ['collapsed', 'truncated']) { await p.page.evaluate(() => { window.__own = 0; }); const t = await p.toggle(s); v.push({ own: await p.page.evaluate(() => window.__own), fact: t.fact, bad: t.renders + t.aside + (t.pass - 1) }); }
  const sh = v.map(x => 100 * x.own / x.fact).sort((a, b) => a - b), q = f => sh[Math.min(sh.length - 1, Math.floor(f * sh.length))];
  // the reading a fact would take: four toggles in a row
  const four = []; for (let i = 0; i + 4 <= v.length; i++) four.push(100 * v.slice(i, i + 4).reduce((a, x) => a + x.own, 0) / v.slice(i, i + 4).reduce((a, x) => a + x.fact, 0));
  console.log(`${file.split(/[\\/]/).pop().padEnd(20)} slowed ${throttle}x stretch ${(await p.stretch()).toFixed(2)}: ${v.length} toggles of ${med(v.map(x => x.fact)).toFixed(0)} ms, own ${med(v.map(x => x.own)).toFixed(1)} ms; share median ${q(.5).toFixed(2)}% p90 ${q(.9).toFixed(2)}% max ${sh[sh.length - 1].toFixed(2)}%; four in a row at most ${Math.max(...four).toFixed(2)}%; toggles that drew anything again: ${v.filter(x => x.bad).length}`);
  await p.close();
})().catch(e => { console.error(String(e).slice(0, 300)); process.exit(1); });
