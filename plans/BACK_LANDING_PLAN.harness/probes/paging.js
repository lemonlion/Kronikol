// Page Down with the bar pinned: is any line of the report passed over behind it?   node paging.js --engine chromium --pages a.html,b.html
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
(async () => { const b = await pw[args.engine].launch({ headless: true });
  for (const page of args.pages.split(',')) { const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
    await p.goto('file:///' + path.join(__dirname, 'pages', page).replace(/\\/g, '/')); await p.locator('details.feature').first().waitFor({ state: 'attached' }); await p.waitForTimeout(900); await p.mouse.click(4, 400);
    const out = []; for (let i = 0; i < 4; i++) { const y = await p.evaluate(() => scrollY); await p.keyboard.press('PageDown'); await p.waitForTimeout(900); const r = await p.evaluate(() => ({ y: scrollY, bar: document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().height })); if (i) out.push({ by: Math.round(r.y - y), over: Math.round(r.y - y - (700 - r.bar)) }); }
    console.log(args.engine.padEnd(8), page.padEnd(24), 'Page Down moves', out.map(o => o.by).join(', '), 'px; passed over unseen:', out.map(o => Math.max(0, o.over)).join(', '), 'px'); await p.close(); }
  await b.close(); })().catch(e => { console.log(args.engine, String(e).split('\n')[0]); process.exit(1); });
