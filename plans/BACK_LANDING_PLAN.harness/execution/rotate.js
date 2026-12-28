// rotate.js --page <diagrams.html> [--engine chromium] [--sid nth]   a phone turned on its side right after a link landed, with no touch: is the scenario's title still on the screen?
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].slice(2)] = process.argv[i + 1];
const pw = require(args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const url = 'file:///' + require('path').resolve(args.page).replace(/\\/g, '/');
(async () => {
  const b = await pw[args.engine || 'chromium'].launch(), p = await (await b.newContext({ viewport: { width: 390, height: 844 } })).newPage();
  const ready = async () => { await p.locator('details.feature').first().waitFor({ state: 'attached' }); await p.waitForFunction(() => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100, timeout: 60000 }); };
  await p.goto(url); await ready(); const sid = await p.locator('details.scenario').nth(+(args.nth || 7)).getAttribute('data-stable-id');
  await p.goto('about:blank'); await p.goto(url + '#sid-' + sid); await ready(); await p.waitForTimeout(2500);
  const top = () => p.evaluate(s => { const t = document.querySelector(`details.scenario[data-stable-id='${s}'] > summary`).getBoundingClientRect(); return Math.round(t.top) + ' to ' + Math.round(t.bottom) + ' in a window of ' + innerHeight + (window._landing ? ', held' : ''); }, sid);
  const out = [await top()]; await p.setViewportSize({ width: 844, height: 390 }); await p.waitForTimeout(1500); out.push(await top()); await p.setViewportSize({ width: 390, height: 844 }); await p.waitForTimeout(1500); out.push(await top());
  console.log((args.engine || 'chromium').padEnd(9), args.page.split(/[\\/]/).slice(-2).join('/').padEnd(30), out.join('  |  ')); await b.close();
})().catch(e => { console.log('ERROR', String(e).slice(0, 300)); process.exit(1); });
