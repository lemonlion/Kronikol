// One expand from closed features: what the reader sees before and after, with a picture of each
const { open, url, ready, frames, sleep } = require('./lib');
const [,, engine, dir, pageName, noun, y] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine);
  try {
    await page.goto(url(dir, pageName));
    await ready(page);
    await page.evaluate(y => window.scrollTo(0, y), +y);
    await sleep(600); await frames(page, 3);
    const seen = () => page.evaluate(() => {
      const foot = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom, out = [];
      for (const card of document.querySelectorAll('details.feature, details.rule, details.scenario')) {
        if (card.parentElement.closest('details:not([open])')) continue;
        const t = card.querySelector(':scope > summary'), r = t.getBoundingClientRect();
        if (r.bottom <= foot + 1) continue;
        if (r.top > innerHeight) break;
        out.push(t.textContent.trim().slice(0, 13) + '@' + Math.round(r.top));
        if (out.length > 5) break;
      }
      return { y: Math.round(scrollY), out };
    });
    console.log(engine, dir, pageName, 'before', JSON.stringify(await seen()));
    await page.screenshot({ path: `${__dirname}/shot-${engine}-${dir}-${pageName}-${noun}-before.png` });
    const t0 = Date.now();
    await page.locator('.fold-btn.fold-expand[data-fold="' + noun + '"]').first().click({ timeout: 100000 });
    const ms = Date.now() - t0;
    await sleep(900); await frames(page, 3);
    console.log(engine, dir, pageName, 'after ', JSON.stringify(await seen()), 'click', ms, 'ms', errors);
    await page.screenshot({ path: `${__dirname}/shot-${engine}-${dir}-${pageName}-${noun}-after.png` });
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})().catch(e => { console.error(e); process.exit(1); });
