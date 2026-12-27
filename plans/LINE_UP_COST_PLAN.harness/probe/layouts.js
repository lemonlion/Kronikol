// Is the layout count one number per state, whichever way? node layouts.js <page> <seconds> <label> [throttle] [w h]
// Reads the fact's protocol too: the first toggle of each kind uncounted, then two of each counted, over and over.
const { open } = require('./lib.js');
const [file, secs, label, throttle = 0, w = 1920, h = 1080] = process.argv.slice(2);
(async () => {
  const p = await open(file, { throttle: +throttle, width: +w, height: +h }), seen = {}, reads = [];
  for (const up of [true, false]) { await p.lineUp(up); for (const s of ['collapsed', 'truncated']) await p.toggle(s); }
  const t0 = Date.now(); let n = 0;
  while (Date.now() - t0 < +secs * 1000) {
    const read = { collapsed: [], truncated: [] };
    for (let k = 0; k < 2; k++) for (const up of k ? [false, true] : [true, false]) { await p.lineUp(up); for (const s of ['collapsed', 'truncated']) { const t = await p.toggle(s); n++; read[s].push(t.layouts); const key = `${s} ${up ? 'lined' : 'plain'}`; (seen[key] = seen[key] || {})[t.layouts] = (seen[key][t.layouts] || 0) + 1; } }
    reads.push(Object.values(read).some(v => new Set(v).size > 1));
  }
  console.log(`${label}: ${n} toggles, stretch ${(await p.stretch()).toFixed(2)}; the fact would fail ${reads.filter(Boolean).length} of ${reads.length} times; layouts (count: toggles) ${Object.entries(seen).map(([k, v]) => `${k} ${JSON.stringify(v).replace(/"/g, '')}`).join(', ')}`);
  await p.close();
})().catch(e => { console.error(label, String(e).slice(0, 300)); process.exit(1); });
