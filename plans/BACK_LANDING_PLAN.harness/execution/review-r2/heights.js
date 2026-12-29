// heights.js <engine> <dir> <page>   every scenario opened, drawn once, closed all at once: how tall is the page then, and how tall is it really
const { open, url, ready, frames, sleep, end } = require('./lib');
const [,, engine, dir, pageName, width] = process.argv;
(async () => {
  const { browser, page } = await open(engine, { noEngine: true, context: { viewport: { width: +(width || 1280), height: 720 } } });
  try {
    await page.goto(url(dir, pageName)); await ready(page); await sleep(500);
    const press = (n, up) => page.evaluate(([n, up]) => { [...document.querySelectorAll('.fold-btn[data-fold="' + n + '"]')].find(b => b.classList.contains('fold-expand') === up).click(); }, [n, up]);
    await press('scenarios', true); await frames(page, 4);
    await page.evaluate(async () => { const root = document.documentElement; for (let i = 0; i < 600 && scrollY + innerHeight < root.scrollHeight - 2; i++) { scrollBy(0, innerHeight * .9); await new Promise(r => requestAnimationFrame(() => setTimeout(r))); } scrollTo(0, 0); });
    await frames(page, 6); const open1 = await page.evaluate(() => document.documentElement.scrollHeight);
    await press('scenarios', false); await frames(page, 8);
    const out = await page.evaluate(() => { const h = document.documentElement.scrollHeight; document.querySelectorAll('details.scenario').forEach(s => { s.style.contentVisibility = 'visible'; }); return [h, document.documentElement.scrollHeight]; });
    console.log(engine, dir, pageName, 'width ' + (width || 1280), 'open ' + open1, 'closed ' + out[0], 'really ' + out[1]);
  } finally { await end(browser); }
})().catch(e => { console.error(String(e).slice(0, 400)); process.exit(1); });
