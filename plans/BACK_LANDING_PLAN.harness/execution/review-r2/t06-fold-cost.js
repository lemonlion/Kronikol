// What a fold button costs: the click's own time and the time to the second frame after it, several rounds
// usage: node t06 <engine> <dir> <page> <scrollY|end> <steps: features+,features-,scenarios+,scenarios-> 
const { open, url, ready, frames, sleep } = require('./lib');
const [,, engine, dir, pageName, y, steps, rounds] = process.argv;
(async () => {
  const { browser, page, errors } = await open(engine, { noEngine: true });
  const T0 = Date.now();
  try {
    await page.goto(url(dir, pageName));
    await ready(page);
    await sleep(500);
    const out = {};
    for (let i = 0; i < +(rounds || 1); i++) {
      for (const s of steps.split(',')) {
        await page.evaluate(y => window.scrollTo(0, y === 'end' ? document.documentElement.scrollHeight : +y), y);
        await sleep(300); await frames(page, 3);
        const r = await page.evaluate(s => new Promise(done => {
          const b = document.querySelector('.fold-btn.fold-' + (s.slice(-1) === '+' ? 'expand' : 'collapse') + '[data-fold="' + s.slice(0, -1) + '"]');
          if (b.getAttribute('aria-disabled') === 'true') { done(null); return; }
          const t = performance.now();
          b.click();
          const sync = performance.now() - t;
          requestAnimationFrame(() => setTimeout(() => done([Math.round(sync), Math.round(performance.now() - t)]), 0));
        }), s);
        (out[s] = out[s] || []).push(r ? r.join('/') : '-');
        if (Date.now() - T0 > 95000) break;
      }
      if (Date.now() - T0 > 95000) break;
    }
    console.log(engine, dir, pageName, 'y=' + y, '(click ms / to the frame after, ms)', JSON.stringify(out), errors.filter(e => !/ERR_FAILED|fetch|NetworkError|engine/i.test(e)));
  } catch (e) { console.error('FAILED', String(e && e.stack || e).slice(0, 700)); } finally { await require('./lib').end(browser); }
})().catch(e => { console.error(e); process.exit(1); });
