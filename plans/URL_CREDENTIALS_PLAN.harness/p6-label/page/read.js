// Opens the page in the bundled Chromium, brings each scenario's diagram into view, and prints the label it draws.
const pw = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const path = require('path'), fs = require('fs');
(async () => {
  const urls = fs.readFileSync('urls.txt', 'utf8').trim().split(/\r?\n/);
  const browser = await pw.chromium.launch(); const page = await browser.newPage({ viewport: { width: 1400, height: 1000 } });
  await page.goto('file:///' + path.resolve('out/TestRunReport.html').replace(/\\/g, '/'));
  await page.waitForSelector('details.scenario', { state: 'attached', timeout: 15000 });
  await page.evaluate(() => document.querySelectorAll('details').forEach(d => d.open = true));
  let drawn = 0;
  for (let i = 0; i < urls.length; i++) {
    const s = page.locator('details.scenario').nth(i); await s.scrollIntoViewIfNeeded();
    try { await page.waitForFunction(n => /GET:/.test([...document.querySelectorAll('details.scenario')][n].querySelector('svg')?.textContent || '') || [...[...document.querySelectorAll('details.scenario')][n].querySelectorAll('svg')].some(v => /GET:/.test(v.textContent)), i, { timeout: 8000, polling: 200 }); drawn++; } catch { }
    const r = await s.evaluate(e => { const v = [...e.querySelectorAll('svg')].find(x => /GET:/.test(x.textContent)); return { name: e.querySelector('summary').innerText.trim().split('\n')[0], texts: v ? [...v.querySelectorAll('text')].map(t => t.textContent).filter(t => /GET|x\?|\]/.test(t)) : null }; });
    console.log((r.name || '').padEnd(12), JSON.stringify(r.texts));
  }
  console.log('drawn', drawn, 'of', urls.length); await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
