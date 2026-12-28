// R22's reload on a page, many times: when does the page go, what had it written by then, and what does the reload find?
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
(async () => {
  const b = await pw[args.engine || 'chromium'].launch({ headless: true });
  for (let i = 0; i < +(args.runs || 8); i++) {
    const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
    await p.addInitScript(() => {
      window.__found = JSON.stringify(((history.state || {}).kronikol || {}).scroll || null);
      const real = history.replaceState; history.replaceState = function (s) { try { if (window.__t0) { const L = JSON.parse(sessionStorage.log || '[]'); L.push('write +' + Math.round(performance.now() - window.__t0) + ' y ' + (((s || {}).kronikol || {}).scroll || {}).y); sessionStorage.log = JSON.stringify(L); } } catch (e) { } return real.apply(this, arguments); };
      for (const e of ['beforeunload', 'pagehide']) addEventListener(e, () => { if (window.__t0) { const L = JSON.parse(sessionStorage.log || '[]'); L.push(e + ' +' + Math.round(performance.now() - window.__t0)); sessionStorage.log = JSON.stringify(L); } }, true);
    });
    if (args.before) await p.goto('file:///' + path.join(__dirname, args.pages || 'pages-rel', 'before.html').replace(/\\/g, '/'));
    await p.goto('file:///' + path.join(__dirname, args.pages || 'pages-rel', 'long60.html').replace(/\\/g, '/')); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p); await p.mouse.click(4, 400);
    await p.evaluate(() => { window.__old = 1; sessionStorage.log = '[]'; addEventListener('scroll', () => { window.__t0 = performance.now(); location.reload(); }, { once: true }); scrollTo(0, 1200); });
    await p.waitForFunction(() => !window.__old && !!document.querySelector('details.feature'), null, { polling: 50, timeout: 60000 }); await settled(p); await p.waitForTimeout(300);
    console.log(await p.evaluate(() => `came back at y ${Math.round(scrollY)}; ${JSON.parse(sessionStorage.log).join(', ')}; the reload found ${window.__found}`)); await p.context().close();
  }
  await b.close();
})().catch(e => { console.log(String(e).split('\n')[0]); process.exit(1); });
