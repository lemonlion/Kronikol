// Expand all features / scenarios from closed features, at several places: how far does the first title on the screen move?
// usage: node t04 <engine> <dir> <page> <noun> <y,y,y>
const { open, url, ready, frames, sleep } = require('./lib');
const [,, engine, dir, pageName, noun, ys] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine);
  try {
    await page.goto(url(dir, pageName));
    await ready(page);
    const click = (n, d) => page.locator('.fold-btn.fold-' + d + '[data-fold="' + n + '"]').first().click({ timeout: 20000 });
    const out = [];
    for (const y of ys.split(',').map(Number)) {
      await page.evaluate(y => window.scrollTo(0, y), y);
      await sleep(500); await frames(page, 3);
      const before = await page.evaluate(() => {
        const foot = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom;
        for (const card of document.querySelectorAll('details.feature, details.rule, details.scenario')) {
          if (card.parentElement.closest('details:not([open])')) continue;
          const t = card.querySelector(':scope > summary'), r = t.getBoundingClientRect();
          if (r.bottom <= foot + 1) continue;
          window.__seen = t;
          return { name: t.textContent.trim().slice(0, 12), top: r.top };
        }
      });
      await click(noun, 'expand');
      await sleep(700); await frames(page, 3);
      const after = await page.evaluate(() => window.__seen.getBoundingClientRect().top);
      out.push(`y=${y} ${before.name} ${Math.round(before.top)} -> ${Math.round(after)}`);
      await click(noun === 'scenarios' ? 'features' : noun, 'collapse');
      await sleep(400);
      if (noun === 'scenarios') await page.evaluate(() => document.querySelectorAll('details.scenario[open]').forEach(s => s.removeAttribute('open')));
      await sleep(300);
    }
    console.log(engine, dir, pageName, 'expand ' + noun, '\n   ' + out.join('\n   '), errors);
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})().catch(e => { console.error(e); process.exit(1); });
