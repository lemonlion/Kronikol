// A scenario arrived at by its link, then closed by the reader, then the page exported: how tall is that closed scenario in the export?
const fs = require('fs');
const { open, url, ready, frames, sleep, R } = require('./lib');
const [,, engine, dir, pageName] = process.argv;
(async () => {
  const { browser, page, context, errors } = await open(engine, { context: { acceptDownloads: true } });
  try {
    await page.goto(url(dir, pageName, 'scenario-scenario-12')); await ready(page);
    await page.waitForFunction(() => document.querySelector('#scenario-scenario-12 .plantuml-browser').dataset.rendered === '1', null, { polling: 200, timeout: 30000 });
    await sleep(1200);
    await page.locator('#scenario-scenario-12 > summary').click({ position: { x: 300, y: 8 } });
    await sleep(500);
    const here = await page.evaluate(() => { const s = document.getElementById('scenario-scenario-12'); return { open: s.open, h: Math.round(s.getBoundingClientRect().height), style: s.getAttribute('style') }; });
    const [d] = await Promise.all([page.waitForEvent('download', { timeout: 30000 }), page.evaluate(() => [...document.querySelectorAll('button')].find(b => /export_html/.test(b.getAttribute('onclick') || '')).click())]);
    fs.mkdirSync(`${R}/work/exports`, { recursive: true });
    const f = `${R}/work/exports/${engine}-${dir.replace(/\W/g, '-')}-closed.html`;
    await d.saveAs(f);
    const p2 = await context.newPage();
    await p2.goto('file:///' + f); await p2.waitForFunction(() => document.getElementById('scenario-scenario-12'), null, { polling: 200, timeout: 30000 }); await sleep(1500);
    const read = () => p2.evaluate(() => { const s = document.getElementById('scenario-scenario-12'), r = s.getBoundingClientRect(); return { open: s.open, h: Math.round(r.height), top: Math.round(r.top), page: document.documentElement.scrollHeight, y: Math.round(scrollY) }; });
    console.log(engine, dir, 'on the page', JSON.stringify(here), '\n   in the export, far off', JSON.stringify(await read()));
    // scrolled to by the reader, from above
    for (let i = 0; i < 60; i++) { const r = await read(); if (r.top < 500) break; await p2.mouse.move(600, 400); await p2.mouse.wheel(0, Math.min(400, r.top - 400)); await sleep(150); }
    await sleep(500);
    console.log('   scrolled to', JSON.stringify(await read()));
    await p2.screenshot({ path: `${R}/work/exports/${engine}-${dir.replace(/\W/g, '-')}-closed.png` });
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})();
