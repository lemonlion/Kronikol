// shots.js: every page and state in one browser
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const S = process.env.S + '/';
(async () => {
  const browser = await chromium.launch(); const errors = [];
  async function open(html, hash) { const page = await browser.newPage({ viewport: { width: 1280, height: 860 } }); page.on('pageerror', e => errors.push(html + ': ' + e));
    await page.goto('file:///' + S + html + (hash ? '#' + hash : '')); await page.waitForSelector('details.feature', { state: 'attached', timeout: 60000 }); await page.waitForTimeout(700); return page; }
  const cards = p => p.evaluate(() => [...document.querySelectorAll('details.feature')].map(f => f.querySelector(':scope > summary').textContent.trim() + ' :: ' + [...f.querySelectorAll('details.scenario')].map(s => (s.getAttribute('data-stable-id') || 'no id') + ' rows ' + s.querySelectorAll('tr[data-row-idx]').length).join(', ')));
  const openAll = p => p.evaluate(() => document.querySelectorAll('details.feature').forEach(f => f.open = true));
  let p = await open('real/merged/proto-assembly/Combined.html'); console.log('two projects, prototype', await cards(p)); await openAll(p); await p.waitForTimeout(300); await p.screenshot({ path: S + 'shots/proto-real.png' });
  await p.click('.report-tabs > .report-tab[data-tab="history"]'); await p.waitForTimeout(400); await p.screenshot({ path: S + 'shots/proto-real-history.png' }); await p.close();
  for (const [who, sid] of [['Orders', 'f30344778903d5e0'], ['Payments', '1f48272a75db90de']]) { p = await open('real/merged/proto-assembly/Combined.html', 'sid-' + sid); await p.waitForTimeout(600);
    console.log('link of', who, await p.evaluate(() => [...document.querySelectorAll('details.scenario[open]')].map(s => s.closest('details.feature').querySelector('summary').textContent.trim() + ' / ' + s.getAttribute('data-stable-id')))); await p.close(); }
  p = await open('nine-proto/merged.html'); await openAll(p); await p.waitForTimeout(300); await p.screenshot({ path: S + 'shots/proto-nine.png' });
  await p.click('#view-summary').catch(() => {}); await p.waitForTimeout(300); await p.screenshot({ path: S + 'shots/proto-nine-summary.png' });
  await p.click('.report-tabs > .report-tab[data-tab="history"]'); await p.waitForTimeout(400); await p.screenshot({ path: S + 'shots/proto-nine-history.png' }); await p.close();
  p = await open('nine-base/merged.html'); console.log('nine, 5.35.2', await cards(p)); await openAll(p); await p.waitForTimeout(300); await p.screenshot({ path: S + 'shots/base-nine.png' }); await p.close();
  console.log('page errors', errors); await browser.close();
})().catch(e => { console.error(String(e)); process.exit(1); });
