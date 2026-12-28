// Fold buttons on a page whose features are closed: where does the first title the reader sees go?
// usage: node t02 <engine> <dir> <page> <scrollY> <fold> <expand|collapse> [pre-fold ...]
const { open, url, ready, settled, frames, sleep } = require('./lib');
const [,, engine, dir, pageName, y, ...steps] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine);
  try {
    await page.goto(url(dir, pageName));
    await ready(page);
    // steps: "scenarios+" expand, "scenarios-" collapse, "features+", "features-", "y=NNN" scroll by wheel-less script
    if (+y) { await page.evaluate(y => window.scrollTo(0, y), +y); }
    await sleep(500); await frames(page, 3);
    const see = () => page.evaluate(() => {
      const foot = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom;
      // the first title that is really on the screen
      for (const card of document.querySelectorAll('details.feature, details.rule, details.scenario')) {
        if (card.parentElement.closest('details:not([open])')) continue;
        const t = card.querySelector(':scope > summary'), r = t.getBoundingClientRect();
        if (r.bottom <= foot + 1) continue;
        window.__seen = t;
        return { name: t.textContent.trim().slice(0, 24), top: Math.round(r.top * 10) / 10, y: scrollY, h: document.documentElement.scrollHeight, foot };
      }
    });
    const where = () => page.evaluate(() => { const r = window.__seen.getBoundingClientRect(); return { name: window.__seen.textContent.trim().slice(0, 24), top: Math.round(r.top * 10) / 10, y: scrollY, h: document.documentElement.scrollHeight, landing: !!window._landing, closed: !!window.__seen.closest('details').parentElement.closest('details:not([open])') }; });
    for (const s of steps) {
      if (s.startsWith('y=')) { await page.mouse.move(640, 400); await page.evaluate(y => window.scrollTo(0, y), +s.slice(2)); await sleep(600); continue; }
      const noun = s.slice(0, -1), dirn = s.slice(-1) === '+' ? 'expand' : 'collapse';
      const before = await see();
      const btn = page.locator('.fold-btn.fold-' + dirn + '[data-fold="' + noun + '"]').first();
      const disabled = await btn.getAttribute('aria-disabled');
      const t0 = Date.now();
      await btn.click();
      const t1 = Date.now();
      await frames(page, 3);
      const after = await where();
      await sleep(900);
      const later = await where();
      const now = await see();
      console.log(engine, dir, pageName, s, disabled === 'true' ? '(disabled)' : '', 'click', t1 - t0, 'ms\n   before', JSON.stringify(before), '\n   after ', JSON.stringify(after), '\n   later ', JSON.stringify(later), '\n   first title now', JSON.stringify(now));
    }
    console.log(errors);
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})().catch(e => { console.error(e); process.exit(1); });
