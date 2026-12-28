// drift.js --page report.372.html --engine webkit [--n 8] [--dpr 1]   where a title stands after each of n reloads
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].slice(2)] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const url = 'file:///' + require('path').join(__dirname, '..', 'pages', args.page).replace(/\\/g, '/');
(async () => {
  const b = await pw[args.engine].launch({ headless: true });
  const c = await b.newContext({ viewport: { width: 1280, height: 700 }, deviceScaleFactor: +(args.dpr || 1) }), p = await c.newPage();
  const ready = async () => { await p.locator('details.feature').first().waitFor({ state: 'attached' }); await p.waitForFunction(() => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100, timeout: 60000 }); await p.waitForTimeout(500); };
  const tops = () => p.evaluate(() => { const l = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom; return [...document.querySelectorAll('details.feature')].map(e => e.getBoundingClientRect().top).filter(t => t > l)[0] + ' y ' + scrollY; });
  await p.goto(url); await ready(); await p.mouse.click(4, 400);
  // the title just under the bar at half a pixel, so the place saved is rounded
  const f = await p.evaluate(async () => {
    const bar = document.querySelector('.toolbar-row.report-nav'), all = [...document.querySelectorAll('details.feature')];
    const line = () => bar.getBoundingClientRect().height + (parseFloat(getComputedStyle(bar).top) || 0);
    scrollTo(0, 800); await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
    for (let i = 0; i < 60; i++) { const t = all.map(e => e.getBoundingClientRect().top - line()).find((t, k) => t < 2 && t + all[k].getBoundingClientRect().height > 2); if (((t % 1) + 1) % 1 >= .5) return t; scrollBy(0, 47); await new Promise(r => requestAnimationFrame(r)); }
    return 'none at half a pixel';
  });
  await p.waitForTimeout(400); const out = [await tops()];
  for (let i = 0; i < +(args.n || 8); i++) { await p.reload(); await ready(); out.push(await tops()); }
  console.log(args.engine, args.page, 'dpr ' + (args.dpr || 1), 'place at', f, '|', out.join(' | ')); await b.close();
})().catch(e => { console.log(args.engine, 'ERROR', String(e).slice(0, 200)); process.exit(1); });
