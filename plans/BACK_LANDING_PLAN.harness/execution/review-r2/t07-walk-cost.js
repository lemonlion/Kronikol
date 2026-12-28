// The walk keepRead makes, alone, on a page just loaded: how many titles it measures, how many of them are in closed features, and how long
const { open, url, ready, frames, sleep } = require('./lib');
const [,, engine, dir, pageName, ys] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine, { noEngine: true });
  try {
    for (const y of ys.split(',')) {
      await page.goto('about:blank');
      await page.goto(url(dir, pageName));
      await ready(page);
      await sleep(400);
      await page.evaluate(y => window.scrollTo(0, y === 'end' ? document.documentElement.scrollHeight : +y), y);
      await sleep(400); await frames(page, 3);
      const walk = () => page.evaluate(() => {
        const t0 = performance.now(), foot = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom;
        let n = 0, phantom = 0, pick = null;
        for (const card of document.querySelectorAll('details.feature, details.rule, details.scenario')) {
          const title = card.querySelector(':scope > summary');
          const r = title && title.getClientRects().length ? title.getBoundingClientRect() : null;
          n++;
          if (card.parentElement.closest('details:not([open])')) phantom++;
          if (!r || r.bottom <= foot + 1) continue;
          pick = title.textContent.trim().slice(0, 13); break;
        }
        const ms = Math.round(performance.now() - t0);
        // the same, passing over what a closed section holds
        const t1 = performance.now(); let pick2 = null, m = 0;
        for (const card of document.querySelectorAll('details.feature, details.rule, details.scenario')) {
          if (card.parentElement.closest('details:not([open])')) continue;
          m++;
          const r = card.querySelector(':scope > summary').getBoundingClientRect();
          if (r.bottom <= foot + 1) continue;
          pick2 = card.querySelector('summary').textContent.trim().slice(0, 13); break;
        }
        return { ms, measured: n, inClosed: phantom, pick, skippingClosed: { ms: Math.round(performance.now() - t1), measured: m, pick: pick2 } };
      });
      console.log(engine, dir, pageName, 'y=' + y, JSON.stringify(await walk()), 'again', JSON.stringify((await walk()).ms));
    }
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})().catch(e => { console.error(e); process.exit(1); });
