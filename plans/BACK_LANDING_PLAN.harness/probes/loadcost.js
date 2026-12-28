// What the two placeholders cost: opening a report of 2,000 closed scenarios, and a jump into its middle.
// node loadcost.js --engine chromium [--runs 5]   The two pages take turns, so a busy machine weighs on both alike.
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const med = a => [...a].sort((x, y) => x - y)[a.length >> 1];
(async () => {
  const browser = await pw[args.engine].launch({ headless: true }), got = {};
  for (let run = 0; run < +(args.runs || 5); run++) for (const page of run % 2 ? ['big-open.row.html', 'big-open.html'] : ['big-open.html', 'big-open.row.html']) {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 900 } }), p = await ctx.newPage();
    await p.addInitScript(() => {
      window.__long = []; try { new PerformanceObserver(l => l.getEntries().forEach(e => window.__long.push(Math.round(e.duration)))).observe({ type: 'longtask', buffered: true }); } catch (e) { }
    });
    await p.goto('file:///' + path.join(__dirname, 'pages-rel', page).replace(/\\/g, '/'));
    await p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
    const r = await p.evaluate(async () => {
      const painted = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); }));
      for (let i = 0; i < 10; i++) await painted();
      const loaded = window.__long.reduce((a, b) => a + b, 0), all = document.querySelectorAll('details.scenario');
      window.__long.length = 0;
      const t = performance.now(); all[1000].scrollIntoView(); const jump = performance.now() - t;
      let worst = 0, last = performance.now(); for (let i = 0; i < 10; i++) { await painted(); const n = performance.now(); worst = Math.max(worst, n - last); last = n; }
      return { jump, ten: performance.now() - t, worst, loaded, drawn: [...all].filter(s => { const q = s.getBoundingClientRect(); return q.bottom > 0 && q.top < innerHeight; }).length };
    });
    const g = got[page] = got[page] || { jump: [], ten: [], worst: [], loaded: [], drawn: [] }; for (const k in g) g[k].push(r[k]);
    await ctx.close();
  }
  for (const page of ['big-open.html', 'big-open.row.html']) { const g = got[page]; console.log(args.engine.padEnd(8), page.padEnd(18), `long tasks to the tenth frame ${med(g.loaded)} ms; the jump itself ${med(g.jump).toFixed(1)} ms, ten frames after it ${med(g.ten).toFixed(0)} ms, the longest ${med(g.worst).toFixed(0)} ms; ${med(g.drawn)} scenarios on the screen`); }
  await browser.close();
})().catch(e => { console.log(args.engine, String(e).split('\n')[0]); process.exit(1); });
