// oof.js --page <report> [--engine chromium]   absolutely positioned elements whose containing block is the page itself: Chromium can anchor on one though the root says overflow-anchor: none
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].slice(2)] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const url = 'file:///' + require('path').resolve(args.page).replace(/\\/g, '/');
(async () => {
  const b = await pw[args.engine || 'chromium'].launch({ headless: true }), p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
  await p.goto(url); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await p.waitForFunction(() => window.kronikol_nav && +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0, null, { polling: 100, timeout: 60000 });
  await p.evaluate(() => document.querySelectorAll('details').forEach(d => { d.open = true; })); await p.waitForTimeout(4000);
  const list = laid => p.evaluate(laid => {
    if (laid) document.querySelectorAll('details').forEach(d => { d.style.contentVisibility = 'visible'; });
    const out = {};
    for (const e of document.querySelectorAll('body *')) {
      const cs = getComputedStyle(e); if (cs.position !== 'absolute') continue;
      let p = e.parentElement, held = null;
      for (; p; p = p.parentElement) { const c = getComputedStyle(p); if (c.position !== 'static' || c.transform !== 'none' || c.filter !== 'none' || /layout|paint|strict|content/.test(c.contain) || c.contentVisibility === 'auto' || c.containerType !== 'normal' || /transform|filter|contain/.test(c.willChange)) { held = p; break; } }
      const r = e.getBoundingClientRect(); if (held || !e.getClientRects().length) continue;
      const k = e.localName + '.' + (e.getAttribute('class') || '') + '#' + (e.id || '').replace(/\d+/g, 'n') + ' in ' + e.parentElement.localName + '.' + (e.parentElement.getAttribute('class') || '').slice(0, 40); out[k] = (out[k] || 0) + 1;
    }
    return out;
  }, laid);
  console.log(require('path').basename(args.page), JSON.stringify(await list(false), null, 1), 'and with every card laid out', JSON.stringify(await list(true), null, 1)); await b.close();
})().catch(e => { console.log('ERROR', String(e).slice(0, 400)); process.exit(1); });
