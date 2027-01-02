// Opens a Kronikol report in the bundled Chromium, opens every scenario, draws the diagrams and takes a picture of each.
//   node shot.js <report.html> <out-dir>
const { chromium } = require('C:/Code/Kronikol4J/playwright/node_modules/playwright-core');
const path = require('path');
const url = 'file:///' + path.resolve(process.argv[2]).replace(/\\/g, '/');
const out = process.argv[3];
const boxes = `[...document.querySelectorAll("[data-diagram-type='plantuml']")].filter(b => b.closest('details'))`;

(async () => {
  const browser = await chromium.launch();
  try {
    const page = await (await browser.newContext({ viewport: { width: 1500, height: 1000 }, deviceScaleFactor: 1.25 })).newPage();
    const errors = [];
    page.on('pageerror', e => errors.push(String(e).slice(0, 200)));
    await page.goto(url, { waitUntil: 'load' });
    // The page unpacks itself after load.
    await page.waitForFunction(() => document.querySelectorAll('details.scenario, .scenario').length >= 4, null, { timeout: 30000, polling: 200 });
    await page.evaluate(() => document.querySelectorAll('details').forEach(d => { d.open = true; }));
    await page.evaluate(() => { if (window._renderDiagramsInContainer) window._renderDiagramsInContainer(document.body); });
    const count = await page.evaluate(b => { const all = eval(b); all.forEach((d, i) => d.setAttribute('data-k203', String(i))); return all.length; }, boxes);
    console.log('diagram boxes:', count);
    for (let i = 0; i < count; i++) {
      await page.evaluate(n => document.querySelector(`[data-k203="${n}"]`).scrollIntoView({ block: 'center' }), i);
      const drawn = await page.waitForFunction(n => { const svg = document.querySelector(`[data-k203="${n}"] svg`); return svg && svg.getBoundingClientRect().height > 60; }, i, { timeout: 25000, polling: 200 }).then(() => true, () => false);
      if (!drawn) { console.log('not drawn', i); continue; }
      await page.waitForTimeout(300);
      const seen = await page.evaluate(n => {
        const box = document.querySelector(`[data-k203="${n}"]`), svg = box.querySelector('svg'), r = svg.getBoundingClientRect(), rows = {};
        svg.querySelectorAll('text').forEach(t => { const y = Math.round(parseFloat(t.getAttribute('y') || '0')); (rows[y] = rows[y] || []).push([parseFloat(t.getAttribute('x') || '0'), t.textContent]); });
        const lines = Object.keys(rows).sort((a, b) => a - b).map(y => rows[y].sort((a, b) => a[0] - b[0]).map(p => p[1]).join(''));
        return { width: Math.round(r.width), height: Math.round(r.height), overflow: box.scrollWidth - box.clientWidth, lines };
      }, i);
      console.log(`== diagram ${i}: ${seen.width} x ${seen.height}, ${seen.overflow} px past its box`);
      seen.lines.forEach(l => console.log('   ' + l.slice(0, 200)));
      await page.locator(`[data-k203="${i}"] svg`).first().screenshot({ path: path.join(out, `diagram-${i}.png`) });
    }
    console.log('page errors:', errors.length, errors.join(' | '));
  } finally {
    await browser.close();
  }
})().catch(e => { console.error(String(e).slice(0, 600)); process.exit(1); });
