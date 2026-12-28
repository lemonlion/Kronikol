// What a report page and a fixed popup page do when the engine cannot be fetched. usage: node no-cdn.js <report.html> <popup page.html>
const { chromium } = require('C:/Code/Kronikol4J/playwright/node_modules/playwright-core');
const url = p => 'file:///' + p.replace(/\\/g, '/');
(async () => {
  const [report, popup] = process.argv.slice(2);
  const browser = await chromium.launch();
  for (const kind of ['the CDN answers', 'the CDN fails']) {
    const context = await browser.newContext({ viewport: { width: 1920, height: 1080 } });
    const asked = [];
    if (kind === 'the CDN fails') await context.route(/cdn\.jsdelivr\.net/, r => { asked.push(r.request().url()); return r.abort('connectionreset'); });
    const page = await context.newPage();
    const errors = []; page.on('console', m => { if (m.type() === 'error') errors.push(m.text().slice(0, 160)); });
    await page.goto(url(report));
    await page.waitForFunction(() => window.__kronikolReady === true || !document.querySelector('meta[name="kronikol-page"]'));
    await page.evaluate(() => document.querySelectorAll('details').forEach(d => d.open = true));
    const t0 = Date.now();
    await page.evaluate(() => window._renderDiagramsInContainer(document.body));
    let state = 'all drawn';
    try {
      await page.waitForFunction(() => { const els = [...document.querySelectorAll('.plantuml-browser')]; return els.length && els.every(el => el.dataset.rendered === '1' && (el.querySelector('svg') || (el.textContent || '').trim())); }, null, { timeout: 20000, polling: 200 });
    } catch (e) { state = 'never all rendered'; }
    const seen = await page.evaluate(() => ({ svgTexts: document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text').length, health: [...document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text')].filter(t => t.textContent.includes('/health')).length, says: (document.querySelector('.plantuml-browser')?.textContent || '').trim().slice(0, 140) }));
    console.log(`${kind}: report: the suite's "all rendered" is ${state === 'all drawn'} after ${Date.now() - t0} ms; svg texts ${seen.svgTexts}, with /health ${seen.health}; first diagram says: ${JSON.stringify(seen.says)}`);
    await page.goto(url(popup));
    await page.click('#trigger-seg-1');
    let svg = true; try { await page.locator('.iflow-diagram svg').first().waitFor({ state: 'visible', timeout: 6000 }); } catch { svg = false; }
    console.log(`${kind}: popup: a diagram within 6 s: ${svg}; it says ${JSON.stringify((await page.locator('.iflow-diagram').first().textContent()).trim().slice(0, 140))}; CDN requests stopped ${asked.length}; console errors ${errors.length} ${errors[0] || ''}`);
    await context.close();
  }
  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
