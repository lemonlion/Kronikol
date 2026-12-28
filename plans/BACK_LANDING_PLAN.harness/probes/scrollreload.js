// A reader scrolls and reloads before the page has noted where they stopped: where does the reload put them?
// node scrollreload.js --engine chromium --pages pages-rel   by the browser's reload and by location.reload()
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
const seen = () => { const bar = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom; const f = [...document.querySelectorAll('details.feature')].find(f => f.getBoundingClientRect().bottom > bar); return f.querySelector('summary').textContent.trim().slice(0, 10) + ' at ' + Math.round(f.getBoundingClientRect().top); };
(async () => {
  const b = await pw[args.engine].launch({ headless: true });
  for (const by of ['browser', 'page']) {
    const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
    await p.goto('file:///' + path.join(__dirname, args.pages, 'long60.html').replace(/\\/g, '/')); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await settled(p); await p.mouse.click(4, 400);
    await p.waitForTimeout(500);
    await p.evaluate(`window.__old = 1; window.seen = ${seen}`);
    await p.evaluate(by => { scrollTo(0, 1500); requestAnimationFrame(() => { sessionStorage.was = window.seen(); if (by === 'page') location.reload(); }); }, by);
    if (by === 'browser') await p.reload();
    await p.waitForFunction(() => !window.__old && !!document.querySelector('details.feature'), null, { polling: 50, timeout: 60000 }); await settled(p); await p.waitForTimeout(400);
    console.log(args.engine.padEnd(8), args.pages.padEnd(12), 'reload by the', by.padEnd(8), 'was', await p.evaluate(() => sessionStorage.was), ' came back at', await p.evaluate(`(${seen})()`));
  }
  await b.close();
})().catch(e => { console.log(args.engine, args.pages, String(e).split('\n')[0]); process.exit(1); });
