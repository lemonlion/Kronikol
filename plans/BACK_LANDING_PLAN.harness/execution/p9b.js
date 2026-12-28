// The reload of P9 step 2, frame by frame: the bar, the scroll, the page, the scenario and its feature.   node p9b.js <page> [runs]
const path = require('path'), pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
(async () => {
  const b = await pw.chromium.launch({ headless: true });
  for (let run = 0; run < +(process.argv[3] || 2); run++) {
    const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage(), url = 'file:///' + path.join(__dirname, 'pages', process.argv[2]).replace(/\\/g, '/');
    await p.addInitScript(() => {
      window.__log = []; const t0 = performance.now(); let last = null;
      const to = window.scrollTo; window.scrollTo = function (o) { window.__log.push(Math.round(performance.now() - t0) + ' scrollTo ' + JSON.stringify(o) + ' at y' + Math.round(scrollY) + ' page ' + document.documentElement.scrollHeight + ' bar ' + (document.querySelector('.toolbar-row.report-nav') || { getBoundingClientRect: () => ({}) }).getBoundingClientRect().height); return to.apply(this, arguments); };
      (function tick() { const bar = document.querySelector('.toolbar-row.report-nav'), s = document.querySelector('details.scenario[open]'); if (bar) { const k = 'bar ' + Math.round(bar.getBoundingClientRect().height) + ' navh ' + getComputedStyle(document.documentElement).getPropertyValue('--kron-nav-h') + ' y' + Math.round(scrollY) + ' page ' + document.documentElement.scrollHeight + ' scenario ' + (s ? Math.round(s.getBoundingClientRect().top) : '-') + ' tab ' + ((document.querySelector('.report-tab[aria-selected=true]') || { dataset: {} }).dataset.tab) + ' nav ' + document.documentElement.getAttribute('data-kron-nav'); if (k !== last) { window.__log.push(Math.round(performance.now() - t0) + ' ' + k); last = k; } } requestAnimationFrame(tick); })();
    });
    const nav = n => p.waitForFunction(n => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > n, n, { polling: 200, timeout: 60000 }), now = () => p.evaluate(() => +document.documentElement.getAttribute('data-kron-nav'));
    await p.goto(url); await nav(0); let n = await now(); await p.locator('#tab-history').click(); await nav(n);
    n = await now(); await p.locator('#history-section a.history-link').first().click(); await nav(n);
    const top = () => p.evaluate(() => Math.round(document.querySelector('details.scenario[open]').getBoundingClientRect().top)), t = await top(); await p.waitForTimeout(run ? 800 : 0); const t1 = await top();
    await p.reload(); await nav(0); const a = await top();
    console.log(`run ${run}: ${t} (later ${t1}) after the reload ${a}   entry ${await p.evaluate(() => JSON.stringify(history.state.kronikol.scroll))}\n   ` + (await p.evaluate(() => window.__log)).join('\n   ')); await p.close();
  }
  await b.close();
})().catch(e => { console.error(String(e).slice(0, 500)); process.exit(1); });
