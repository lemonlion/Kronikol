// How often a toggle makes the diagram's one slider again, and what that takes. node slider.js <page> <rounds>
const { open, med } = require('./lib.js');
const [file, rounds] = process.argv.slice(2);
(async () => {
  const p = await open(file, { width: 1920, height: 1080 });
  await p.page.evaluate(() => { const f = window._addZoomButton; window.__z = { n: 0, ms: 0, each: [], boxes: new Set() }; window._addZoomButton = function (b) { const t = performance.now(), r = f.apply(this, arguments), d = performance.now() - t; window.__z.n++; window.__z.ms += d; window.__z.each.push(d); window.__z.boxes.add(b); return r; }; });
  for (const s of ['collapsed', 'truncated']) await p.toggle(s);
  const out = {};
  for (let k = 0; k < +rounds; k++) for (const s of ['collapsed', 'truncated']) {
    await p.page.evaluate(() => { window.__z.n = window.__z.ms = 0; window.__z.each = []; window.__z.boxes = new Set(); });
    const t = await p.toggle(s), z = await p.page.evaluate(() => ({ n: window.__z.n, ms: window.__z.ms, each: window.__z.each, boxes: window.__z.boxes.size }));
    (out[s] = out[s] || []).push({ ...z, fact: t.fact });
  }
  for (const [s, v] of Object.entries(out)) console.log(`${file.split(/[\\/]/).pop()} ${s}: _addZoomButton called ${v.map(x => x.n)} times a toggle for ${v.map(x => x.boxes)} box(es), ${v.map(x => x.ms.toFixed(0))} ms in all of ${v.map(x => x.fact.toFixed(0))} ms = ${(100 * med(v.map(x => x.ms / x.fact))).toFixed(1)}%; the calls of the last toggle: ${v[v.length - 1].each.map(x => x.toFixed(1)).join(' ')}`);
  await p.close();
})().catch(e => { console.error(String(e).slice(0, 300)); process.exit(1); });
