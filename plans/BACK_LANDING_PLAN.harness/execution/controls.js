// The report's own controls on 2,000 scenarios, with a closed scenario at a line's placeholder and laid out for real.   node controls.js --engine chromium [--runs 3]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const med = a => [...a].sort((x, y) => x - y)[a.length >> 1];
(async () => {
  const browser = await pw[args.engine].launch({ headless: true }), got = {}, names = (args.variants || 'line,laid').split(',');
  for (let run = 0; run < +(args.runs || 3); run++) for (const name of run % 2 ? [...names].reverse() : names) {
    const p = await (await browser.newContext({ viewport: { width: 1280, height: 900 } })).newPage();
    await p.goto('file:///' + path.join(__dirname, 'pages', 'big.' + name + '.html').replace(/\\/g, '/'));
    await p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
    const r = await p.evaluate(async () => {
      const painted = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); }));
      for (let i = 0; i < 5; i++) await painted();
      const timed = async f => { const t = performance.now(); f(); await painted(); await painted(); return performance.now() - t; };
      const fold = (n, k) => document.querySelector(`button.fold-${k}[data-fold='${n}']`).click(), out = {};
      out.expandFeatures = await timed(() => fold('features', 'expand'));
      const theme = document.querySelector('.theme-toggle, #theme-toggle, [data-theme-toggle], .theme-switch button');
      out.theme = theme ? await timed(() => theme.click()) : -1;
      const box = document.getElementById('searchbar'); const type = v => { box.value = v; box.dispatchEvent(new Event('input', { bubbles: true })); };
      const until = async (f, ok) => { const t = performance.now(); f(); for (let i = 0; i < 200 && !ok(); i++) await painted(); await painted(); return performance.now() - t; };
      const shown = () => [...document.querySelectorAll('details.scenario')].filter(s => s.style.display !== 'none' && !s.hidden && s.offsetParent !== null).length;
      const all = shown();
      out.filter = await until(() => type('Scenario 00'), () => shown() < all); out.left = shown();
      out.unfilter = await until(() => type(''), () => shown() === all);
      out.expandScenarios = await timed(() => fold('scenarios', 'expand'));
      out.collapseScenarios = await timed(() => fold('scenarios', 'collapse'));
      out.page = document.documentElement.scrollHeight; out.shown = all; return out;
    });
    const g = got[name] = got[name] || {}; for (const k in r) (g[k] = g[k] || []).push(r[k]);
    await p.close();
  }
  for (const n of names) console.log(args.engine.padEnd(8), n.padEnd(6), Object.entries(got[n]).map(([k, v]) => k + ' ' + Math.round(med(v))).join('  '));
  await browser.close();
})().catch(e => { console.log(args.engine, String(e).slice(0, 300)); process.exit(1); });
