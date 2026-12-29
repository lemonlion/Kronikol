// node scrollwork.js <engine> <page> <dir>...   as scrollcost.js, with what each step had to lay out: scenarios laid out for each step, and the same steps on a first reading (Expand all once, never closed)
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package'), path = require('path');
const [engine, page, ...dirs] = process.argv.slice(2);
(async () => { const b = await pw[engine].launch({ headless: true });
  for (const d of dirs) { const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage(); await p.goto('file:///' + path.resolve(d, page + '.html').replace(/\\/g, '/')); await p.waitForFunction(() => +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100 });
    console.log(engine.padEnd(8), path.basename(d).padEnd(12), await p.evaluate(async () => {
      const f = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); })), press = w => document.querySelector(`.fold-btn.fold-${w}[data-fold="scenarios"]`).click(), wait = ms => new Promise(r => setTimeout(r, ms));
      let laid = 0; document.addEventListener('contentvisibilityautostatechange', e => { if (!e.skipped) laid++; }, true);
      const pass = async n => { scrollTo(0, 0); await f(); await wait(200); laid = 0; const a = [], from = scrollY; for (let i = 0; i < n; i++) { const t = performance.now(); scrollBy(0, 600); await f(); a.push(performance.now() - t); } await wait(100); a.sort((x, y) => x - y); return `median ${a[n >> 1].toFixed(1)} mean ${(a.reduce((x, y) => x + y) / n).toFixed(1)} ms, ${(laid / n).toFixed(1)} scenarios laid out a step`; };
      press('expand'); await wait(400); const first = await pass(40), second = await pass(40); scrollTo(0, 0); await f(); press('collapse'); await wait(400); press('expand'); await wait(400); const again = await pass(40), more = await pass(40);
      return `first reading ${first} | second ${second} | closed and opened ${again} | and once more ${more}`; })); await p.context().close(); }
  await b.close(); })().catch(e => { console.log(String(e).slice(0, 300)); process.exit(1); });
