// what a title inside a closed feature answers when it is measured, and which card keepRead would pick on a page of closed features
const { open, url, ready, settled, frames } = require('./lib');
(async () => {
  for (const engine of (process.argv[2] || 'chromium,firefox,webkit').split(',')) {
    const { browser, page, errors } = await open(engine);
    try {
      await page.goto(url('pages', 'long60'));
      await ready(page);
      await page.evaluate(() => window.scrollTo(0, 900));
      await frames(page, 5);
      const s = await page.evaluate(() => {
        const f = document.querySelectorAll('details.feature');
        const first = f[3], sc = first.querySelector('details.scenario'), t = sc.querySelector(':scope > summary');
        const foot = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom;
        // the walk keepRead makes
        let pick = null;
        for (const card of document.querySelectorAll('details.feature, details.rule, details.scenario')) {
          const title = card.querySelector(':scope > summary');
          const r = title && title.getClientRects().length ? title.getBoundingClientRect() : null;
          if (!r) continue;
          if (r.bottom <= foot + 1) continue;
          pick = { cls: card.className, name: title.textContent.trim().slice(0, 40), top: r.top, inClosed: !!card.parentElement.closest('details:not([open])') };
          break;
        }
        const seen = [...f].find(x => x.querySelector('summary').getBoundingClientRect().bottom > foot + 1);
        return { open: first.open, rects: t.getClientRects().length, rect: JSON.stringify(t.getBoundingClientRect()), foot, pick, seen: seen.querySelector('summary').textContent.trim().slice(0, 40), seenTop: seen.querySelector('summary').getBoundingClientRect().top };
      });
      console.log(engine, JSON.stringify(s, null, 1), errors);
    } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
  }
})().catch(e => { console.error(e); process.exit(1); });
