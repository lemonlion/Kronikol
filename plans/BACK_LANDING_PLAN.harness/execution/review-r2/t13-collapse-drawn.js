// Collapse all scenarios with every scenario open and every diagram drawn, from the page's end: what the press costs
const { open, url, ready, frames, sleep } = require('./lib');
const [,, engine, dir, pageName] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine);
  const T0 = Date.now();
  try {
    await page.goto(url(dir, pageName));
    await ready(page);
    // every diagram drawn: walked through, a window at a time, until none is left
    for (let y = 0; Date.now() - T0 < 70000; ) {
      const s = await page.evaluate(() => { const b = [...document.querySelectorAll('#report-content .plantuml-browser')].filter(b => !b.closest('details:not([open])')), left = b.filter(x => x.dataset.rendered !== '1'); if (left[0]) window.scrollTo(0, scrollY + left[0].getBoundingClientRect().top - 300); return [left.length, b.length]; });
      if (!s[0]) { console.log(engine, dir, pageName, 'all', s[1], 'drawn after', Date.now() - T0, 'ms'); break; }
      await sleep(300);
    }
    for (let i = 0; i < 2; i++) {
      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight)); await sleep(1200); await frames(page, 3);
      const r = await page.evaluate(() => new Promise(done => {
        const b = document.querySelector('.fold-btn.fold-collapse[data-fold="scenarios"]'), t = performance.now(); b.click(); const sync = performance.now() - t;
        requestAnimationFrame(() => setTimeout(() => done([Math.round(sync), Math.round(performance.now() - t)]), 0));
      }));
      await sleep(800);
      const e = await page.evaluate(() => new Promise(done => {
        const b = document.querySelector('.fold-btn.fold-expand[data-fold="scenarios"]'), t = performance.now(); b.click(); const sync = performance.now() - t;
        requestAnimationFrame(() => setTimeout(() => done([Math.round(sync), Math.round(performance.now() - t)]), 0));
      }));
      await sleep(1500);
      console.log(engine, dir, pageName, 'collapse (click/to the frame after)', r.join('/'), 'expand', e.join('/'));
    }
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})();
