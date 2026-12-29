// fold-parts.js <engine> <dir> <page>   where the time of Expand all and Collapse all scenarios goes: each call that lays the page out, timed
const { open, url, ready, frames, sleep, end } = require('./lib');
const [,, engine, dir, pageName] = process.argv;
(async () => {
  const { browser, page } = await open(engine, { noEngine: true });
  try {
    await page.goto(url(dir, pageName)); await ready(page); await sleep(500);
    await page.evaluate(() => document.querySelectorAll('details.feature').forEach(f => f.setAttribute('open', ''))); await sleep(800);
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight)); await sleep(500); await frames(page, 3);
    for (const step of ['expand', 'collapse', 'expand', 'collapse']) {
      const r = await page.evaluate(step => new Promise(done => {
        const log = [], time = (o, k, name) => { const f = o[k]; o[k] = function () { const t = performance.now(), v = f.apply(this, arguments), d = performance.now() - t; if (d > 3) log.push(name + ' ' + Math.round(d)); return v; }; return () => { o[k] = f; }; };
        const back = [time(Element.prototype, 'getBoundingClientRect', 'rect'), time(window, 'scrollTo', 'scrollTo'), time(document, 'elementFromPoint', 'point'), time(Element.prototype, 'scrollIntoView', 'into'), time(window, 'closed_at_once', 'closed_at_once'), time(window, 'hold_landing', 'hold'), time(window, 'let_go_of_landing', 'let go')];
        const b = document.querySelector('.fold-btn.fold-' + step + '[data-fold="scenarios"]'), t = performance.now(); b.click(); const sync = performance.now() - t; back.forEach(f => f());
        requestAnimationFrame(() => setTimeout(() => done(step + ' click ' + Math.round(sync) + ' frame ' + Math.round(performance.now() - t) + ' | ' + log.join(', ')), 0));
      }), step);
      console.log(engine, dir, r); await sleep(800); await frames(page, 3);
    }
  } finally { await end(browser); }
})().catch(e => { console.error(String(e).slice(0, 400)); process.exit(1); });
