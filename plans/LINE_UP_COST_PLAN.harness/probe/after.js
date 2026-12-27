// What does a fault that lays parts out late look like in counts, whatever the load? For toggles back to a drawn state, lined
// up: the layouts in all against the number of parts drawn, and the layouts once the toggle is over (its last frame painted).
// node after.js <page> <seconds> <label> [plain] ; W and H in the environment set the window
const { open } = require('./lib.js');
const [file, secs, label, plain] = process.argv.slice(2);
(async () => {
  const p = await open(file, { width: +(process.env.W || 1920), height: +(process.env.H || 1080) }), rows = [];
  const layouts = async () => (await p.metrics()).LayoutCount;
  await p.lineUp(!plain);
  for (const s of ['collapsed', 'truncated']) await p.toggle(s);
  const t0 = Date.now();
  while (Date.now() - t0 < +secs * 1000) for (const s of ['collapsed', 'truncated']) {
    await p.settle();
    const a = await layouts();
    await p.page.evaluate(`(${TOGGLE})('${s}')`);
    const b = await layouts();
    await p.settle();
    const c = await layouts(), parts = await p.page.evaluate(() => document.querySelectorAll("[data-diagram-type='plantuml']")[0].querySelectorAll(':scope > .puml-fragment').length);
    rows.push({ s, parts, all: c - a, after: c - b });
  }
  const tally = v => Object.entries(v.reduce((m, x) => (m[x] = (m[x] || 0) + 1, m), {})).map(([k, n]) => `${k}:${n}`).join(' ');
  console.log(`${label}${plain ? ', not lined up' : ''}: ${rows.length} toggles, stretch ${(await p.stretch()).toFixed(2)}` + ['collapsed', 'truncated'].map(s => { const v = rows.filter(r => r.s === s); return ` | ${s} ${v[0].parts} parts: over 3 a part {${tally(v.map(r => r.all - 3 * r.parts))}}, once over {${tally(v.map(r => r.after))}}`; }).join(''));
  await p.close();
})().catch(e => { console.error(label, String(e).slice(0, 300)); process.exit(1); });
const TOGGLE = `(details) => new Promise(done => {
  const c = document.querySelector("[data-diagram-type='plantuml']"), before = c.querySelector(':scope > .puml-fragment > svg');
  const check = () => {
    const parts = Array.from(c.querySelectorAll(':scope > .puml-fragment'));
    if (!c._noteRendering && !document.contains(before) && parts.length && parts.every(p => p.querySelector(':scope > svg')))
      requestAnimationFrame(() => { const ch = new MessageChannel(); ch.port1.onmessage = () => done(0); ch.port2.postMessage(0); });
    else setTimeout(check, 5);
  };
  window._setReportDetails(details);
  check();
})`;
