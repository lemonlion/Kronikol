// landing.js <page> [chromium|firefox|webkit]: where a suite's heading ends on a merged ComponentDiagram.html, by its link, by its address and after a reload.
// PLAYWRIGHT_CORE names the package to use (a folder that holds playwright-core, with the engine's build installed).
const engine = process.argv[3] || 'chromium', pw = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const settled = (page, id) => page.evaluate(i => new Promise(done => {
  let still = 0, last = ''; const began = performance.now();
  (function tick() {
    const top = Math.round(document.getElementById(i).getBoundingClientRect().top), end = document.documentElement.scrollHeight - innerHeight - scrollY <= 2;
    const near = [...document.querySelectorAll('.plantuml-browser')].filter(d => { const r = d.getBoundingClientRect(); return r.bottom > -200 && r.top < innerHeight + 200; });
    const now = document.documentElement.scrollHeight + ' ' + scrollY;
    still = now === last && near.every(d => d.querySelector('svg')) ? still + 1 : 0; last = now;
    if (still > 60 || performance.now() - began > 40000) done(top + (end ? ' at the end' : '')); else requestAnimationFrame(tick);
  })();
}), id);
(async () => {
  const url = 'file:///' + process.argv[2].replace(/\\/g, '/'), browser = await pw[engine].launch(), out = [];
  const first = await browser.newPage(); await first.goto(url); const ids = await first.evaluate(() => [...document.querySelectorAll('h2')].map(h => h.id)); await first.close();
  for (const how of ['link', 'address', 'reload']) for (const n of [Math.ceil(ids.length * 2 / 3), ids.length]) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 720 } }), id = ids[n - 1];
    await page.goto(url + (how === 'link' ? '' : '#' + encodeURIComponent(id)));
    if (how === 'link') { await page.waitForFunction(() => document.querySelector('#comp-diagram svg'), null, { timeout: 60000, polling: 200 }); await page.locator('.suites a').nth(n - 1).click(); }
    let top = await settled(page, id);
    if (how === 'reload') { await page.mouse.move(600, 400); await page.mouse.wheel(0, -700); await page.waitForTimeout(700); await page.reload(); top = await settled(page, id); }
    out.push(`${how} ${n}: ${top}`); await page.close();
  }
  console.log(`${engine}: ${out.join('; ')}`); await browser.close();
})().catch(e => { console.error(String(e).slice(0, 300)); process.exit(1); });
