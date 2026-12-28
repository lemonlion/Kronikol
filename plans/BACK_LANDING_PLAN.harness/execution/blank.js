// Which ways of closing scenarios leave blank rows: closed scenarios on the screen whose title is not there to be hit.
// node blank.js --engine webkit --page X.html --css none|class|line [--w27 1] [--shot prefix]
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
if (args.w27) process.env.PLAYWRIGHT_BROWSERS_PATH = path.join(__dirname, '..', 'browsers');
const pw = require(args.w27 ? args.w27 : require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const settle = p => p.waitForTimeout(400);
(async () => {
  const browser = await pw[args.engine].launch({ headless: true });
  for (const how of (args.how || 'collapse scenarios|collapse features, then scenarios|close by script, one at a time|collapse, seen after a wait').split('|')) {
    const p = await (await browser.newContext({ viewport: { width: 1280, height: 700 } })).newPage();
    await p.goto('file:///' + path.join(__dirname, 'pages', args.page).replace(/\\/g, '/'));
    await p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 60000 });
    if (args.css === 'class') await p.evaluate(() => { const s = new CSSStyleSheet(); s.replaceSync('.kron-refolded .scenario:not([open]) { content-visibility: visible }'); document.adoptedStyleSheets = [...document.adoptedStyleSheets, s]; document.documentElement.classList.add('kron-refolded'); });
    const fold = (n, k) => p.locator(`button.fold-${k}[data-fold='${n}']`).click();
    await fold('scenarios', 'expand'); await settle(p);
    await p.evaluate(async () => { const frame = () => new Promise(r => requestAnimationFrame(() => setTimeout(r))); for (let i = 0; i < 400 && scrollY + innerHeight < document.documentElement.scrollHeight - 2; i++) { scrollBy(0, innerHeight * 0.9); await frame(); } });
    if (!how.includes('stay')) await p.evaluate(() => scrollTo(0, 0)); await settle(p);
    if (how.includes('features, then')) { await fold('features', 'collapse'); await settle(p); await fold('scenarios', 'collapse'); await settle(p); await fold('features', 'expand'); }
    else if (how.includes('one at a time')) await p.evaluate(async () => { const all = [...document.querySelectorAll('details.scenario')]; for (const s of all) { s.open = false; if (all.indexOf(s) % 20 === 0) await new Promise(r => requestAnimationFrame(r)); } });
    else await fold('scenarios', 'collapse');
    await settle(p); if (how.includes('wait')) await p.waitForTimeout(4000);
    const rows = [];
    for (let y = 1500; y < 12000; y += 1500) {
      await p.evaluate(y => scrollTo(0, y), y); await p.waitForTimeout(250);
      if (y === 4500 && args.shot) await p.screenshot({ path: path.join(__dirname, args.shot + '-' + how.replace(/\W+/g, '-') + '.png') });
      rows.push(...await p.evaluate(() => [...document.querySelectorAll('details.scenario')].filter(s => { const r = s.getBoundingClientRect(); return r.top > 140 && r.top < innerHeight - 60 && !s.open; }).map(s => {
        const r = s.getBoundingClientRect(), hit = document.elementFromPoint(r.left + 60, r.top + 22); return [Math.round(r.height), !!(hit && hit.closest('summary') && hit.closest('details.scenario') === s)]; })));
    }
    console.log(args.engine.padEnd(8), (args.w27 ? '27.2' : '    '), (args.css || 'none').padEnd(6), how.padEnd(38), `closed rows seen ${rows.length}, blank ${rows.filter(r => !r[1]).length}, heights ${[...new Set(rows.map(r => r[0]))].sort((a, b) => a - b).slice(0, 8).join('/')}, page ${await p.evaluate(() => document.documentElement.scrollHeight)}`);
    await p.close();
  }
  await browser.close();
})().catch(e => { console.error(args.engine, String(e).slice(0, 400)); process.exit(1); });
